// The private desktop portal runs as the sandbox UID. It never uses the host's
// session bus and never accepts an arbitrary local path from a web page.
package main

import (
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"net/url"
	"os"
	"os/signal"
	"path/filepath"
	"strings"
	"sync"
	"syscall"
	"time"

	"github.com/godbus/dbus/v5"
)

const (
	desktop                 = "org.freedesktop.portal.Desktop"
	chooser                 = "org.freedesktop.portal.FileChooser"
	request                 = "org.freedesktop.portal.Request"
	object  dbus.ObjectPath = "/org/freedesktop/portal/desktop"
)

type event struct {
	Kind     string `json:"kind"`
	ID       string `json:"id"`
	Multiple bool   `json:"multiple,omitempty"`
	Title    string `json:"title,omitempty"`
	URL      string `json:"url,omitempty"`
}
type answer struct {
	ID    string   `json:"id"`
	Files []string `json:"files"`
}
type pending struct {
	portal   *portal
	id       string
	path     dbus.ObjectPath
	sender   dbus.Sender
	multiple bool
	timer    *time.Timer
}
type portal struct {
	bus     *dbus.Conn
	dir     string
	mu      sync.Mutex
	current *pending
	peer    *net.UnixConn
}

func (p *portal) Get(iface, key string) (dbus.Variant, *dbus.Error) {
	if iface == chooser && key == "version" {
		return dbus.MakeVariant(uint32(3)), nil
	}
	return dbus.Variant{}, dbus.NewError("org.freedesktop.DBus.Error.UnknownProperty", nil)
}
func (p *portal) GetAll(iface string) (map[string]dbus.Variant, *dbus.Error) {
	props := map[string]dbus.Variant{}
	if iface == chooser {
		props["version"] = dbus.MakeVariant(uint32(3))
	}
	return props, nil
}
func (p *portal) push(e event) error {
	if p.peer == nil {
		return errors.New("no viewer")
	}
	b, err := json.Marshal(e)
	if err != nil || len(b) > 32768 {
		return errors.New("invalid event")
	}
	p.peer.SetWriteDeadline(time.Now().Add(time.Second))
	_, err = p.peer.Write(b)
	return err
}

func (p *portal) OpenFile(sender dbus.Sender, parent, title string, opts map[string]dbus.Variant) (dbus.ObjectPath, *dbus.Error) {
	token, _ := opts["handle_token"].Value().(string)
	multi, _ := opts["multiple"].Value().(bool)
	folder, _ := opts["directory"].Value().(bool)
	handle := dbus.ObjectPath(string(object) + "/request/" + strings.ReplaceAll(strings.TrimPrefix(string(sender), ":"), ".", "_") + "/" + token)
	if folder || !handle.IsValid() || strings.Contains(token, "/") || len(token) > 256 {
		return "/", dbus.NewError("org.freedesktop.portal.Error.InvalidArgument", nil)
	}
	p.mu.Lock()
	defer p.mu.Unlock()
	if p.current != nil {
		return "/", dbus.NewError("org.freedesktop.portal.Error.NotAllowed", nil)
	}
	var nonce [16]byte
	rand.Read(nonce[:])
	r := &pending{portal: p, id: hex.EncodeToString(nonce[:]), path: handle, sender: sender, multiple: multi}
	if p.bus.Export(r, handle, request) != nil || p.push(event{Kind: "choose", ID: r.id, Multiple: multi}) != nil {
		p.bus.Export(nil, handle, request)
		return "/", dbus.NewError("org.freedesktop.portal.Error.Failed", nil)
	}
	p.current = r
	r.timer = time.AfterFunc(5*time.Minute, func() { p.finish(answer{ID: r.id}) })
	return handle, nil
}
func (r *pending) Close(sender dbus.Sender) *dbus.Error {
	if sender != r.sender {
		return dbus.NewError("org.freedesktop.portal.Error.NotAllowed", nil)
	}
	r.portal.finish(answer{ID: r.id})
	return nil
}

// Only paths freshly staged within a single request's upload directories are returned.
func fileURIs(dir string, files []string, multiple bool) []string {
	if len(files) > 16 || (!multiple && len(files) > 1) {
		return nil
	}
	var result []string
	for _, rel := range files {
		sub, name, ok := strings.Cut(rel, "/")
		if !ok || len(sub) != 32 || name == "" || name == "." || name == ".." || strings.ContainsAny(name, "/\\\x00") {
			return nil
		}
		if _, err := hex.DecodeString(sub); err != nil {
			return nil
		}
		path := filepath.Join(dir, "uploads", sub, name)
		if fi, err := os.Lstat(filepath.Dir(path)); err != nil || !fi.IsDir() {
			return nil
		}
		if fi, err := os.Lstat(path); err != nil || !fi.Mode().IsRegular() {
			return nil
		}
		result = append(result, (&url.URL{Scheme: "file", Path: path}).String())
	}
	return result
}
func (p *portal) finish(a answer) {
	p.mu.Lock()
	defer p.mu.Unlock()
	r := p.current
	if r == nil || a.ID != r.id {
		return
	}
	p.current = nil
	r.timer.Stop()
	response := map[string]dbus.Variant{}
	code := uint32(1)
	if files := fileURIs(p.dir, a.Files, r.multiple); len(files) > 0 {
		response["uris"] = dbus.MakeVariant(files)
		code = 0
	}
	p.bus.Emit(r.path, request+".Response", code, response)
	p.bus.Export(nil, r.path, request)
	p.push(event{Kind: "closed", ID: r.id})
}

func run(dir string) error {
	if !strings.HasPrefix(os.Getenv("DBUS_SESSION_BUS_ADDRESS"), "unix:path="+os.Getenv("XDG_RUNTIME_DIR")+"/browser-bus") {
		return errors.New("expected a private session bus")
	}
	bus, err := dbus.ConnectSessionBus()
	if err != nil {
		return err
	}
	defer bus.Close()
	p := &portal{dir: dir, bus: bus}
	for _, iface := range []string{chooser, "org.freedesktop.DBus.Properties"} {
		if err := bus.Export(p, object, iface); err != nil {
			return err
		}
	}
	reply, err := bus.RequestName(desktop, dbus.NameFlagDoNotQueue)
	if err != nil || reply != dbus.RequestNameReplyPrimaryOwner {
		return errors.New("private portal unavailable")
	}
	watch, err := watchBookmarks(dir)
	if err != nil {
		return err
	}
	defer watch.Close()
	sock := filepath.Join(dir, "portal.sock")
	l, err := net.ListenUnix("unixpacket", &net.UnixAddr{Name: sock, Net: "unixpacket"})
	if err != nil {
		return err
	}
	defer l.Close()
	if err = os.Chmod(sock, 0660); err != nil {
		return err
	}
	conn, err := l.AcceptUnix()
	if err != nil {
		return err
	}
	l.Close()
	defer conn.Close()
	p.mu.Lock()
	p.peer = conn
	p.mu.Unlock()
	done := make(chan struct{})
	go func() {
		defer close(done)
		var b [32768]byte
		for {
			n, err := conn.Read(b[:])
			if err != nil {
				return
			}
			var a answer
			if json.Unmarshal(b[:n], &a) == nil {
				p.finish(a)
			}
		}
	}()
	stop := make(chan os.Signal, 1)
	signal.Notify(stop, syscall.SIGTERM)
	defer signal.Stop(stop)
	notify := func(e event) { p.mu.Lock(); defer p.mu.Unlock(); p.push(e) }
	for {
		select {
		case <-done:
			return nil
		case <-stop:
			watch.scan(notify)
			return nil
		case _, ok := <-watch.Errors:
			if !ok {
				return nil
			}
			watch.scan(notify)
		case e, ok := <-watch.Events:
			if !ok {
				return nil
			}
			if e.Name == watch.path {
				watch.scan(notify)
			}
		}
	}
}
func main() {
	dir := "/sandbox"
	if len(os.Args) == 2 {
		dir = os.Args[1]
	}
	if err := run(dir); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}
