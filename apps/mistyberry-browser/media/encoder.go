package main

import (
	"bufio"
	"bytes"
	"context"
	"errors"
	"io"
	"os"
	"os/exec"
	"syscall"
	"time"

	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
)

type encoder struct {
	device      string
	init, codec []string
}

var encoders = []encoder{
	{"/dev/dri/renderD128", []string{"-vaapi_device", "/dev/dri/renderD128"}, []string{"-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2,format=nv12,hwupload", "-c:v", "h264_vaapi", "-profile:v", "constrained_baseline", "-bf", "0"}},
	{"/dev/nvidia0", nil, []string{"-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2,format=yuv420p", "-c:v", "h264_nvenc", "-preset", "p1", "-tune", "ull", "-profile:v", "baseline", "-bf", "0"}},
	{"", nil, []string{"-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2,format=yuv420p", "-c:v", "libx264", "-profile:v", "baseline", "-preset", "ultrafast", "-tune", "zerolatency", "-threads", "2"}},
}

func (e encoder) command(ctx context.Context, probe bool) *exec.Cmd {
	args := append([]string{"-hide_banner", "-loglevel", "error", "-nostdin", "-filter_threads", "1"}, e.init...)
	if probe {
		args = append(args, "-f", "lavfi", "-i", "color=size=1280x720:rate=60", "-frames:v", "1")
	} else {
		args = append(args, "-protocol_whitelist", "pipe", "-f", "mjpeg", "-framerate", "60", "-threads", "1", "-probesize", "32", "-analyzeduration", "1", "-i", "pipe:0")
	}
	args = append(args, e.codec...)
	args = append(args, "-an", "-g", "45", "-b:v", "3500k", "-maxrate", "4500k", "-bufsize", "650k", "-bsf:v", "h264_metadata=aud=insert", "-flush_packets", "1", "-f", "h264", "pipe:1")
	cmd := exec.CommandContext(ctx, "/usr/bin/ffmpeg", args...)
	cmd.SysProcAttr = &syscall.SysProcAttr{Pdeathsig: syscall.SIGKILL}
	return cmd
}

func selectEncoder(ctx context.Context) encoder {
	for _, e := range encoders {
		if e.device == "" {
			return e
		}
		if _, err := os.Stat(e.device); err != nil {
			continue
		}
		probe, stop := context.WithTimeout(ctx, 1200*time.Millisecond)
		err := e.command(probe, true).Run()
		stop()
		if err == nil {
			return e
		}
	}
	return encoders[len(encoders)-1]
}

// FFmpeg inserts access unit delimiters. Never split at slice or parameter-set boundaries.
var delimiter = []byte{0, 0, 0, 1, 9}

func splitFrame(data []byte, eof bool) (int, []byte, error) {
	if len(data) > len(delimiter) {
		if i := bytes.Index(data[len(delimiter):], delimiter); i >= 0 {
			n := i + len(delimiter)
			return n, data[:n], nil
		}
	}
	if eof && len(data) > 0 {
		return len(data), data, nil
	}
	return 0, nil, nil
}

func encode(ctx context.Context, input io.Reader, track *webrtc.TrackLocalStaticSample) error {
	ctx, stop := context.WithCancel(ctx)
	defer stop()
	cmd := selectEncoder(ctx).command(ctx, false)
	stdin, err := cmd.StdinPipe()
	if err != nil {
		return err
	}
	out, err := cmd.StdoutPipe()
	if err != nil {
		return err
	}
	if err = cmd.Start(); err != nil {
		return err
	}
	defer func() { stop(); _ = cmd.Wait() }()
	go func() { _, _ = io.Copy(stdin, input); _ = stdin.Close() }()
	frames := bufio.NewScanner(out)
	frames.Split(splitFrame)
	frames.Buffer(make([]byte, 128*1024), 4*1024*1024)
	// Timestamp against a smoothed clock. Encoder bursts must not translate
	// into a succession of near-zero durations followed by a playback stall.
	clock := time.Now()
	period := time.Second / 60
	for frames.Scan() {
		now := time.Now()
		drift := now.Sub(clock)
		if drift > 150*time.Millisecond {
			clock = now
			drift = 0
		}
		interval := min(max(period+drift/4, time.Second/120), time.Second/8)
		period = (period*7 + interval) / 8
		clock = clock.Add(interval)
		if err = track.WriteSample(media.Sample{Data: frames.Bytes(), Duration: interval}); err != nil {
			return err
		}
	}
	if frames.Err() != nil {
		return frames.Err()
	}
	return errors.New("encoder stopped")
}
