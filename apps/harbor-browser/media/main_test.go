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
