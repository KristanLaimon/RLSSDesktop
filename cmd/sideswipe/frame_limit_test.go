package main

import (
	"bytes"
	"encoding/binary"
	"math"
	"os"
	"path/filepath"
	"testing"
)

func TestApplySideswipeFrameLimitUsesSavedGraphicsPreference(t *testing.T) {
	data := t.TempDir()
	saved := filepath.Join(data, sideswipeSaved, "files", sideswipeUESaved)
	saveDir := filepath.Join(saved, "SaveGames")
	if err := os.MkdirAll(saveDir, 0700); err != nil {
		t.Fatal(err)
	}
	original := []byte("\x11\xba\x05\xf0other preferences" +
		"\x07\x00\x00\x00MaxFPS\x00\x0e\x00\x00\x00FloatProperty\x00\x04\x00\x00\x00\x00\x00\x00\x00\x00")
	valueOffset := len(original)
	original = binary.LittleEndian.AppendUint32(original, math.Float32bits(60))
	original = append(original, "remaining properties"...)
	// Each profile can have a different limit. The global save already
	// matches the first request, so it must not short-circuit the other saves.
	global := bytes.Clone(original)
	binary.LittleEndian.PutUint32(global[valueOffset:], math.Float32bits(180))
	saves := map[string][]byte{
		"SaveData_Global.sav":                           global,
		"SaveData_0123456789abcdef0123456789abcdef.sav": original,
		"SaveData_fedcba9876543210fedcba9876543210.sav": original,
		"DeviceSave.sav":                                original,
	}
	for name, contents := range saves {
		if err := os.WriteFile(filepath.Join(saveDir, name), contents, 0600); err != nil {
			t.Fatal(err)
		}
	}
	if err := applySideswipeFrameLimit(data, 181); err == nil {
		t.Fatal("an FPS target above 180 was accepted")
	}

	for _, fps := range []int{180, 60} {
		if err := applySideswipeFrameLimit(data, fps); err != nil {
			t.Fatal(err)
		}
		for name, contents := range saves {
			got, err := os.ReadFile(filepath.Join(saveDir, name))
			if err != nil {
				t.Fatal(err)
			}
			want := bytes.Clone(contents)
			if name != "DeviceSave.sav" {
				binary.LittleEndian.PutUint32(want[valueOffset:], math.Float32bits(float32(fps)))
			}
			if !bytes.Equal(got, want) {
				t.Fatalf("unexpected contents in %s after setting %d FPS", name, fps)
			}
		}
	}

	truncated := bytes.Clone(original[:valueOffset+2])
	if updateSavedFrameLimit(truncated, 180) || !bytes.Equal(truncated, original[:valueOffset+2]) {
		t.Fatal("a truncated MaxFPS property was modified")
	}
}
