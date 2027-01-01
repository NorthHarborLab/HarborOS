// One authenticated viewer per process. stdin is one line of ICE/DTLS
// credentials followed by MJPEG or length-prefixed Annex B video.
package main

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"os"
	"regexp"
	"strings"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/rtcp"
	"github.com/pion/webrtc/v4"
)

const fmtp = "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e01f"

var codec = webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeH264, ClockRate: 90000, SDPFmtpLine: fmtp, RTCPFeedback: []webrtc.RTCPFeedback{{Type: "nack"}, {Type: "nack", Parameter: "pli"}}}

// Never parse user-provided candidates, connection addresses, media or URLs.
// ICE Lite learns the peer from authenticated inbound connectivity checks.
var credentials = regexp.MustCompile(`^([a-zA-Z0-9+/]{4,256}) ([a-zA-Z0-9+/]{22,256}) ((?:[A-Fa-f0-9]{2}:){31}[A-Fa-f0-9]{2})$`)

func answer(line string) (webrtc.SessionDescription, error) {
	fields := credentials.FindStringSubmatch(line)
	if fields == nil {
		return webrtc.SessionDescription{}, errors.New("invalid answer")
	}
	lines := []string{
		"v=0", "o=- 1 1 IN IP4 0.0.0.0", "s=-", "t=0 0", "a=group:BUNDLE 0",
		"m=video 9 UDP/TLS/RTP/SAVPF 102", "c=IN IP4 0.0.0.0", "a=mid:0", "a=recvonly", "a=rtcp-mux",
		"a=setup:active", "a=ice-ufrag:" + fields[1], "a=ice-pwd:" + fields[2], "a=fingerprint:sha-256 " + fields[3],
		"a=rtpmap:102 H264/90000", "a=fmtp:102 " + fmtp, "a=rtcp-fb:102 nack", "a=rtcp-fb:102 nack pli", "",
	}
	return webrtc.SessionDescription{Type: webrtc.SDPTypeAnswer, SDP: strings.Join(lines, "\r\n")}, nil
}

func run() error {
	var engine webrtc.MediaEngine
	if err := engine.RegisterCodec(webrtc.RTPCodecParameters{RTPCodecCapability: codec, PayloadType: 102}, webrtc.RTPCodecTypeVideo); err != nil {
		return err
	}
	settings := webrtc.SettingEngine{}
	settings.SetLite(true)
	settings.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4, webrtc.NetworkTypeUDP6})
	settings.SetICEMulticastDNSMode(ice.MulticastDNSModeDisabled)
	settings.SetIncludeLoopbackCandidate(true)
	// An IP literal from the desktop may only select an existing local interface.
	var local net.IP
	desktop := len(os.Args) == 3 && os.Args[2] == "desktop"
	if len(os.Args) >= 2 {
		local = net.ParseIP(os.Args[1])
	}
	settings.SetIPFilter(func(ip net.IP) bool {
		if local != nil {
			return local.Equal(ip)
		}
		return ip.IsGlobalUnicast()
	})
	api := webrtc.NewAPI(webrtc.WithSettingEngine(settings), webrtc.WithMediaEngine(&engine))
	pc, err := api.NewPeerConnection(webrtc.Configuration{})
	if err != nil {
		return err
	}
	defer pc.Close()
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	connected := make(chan struct{}, 1)
	pc.OnConnectionStateChange(func(state webrtc.PeerConnectionState) {
		switch state {
		case webrtc.PeerConnectionStateConnected:
			select {
			case connected <- struct{}{}:
			default:
			}
		case webrtc.PeerConnectionStateFailed, webrtc.PeerConnectionStateClosed, webrtc.PeerConnectionStateDisconnected:
			cancel()
		}
	})
	track, err := webrtc.NewTrackLocalStaticSample(codec, "screen", "browser")
	if err != nil {
		return err
	}
	transceiver, err := pc.AddTransceiverFromTrack(track, webrtc.RTPTransceiverInit{Direction: webrtc.RTPTransceiverDirectionSendonly})
	if err != nil {
		return err
	}
	sender := transceiver.Sender()
	refresh := make(chan struct{}, 1)
	go func() {
		for {
			packets, _, err := sender.ReadRTCP()
			if err != nil {
				return
			}
			if desktop {
				for _, pkt := range packets {
					switch pkt.(type) {
					case *rtcp.PictureLossIndication, *rtcp.FullIntraRequest:
						select {
						case refresh <- struct{}{}:
						default:
						}
					}
				}
			}
		}
	}()
	offer, err := pc.CreateOffer(nil)
	if err != nil {
		return err
	}
	gathered := webrtc.GatheringCompletePromise(pc)
	if err = pc.SetLocalDescription(offer); err != nil {
		return err
	}
	select {
	case <-gathered:
	case <-time.After(3 * time.Second):
		return context.DeadlineExceeded
	}
	sdp := pc.LocalDescription().SDP
	if !strings.Contains(sdp, "a=candidate:") {
		return errors.New("no interface")
	}
	if err = json.NewEncoder(os.Stdout).Encode(map[string]string{"type": "rtc-offer", "sdp": sdp}); err != nil {
		return err
	}
	input := bufio.NewReader(os.Stdin)
	line, err := input.ReadSlice('\n')
	if err != nil {
		return err
	}
	remote, err := answer(string(line[:len(line)-1]))
	if err != nil {
		return err
	}
	if err = pc.SetRemoteDescription(remote); err != nil {
		return err
	}
	select {
	case <-connected:
	case <-ctx.Done():
		return ctx.Err()
	case <-time.After(5 * time.Second):
		return context.DeadlineExceeded
	}
	if desktop {
		// Signal readiness before switching the upstream encoder. Never queue
		// dependent frames during ICE negotiation or feed them to FFmpeg.
		if _, err = fmt.Println("ready"); err != nil {
			return err
		}
		go func() {
			for {
				select {
				case <-ctx.Done():
					return
				case <-refresh:
					fmt.Println("key")
					time.Sleep(500 * time.Millisecond)
				}
			}
		}()
		return relayDesktop(ctx, input, track)
	}
	return encode(ctx, input, track)
}

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "media session ended")
		os.Exit(1)
	}
}
