package main

import (
	"archive/zip"
	"bytes"
	"os"
	"path/filepath"
	"testing"
)

func TestUnpackRuntime(t *testing.T) {
	base := t.TempDir()
	data := runtimeArchive(t, "lunaria-sideswipe.exe")
	target, err := unpackRuntime(base, data)
	if err != nil {
		t.Fatal(err)
	}
	file, err := os.ReadFile(filepath.Join(target, "lunaria-sideswipe.exe"))
	if err != nil || string(file) != "fixture" {
		t.Fatalf("extracted file = %q, %v", file, err)
	}
	if second, err := unpackRuntime(base, data); err != nil || second != target {
		t.Fatalf("second extraction = %q, %v", second, err)
	}
	if _, err := unpackRuntime(base, runtimeArchive(t, "../lunaria-sideswipe.exe")); err == nil {
		t.Fatal("archive path traversal accepted")
	}
}

func runtimeArchive(t *testing.T, name string) []byte {
	t.Helper()
	var data bytes.Buffer
	writer := zip.NewWriter(&data)
	file, err := writer.Create(name)
	if err != nil {
		t.Fatal(err)
	}
	if _, err := file.Write([]byte("fixture")); err != nil {
		t.Fatal(err)
	}
	if err := writer.Close(); err != nil {
		t.Fatal(err)
	}
	return data.Bytes()
}
