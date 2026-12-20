package main

import (
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"strings"
)

func applySideswipeFrameLimit(data string, fps int) error {
	if fps < 30 || fps > 180 {
		return fmt.Errorf("objetivo de FPS fuera de rango: %d", fps)
	}
	path := filepath.Join(data, sideswipeSaved, "files", sideswipeUESaved, "Config/Android/GameUserSettings.ini")
	contents, err := os.ReadFile(path)
	if err != nil && !errors.Is(err, os.ErrNotExist) {
		return err
	}
	updated := updateFrameLimitINI(string(contents), fps)
	if updated == string(contents) {
		return nil
	}
	dir := filepath.Dir(path)
	if err := os.MkdirAll(dir, 0700); err != nil {
		return err
	}
	temp, err := os.CreateTemp(dir, ".frame-limit-*.ini")
	if err != nil {
		return err
	}
	defer os.Remove(temp.Name())
	_, writeErr := temp.WriteString(updated)
	if err := errors.Join(writeErr, temp.Close()); err != nil {
		return err
	}
	return os.Rename(temp.Name(), path)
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
