package main

import (
	"os"
	"path/filepath"
	"testing"
)

func writeTestFile(t *testing.T, path, content string) {
	t.Helper()
	if err := os.MkdirAll(filepath.Dir(path), 0700); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(path, []byte(content), 0600); err != nil {
		t.Fatal(err)
	}
}

func TestClearEpicSession(t *testing.T) {
	root := t.TempDir()
	profile := filepath.Join(root, "data", epicProfilePackage)
	keychain := filepath.Join(profile, "shared_prefs", "EOS_KeychainPreferences.xml")
	otherPreferences := filepath.Join(profile, "shared_prefs", "other.xml")
	cache := filepath.Join(profile, "external", "files", "eos_cache")
	cachedSave := filepath.Join(cache, "datastorage", "EosSaveData")
	save := filepath.Join(profile, "files", "UE4Game", "RL2D", "RL2D", "Saved", "SaveGames", "SaveData.sav")
	writeTestFile(t, keychain, "<map/>")
	writeTestFile(t, otherPreferences, "<map/>")
	writeTestFile(t, cachedSave, "cached")
	writeTestFile(t, save, "progress")

	removed, err := clearEpicSession(root)
	if err != nil || !removed {
		t.Fatalf("first clear = %v, %v; want removed without error", removed, err)
	}
	for _, gone := range []string{keychain, cache} {
		if _, err := os.Lstat(gone); !os.IsNotExist(err) {
			t.Errorf("%s still exists after clear: %v", gone, err)
		}
	}
	for _, kept := range []string{otherPreferences, save} {
		if _, err := os.Stat(kept); err != nil {
			t.Errorf("%s should be kept: %v", kept, err)
		}
	}

	if removed, err := clearEpicSession(root); err != nil || removed {
		t.Fatalf("second clear = %v, %v; want nothing removed", removed, err)
	}
	if removed, err := clearEpicSession(t.TempDir()); err != nil || removed {
		t.Fatalf("clear on empty root = %v, %v; want nothing removed", removed, err)
	}
}
