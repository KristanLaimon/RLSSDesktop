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
	savePath := filepath.Join(saved, "SaveGames", "SaveData_Global.sav")
	if err := os.MkdirAll(filepath.Dir(savePath), 0700); err != nil {
		t.Fatal(err)
	}
	original := []byte("\x11\xba\x05\xf0other preferences" +
		"\x07\x00\x00\x00MaxFPS\x00\x0e\x00\x00\x00FloatProperty\x00\x04\x00\x00\x00\x00\x00\x00\x00\x00")
	valueOffset := len(original)
	original = binary.LittleEndian.AppendUint32(original, math.Float32bits(60))
	original = append(original, "remaining properties"...)
	if err := os.WriteFile(savePath, original, 0600); err != nil {
		t.Fatal(err)
	}
	if err := applySideswipeFrameLimit(data, 181); err == nil {
		t.Fatal("an FPS target above 180 was accepted")
	}

	for _, fps := range []int{180, 60} {
		if err := applySideswipeFrameLimit(data, fps); err != nil {
			t.Fatal(err)
		}
		got, err := os.ReadFile(savePath)
		if err != nil {
			t.Fatal(err)
		}
		want := bytes.Clone(original)
		binary.LittleEndian.PutUint32(want[valueOffset:], math.Float32bits(float32(fps)))
		if !bytes.Equal(got, want) {
			t.Fatalf("MaxFPS update for %d did not preserve the rest of the save", fps)
		}
	}

	truncated := bytes.Clone(original[:valueOffset+2])
	if updateSavedFrameLimit(truncated, 180) || !bytes.Equal(truncated, original[:valueOffset+2]) {
		t.Fatal("a truncated MaxFPS property was modified")
	}
}
