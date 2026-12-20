package main

import (
	"bytes"
	"encoding/binary"
	"errors"
	"fmt"
	"math"
	"os"
	"path/filepath"
	"strconv"
	"strings"
)

func applySideswipeFrameLimit(data string, fps int) error {
	if fps < 30 || fps > 180 {
		return fmt.Errorf("objetivo de FPS fuera de rango: %d", fps)
	}
	saved := filepath.Join(data, sideswipeSaved, "files", sideswipeUESaved)
	path := filepath.Join(saved, "Config/Android/GameUserSettings.ini")
	contents, err := os.ReadFile(path)
	if err != nil && !errors.Is(err, os.ErrNotExist) {
		return err
	}
	updated := updateFrameLimitINI(string(contents), fps)
	if updated != string(contents) {
		if err := writeFrameLimitFile(path, []byte(updated)); err != nil {
			return err
		}
	}
	// Sideswipe loads the global preference first and the player's preference after login.
	saveDir := filepath.Join(saved, "SaveGames")
	saves, err := os.ReadDir(saveDir)
	if errors.Is(err, os.ErrNotExist) {
		return nil
	}
	if err != nil {
		return err
	}
	for _, save := range saves {
		name := save.Name()
		if !save.Type().IsRegular() || !strings.HasPrefix(name, "SaveData_") || !strings.HasSuffix(name, ".sav") {
			continue
		}
		path := filepath.Join(saveDir, name)
		contents, err := os.ReadFile(path)
		if err != nil {
			return err
		}
		if updateSavedFrameLimit(contents, fps) {
			if err := writeFrameLimitFile(path, contents); err != nil {
				return err
			}
		}
	}
	return nil
}

func writeFrameLimitFile(path string, contents []byte) error {
	dir := filepath.Dir(path)
	if err := os.MkdirAll(dir, 0700); err != nil {
		return err
	}
	temp, err := os.CreateTemp(dir, ".frame-limit-*")
	if err != nil {
		return err
	}
	defer os.Remove(temp.Name())
	_, writeErr := temp.Write(contents)
	if err := errors.Join(writeErr, temp.Close()); err != nil {
		return err
	}
	return os.Rename(temp.Name(), path)
}

func updateSavedFrameLimit(contents []byte, fps int) bool {
	const saveHeader = "\x11\xba\x05\xf0"
	// Unreal's serialized property tag: name, type, 4-byte payload, array index 0, no GUID.
	tag := []byte("\x07\x00\x00\x00MaxFPS\x00\x0e\x00\x00\x00FloatProperty\x00\x04\x00\x00\x00\x00\x00\x00\x00\x00")
	if !bytes.HasPrefix(contents, []byte(saveHeader)) || bytes.Count(contents, tag) != 1 {
		return false
	}
	value := contents[bytes.Index(contents, tag)+len(tag):]
	bits := math.Float32bits(float32(fps))
	if len(value) < 4 || binary.LittleEndian.Uint32(value) == bits {
		return false
	}
	binary.LittleEndian.PutUint32(value, bits)
	return true
}

func updateFrameLimitINI(contents string, fps int) string {
	const section = "[/Script/RL2D.GameUserSettings_RL]"
	lineEnding := "\n"
	if strings.Contains(contents, "\r\n") {
		lineEnding = "\r\n"
	}
	lines := strings.Split(strings.TrimSuffix(contents, lineEnding), lineEnding)
	if contents == "" {
		lines = nil
	}
	found, inside, frameRateFound := false, false, false
	frameRate := "FrameRateLimit=" + strconv.Itoa(fps) + ".000000"
	var output []string
	for _, line := range lines {
		trimmed := strings.TrimSpace(strings.TrimPrefix(line, "\ufeff"))
		if strings.HasPrefix(trimmed, "[") {
			if inside && !frameRateFound {
				output = append(output, frameRate)
				frameRateFound = true
			}
			inside = strings.EqualFold(trimmed, section)
			found = found || inside
		}
		if key, _, ok := strings.Cut(trimmed, "="); inside && ok && strings.EqualFold(strings.TrimSpace(key), "FrameRateLimit") {
			line = frameRate
			frameRateFound = true
		}
		output = append(output, line)
	}
	if !found {
		output = append(output, section)
		if contents == "" {
			output = append(output, "Version=5")
		}
	}
	if !frameRateFound {
		output = append(output, frameRate)
	}
	return strings.Join(output, lineEnding) + lineEnding
}
