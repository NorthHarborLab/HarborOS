package main

import (
	"encoding/json"
	"github.com/fsnotify/fsnotify"
	"io"
	"os"
	"path/filepath"
	"strings"
)

type node struct {
	Type     string
	GUID     string
	URL      string
	Name     string
	Children []node
}
type bookmarks struct {
	*fsnotify.Watcher
	path  string
	known map[string]event
}

func watchBookmarks(dir string) (*bookmarks, error) {
	base := filepath.Join(dir, "profile", "Default")
	if err := os.MkdirAll(base, 0700); err != nil {
		return nil, err
	}
	w, err := fsnotify.NewWatcher()
	if err != nil {
		return nil, err
	}
	if err = w.Add(base); err != nil {
		w.Close()
		return nil, err
	}
	b := &bookmarks{Watcher: w, path: filepath.Join(base, "Bookmarks")}
	b.scan(func(event) {})
	return b, nil
}

// Chrome replaces Bookmarks atomically. Ignore partial writes and the initial
// profile. A removed profile must not erase the user's saved MistyBerry bookmarks.
func (b *bookmarks) scan(send func(event)) {
	info, err := os.Lstat(b.path)
	if err != nil || !info.Mode().IsRegular() || info.Size() > 8<<20 {
		return
	}
	file, err := os.Open(b.path)
	if err != nil {
		return
	}
	defer file.Close()
	var data struct{ Roots map[string]node }
	if json.NewDecoder(io.LimitReader(file, 8<<20)).Decode(&data) != nil || len(data.Roots) == 0 {
		return
	}
	next := map[string]event{}
	var visit func(node, int)
	visit = func(n node, depth int) {
		if depth > 128 {
			return
		}
		if n.Type == "url" && len(n.GUID) == 36 && len(n.URL) <= 8192 && (strings.HasPrefix(n.URL, "http://") || strings.HasPrefix(n.URL, "https://")) {
			title := []rune(n.Name)
			if len(title) > 160 {
				title = title[:160]
			}
			next[n.GUID] = event{Kind: "bookmark", ID: n.GUID, URL: n.URL, Title: string(title)}
		}
		for _, child := range n.Children {
			visit(child, depth+1)
		}
	}
	for _, root := range data.Roots {
		visit(root, 0)
	}
	for k, v := range b.known {
		if _, ok := next[k]; !ok {
			v.Kind = "removed"
			send(v)
		}
	}
	for k, v := range next {
		if b.known[k] != v {
			send(v)
		}
	}
	b.known = next
}
