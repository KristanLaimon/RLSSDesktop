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
	example := filepath.Join("..", "..", "mods", "fps.lua")
	broken := filepath.Join(dir, "broken.lua")
	if err := os.WriteFile(broken, []byte(`
sideswipe.on("render.stats", function() error("test error") end)
`), 0600); err != nil {
		t.Fatal(err)
	}
	path := filepath.Join(dir, "lunaria-test.log")
	gameLog, err := os.Create(path)
	if err != nil {
		t.Fatal(err)
	}
	defer gameLog.Close()
	gameDone := make(chan struct{})
	finished := make(chan error, 1)
	go func() {
		finished <- runLuaMods([]string{broken, example}, path, gameDone)
	}()
	_, err = io.WriteString(gameLog, "other output\n[rlssdesk-render-v1] 50 0 19000000 26000000\n"+
		"[rlssdesk-render-v1] 50 833333333 19000000 26000000\n"+
		"[rlssdesk-render-v1] 50 1000000000 25000000 35000000\n")
	close(gameDone)
	if err != nil {
		t.Fatal(err)
	}
	if err := <-finished; err != nil {
		t.Fatal(err)
	}
	output, err := os.ReadFile(filepath.Join(dir, "lunaria-test.mods.log"))
	if err != nil {
		t.Fatal(err)
	}
	for _, want := range []string{"[fps.lua] 60.0 FPS | P95 19.00 ms | max 26.00 ms | 50 intervalos", "[fps.lua] 50.0 FPS"} {
		if !strings.Contains(string(output), want) {
			t.Errorf("missing %q in %s", want, output)
		}
	}
	if strings.Count(string(output), "Callback desactivado") != 1 || strings.Count(string(output), "[fps.lua]") != 2 {
		t.Fatalf("expected one callback error and two FPS events, got %s", output)
	}
}
