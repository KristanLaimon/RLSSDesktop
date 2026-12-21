package main

import (
	"io"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestLuaModsReadRenderStats(t *testing.T) {
	dir := t.TempDir()
	example := filepath.Join("..", "..", "mods", "stats.lua")
	broken := filepath.Join(dir, "broken.lua")
	if err := os.WriteFile(broken, []byte(`
sideswipe.on("render.stats", function() error("test error") end)
`), 0600); err != nil {
		t.Fatal(err)
	}
	path := filepath.Join(dir, "latest.log")
	outputPath := filepath.Join(dir, "latest.mods.log")
	if err := os.WriteFile(outputPath, []byte("previous session\n"), 0600); err != nil {
		t.Fatal(err)
	}
	gameLog, err := os.Create(path)
	if err != nil {
		t.Fatal(err)
	}
	defer gameLog.Close()
	gameDone := make(chan struct{})
	finished := make(chan struct{})
	session, err := prepareLuaMods([]string{broken, example}, path, 60)
	if err != nil {
		t.Fatal(err)
	}
	go func() {
		defer close(finished)
		session.run(path, nil, gameDone)
	}()
	_, err = io.WriteString(gameLog, "other output\n[rlssdesk-render-v1] 50 0 19000000 26000000\n"+
		"[rlssdesk-render-v1] 50 833333333 19000000 26000000\n"+
		"[rlssdesk-render-v1] 50 1000000000 25000000 35000000\n")
	close(gameDone)
	if err != nil {
		t.Fatal(err)
	}
	<-finished
	output, err := os.ReadFile(outputPath)
	if err != nil {
		t.Fatal(err)
	}
	if strings.Contains(string(output), "previous session") {
		t.Fatalf("previous session is still in the latest mods log: %s", output)
	}
	for _, want := range []string{"[stats.lua] 60.0 FPS | P95 19.00 ms | max 26.00 ms | 50 intervalos", "[stats.lua] 50.0 FPS"} {
		if !strings.Contains(string(output), want) {
			t.Errorf("missing %q in %s", want, output)
		}
	}
	if strings.Count(string(output), "Callback desactivado") != 1 || strings.Count(string(output), "[stats.lua]") != 2 {
		t.Fatalf("expected one callback error and two FPS events, got %s", output)
	}
}

func TestListLuaModsSkipsRetiredExamples(t *testing.T) {
	dir := t.TempDir()
	for _, name := range []string{"unlock_fps.lua", "Discord_Presence.LUA", "stats.lua"} {
		if err := os.WriteFile(filepath.Join(dir, name), nil, 0600); err != nil {
			t.Fatal(err)
		}
	}
	paths, err := listLuaMods(dir)
	if err != nil || len(paths) != 1 || paths[0] != filepath.Join(dir, "stats.lua") {
		t.Fatalf("listLuaMods: %v, %v", paths, err)
	}
}
