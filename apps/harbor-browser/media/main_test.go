package main

import (
	"bufio"
	"bytes"
	"strings"
	"testing"
)

func TestCredentialsOnly(t *testing.T) {
	line := "abcd " + strings.Repeat("x", 22) + " " + strings.Repeat("AA:", 31) + "FF"
	if _, err := answer(line); err != nil {
		t.Fatal(err)
	}
	for _, invalid := range []string{"", line + "\r\na=candidate:1", line + "\n", line[:len(line)-1], "x y z"} {
		if _, err := answer(invalid); err == nil {
			t.Fatal("accepted invalid credentials")
		}
	}
}

func TestFrameBoundaries(t *testing.T) {
	frame := []byte{0, 0, 0, 1, 9, 240, 0, 0, 0, 1, 103, 7, 0, 0, 1, 101, 6}
	frames := bufio.NewScanner(bytes.NewReader(bytes.Repeat(frame, 3)))
	frames.Split(splitFrame)
	count := 0
	for frames.Scan() {
		if !bytes.Equal(frames.Bytes(), frame) {
			t.Fatal("split H.264 access unit")
		}
		count++
	}
	if count != 3 || frames.Err() != nil {
		t.Fatalf("got %d frames", count)
	}
}

func TestDesktopBoundaries(t *testing.T) {
	frame := []byte{0, 0, 0, 1, 103, 7, 0, 0, 1, 101, 6}
	record := append([]byte{0, 0, 0, byte(len(frame))}, frame...)
	r := bytes.NewReader(bytes.Repeat(record, 2))
	for i := 0; i < 2; i++ {
		if got, err := readDesktop(r); err != nil || !bytes.Equal(got, frame) {
			t.Fatal("lost access unit")
		}
	}
	for _, invalid := range [][]byte{record[:8], {0, 0, 0, 0}, {255, 255, 255, 255}, {0, 0, 0, 5, 1, 2, 3, 4, 5}} {
		if _, err := readDesktop(bytes.NewReader(invalid)); err == nil {
			t.Fatal("invalid access unit accepted")
		}
	}
}
