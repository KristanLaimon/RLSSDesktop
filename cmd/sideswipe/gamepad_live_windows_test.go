package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestWriteLiveGamepadSettings(t *testing.T) {
	path := filepath.Join(t.TempDir(), "gamepad")
	for _, scenario := range []struct {
		selection gamepadSelection
		mapping   string
		want      string
	}{
		{gamepadSelection{slot: "0", guid: "guid", name: "Controller"}, "A=B", "RLSSPAD1\n0\nguid\nController\nA=B\nEND\n"},
		{gamepadSelection{slot: "1", guid: "other", name: "Second"}, "A=X", "RLSSPAD1\n1\nother\nSecond\nA=X\nEND\n"},
		{gamepadSelection{}, "", "RLSSPAD1\n\n\n\n\nEND\n"},
	} {
		if err := writeLiveGamepadSettings(path, scenario.selection, scenario.mapping); err != nil {
			t.Fatal(err)
		}
		data, err := os.ReadFile(path)
		if err != nil || string(data) != scenario.want {
			t.Fatalf("live settings = %q, %v; want %q", data, err, scenario.want)
		}
	}
	for _, invalid := range []string{"A=B\nEND\n", strings.Repeat("A", 4097)} {
		if err := writeLiveGamepadSettings(path, gamepadSelection{}, invalid); err == nil {
			t.Fatalf("accepted invalid mapping %q", invalid[:8])
		}
	}
	data, _ := os.ReadFile(path)
	if string(data) != "RLSSPAD1\n\n\n\n\nEND\n" {
		t.Fatal("invalid settings replaced the previous settings")
	}
}
