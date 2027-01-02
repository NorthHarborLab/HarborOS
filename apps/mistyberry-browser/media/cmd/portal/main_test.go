package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestFileURIs(t *testing.T) {
	dir := t.TempDir()
	sub := strings.Repeat("a", 32)
	folder := filepath.Join(dir, "uploads", sub)
	if err := os.MkdirAll(folder, 0750); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(folder, "a #.txt"), []byte("hello"), 0640); err != nil {
		t.Fatal(err)
	}
	if err := os.Symlink("a #.txt", filepath.Join(folder, "link")); err != nil {
		t.Fatal(err)
	}
	path := sub + "/a #.txt"
	if got := fileURIs(dir, []string{path}, false); len(got) != 1 || !strings.HasSuffix(got[0], "/a%20%23.txt") {
		t.Fatal(got)
	}
	for _, files := range [][]string{{"../config"}, {sub + "/link"}, {sub + "/../other"}, {sub + "/."}, {path, path}, {path, "/etc/passwd"}} {
		if fileURIs(dir, files, false) != nil {
			t.Fatalf("unexpected file %v", files)
		}
	}
	if fileURIs(dir, []string{path, sub + "/link"}, true) != nil {
		t.Fatal("partial selection")
	}
}

func TestNativeBookmarkChanges(t *testing.T) {
	dir := t.TempDir()
	path := filepath.Join(dir, "profile", "Default", "Bookmarks")
	if err := os.MkdirAll(filepath.Dir(path), 0700); err != nil {
		t.Fatal(err)
	}
	write := func(text string) {
		t.Helper()
		if err := os.WriteFile(path, []byte(text), 0600); err != nil {
			t.Fatal(err)
		}
	}
	snapshot := `{"roots":{"bookmark_bar":{"children":[{"type":"url","guid":"82ef5574-2c3b-4a5d-84c8-c9e71dc2b964","name":"first","url":"https://example.org/"},{"type":"url","guid":"6e219312-785e-4733-a97c-8e1abbc84936","name":"local","url":"file:///etc/passwd"}]}}}`
	write(snapshot)
	b, err := watchBookmarks(dir)
	if err != nil {
		t.Fatal(err)
	}
	defer b.Close()
	var changes []event
	notify := func(e event) { changes = append(changes, e) }
	b.scan(notify)
	write("{")
	b.scan(notify)
	if len(changes) != 0 {
		t.Fatal("initial or incomplete file emitted changes")
	}
	write(strings.Replace(snapshot, "first", "renamed", 1))
	b.scan(notify)
	b.scan(notify)
	write(`{"roots":{"bookmark_bar":{"children":[]}}}`)
	b.scan(notify)
	if len(changes) != 2 || changes[0].Kind != "bookmark" || changes[0].Title != "renamed" || changes[1].Kind != "removed" {
		t.Fatalf("unexpected events %#v", changes)
	}
}
