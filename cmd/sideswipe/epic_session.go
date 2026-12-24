package main

import (
	"errors"
	"os"
	"path/filepath"
)

const epicProfilePackage = "com.Psyonix.RL2D"

func clearEpicSession(dataRoot string) (bool, error) {
	profile := filepath.Join(dataRoot, "data", epicProfilePackage)
	paths := []string{
		filepath.Join(profile, "shared_prefs", "EOS_KeychainPreferences.xml"),
		filepath.Join(profile, "external", "files", "eos_cache"),
	}
	removed := false
	for _, path := range paths {
		if _, err := os.Lstat(path); errors.Is(err, os.ErrNotExist) {
			continue
		} else if err != nil {
			return removed, err
		}
		if err := os.RemoveAll(path); err != nil {
			return removed, err
		}
		removed = true
	}
	return removed, nil
}
