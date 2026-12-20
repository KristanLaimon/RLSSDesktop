package main

import (
	"archive/zip"
	"bytes"
	"crypto/sha256"
	"embed"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
)

//go:embed payload/*
var payload embed.FS

func prepareRuntime(base string) (string, error) {
	data, err := payload.ReadFile("payload/runtime.zip")
	if err != nil {
		return "", errors.New("Falta el runtime embebido. Compila el ejecutable con Build-Portable.ps1")
	}
	return unpackRuntime(base, data)
}

func unpackRuntime(base string, data []byte) (string, error) {
	target := filepath.Join(base, fmt.Sprintf("%x", sha256.Sum256(data)))
	executable := filepath.Join(target, "lunaria-sideswipe.exe")
	if _, err := os.Stat(executable); err == nil {
		return target, nil
	}
	archive, err := zip.NewReader(bytes.NewReader(data), int64(len(data)))
	if err != nil {
		return "", err
	}
	if err := os.MkdirAll(base, 0700); err != nil {
		return "", err
	}
	staging, err := os.MkdirTemp(base, "extract-*")
	if err != nil {
		return "", err
	}
	defer os.RemoveAll(staging)
	for _, entry := range archive.File {
		name, err := filepath.Localize(entry.Name)
		if err != nil || !entry.Mode().IsRegular() {
			return "", fmt.Errorf("Archivo inesperado en el runtime: %q", entry.Name)
		}
		if err := unpackRuntimeFile(filepath.Join(staging, name), entry); err != nil {
			return "", err
		}
	}
	if _, err := os.Stat(filepath.Join(staging, "lunaria-sideswipe.exe")); err != nil {
		return "", err
	}
	if err := os.Rename(staging, target); err != nil {
		if _, otherErr := os.Stat(executable); otherErr != nil {
			return "", err
		}
	}
	return target, nil
}

func unpackRuntimeFile(path string, entry *zip.File) error {
	if err := os.MkdirAll(filepath.Dir(path), 0700); err != nil {
		return err
	}
	input, err := entry.Open()
	if err != nil {
		return err
	}
	defer input.Close()
	output, err := os.OpenFile(path, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0700)
	if err != nil {
		return err
	}
	_, copyErr := io.Copy(output, input)
	return errors.Join(copyErr, output.Close())
}
