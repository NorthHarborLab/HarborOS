package main

import (
	"bytes"
	"context"
	"encoding/binary"
	"errors"
	"io"
	"time"

	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
)

// One bounded access unit per pipe record. NAL start codes are not frame boundaries.
func readDesktop(input io.Reader) ([]byte, error) {
	var size uint32
	if err := binary.Read(input, binary.BigEndian, &size); err != nil {
		return nil, err
	}
	if size < 5 || size > 2*1024*1024 {
		return nil, errors.New("invalid desktop frame length")
	}
	payload := make([]byte, size)
	if _, err := io.ReadFull(input, payload); err != nil {
		return nil, err
	}
	if !bytes.HasPrefix(payload, []byte{0, 0, 0, 1}) && !bytes.HasPrefix(payload, []byte{0, 0, 1}) {
		return nil, errors.New("invalid desktop frame")
	}
	return payload, nil
}

func relayDesktop(ctx context.Context, input io.Reader, track *webrtc.TrackLocalStaticSample) error {
	last := time.Now()
	for ctx.Err() == nil {
		data, err := readDesktop(input)
		if err != nil {
			return err
		}
		now := time.Now()
		period := min(max(now.Sub(last), time.Second/60), time.Second/12)
		last = now
		if err = track.WriteSample(media.Sample{Data: data, Duration: period}); err != nil {
			return err
		}
	}
	return ctx.Err()
}
