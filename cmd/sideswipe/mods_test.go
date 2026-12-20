package main

import (
	"io"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	lua "github.com/yuin/gopher-lua"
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

func TestDiscordModPublishesObservedMatch(t *testing.T) {
	session, err := prepareLuaMods([]string{filepath.Join("..", "..", "mods", "discord_presence.lua")}, filepath.Join(t.TempDir(), "game.log"), 60)
	if err != nil {
		t.Fatal(err)
	}
	defer session.close()
	var published []discordActivity
	session.publishPresence = func(activity discordActivity) { published = append(published, activity) }
	start := time.Unix(1700000000, 0)
	matchLog := newSideswipeMatchLog(t.TempDir())
	matchLog.observe("LogLoad: LoadMap: 192.0.2.1:9027/Game/RL2D/Maps/Arenas/Mountain/Stadium_Mountain_P?SessionID=test?game=/Game/RL2D/Core/GameModes/Soccar/Variants/BP_Soccar_MedPace.BP_Soccar_MedPace_C", start)
	if matchLog.match.state != "loading" || !matchLog.match.ends.IsZero() {
		t.Fatalf("expected to wait for the intro: %+v", matchLog.match)
	}
	matchLog.observe("LogPlayerController_RL: Warning: Map intro finished", start)
	match := matchLog.match
	session.dispatch(matchStateEvent, map[string]lua.LValue{
		"state": lua.LString(match.state), "mode": lua.LString(match.mode),
		"estimatedEndTimestamp": lua.LNumber(match.ends.Unix()),
	})
	if len(published) != 1 || published[0].Details != "En partida · Fútbol en línea" || published[0].Timestamps.End != start.Unix()+120 {
		t.Fatalf("unexpected activity: %+v", published)
	}
	matchLog.observe("LogNet: World NetDriver shutdown IpNetDriver_1 [GameNetDriver]", start.Add(time.Minute))
	if matchLog.match.state != "menu" || !matchLog.match.ends.IsZero() {
		t.Fatalf("expected to clear the match: %+v", matchLog.match)
	}
}

func TestFPSModOnlyUpdatesSideswipeLimit(t *testing.T) {
	dir := t.TempDir()
	session, err := prepareLuaMods([]string{filepath.Join("..", "..", "mods", "unlock_fps.lua")}, filepath.Join(dir, "game.log"), 180)
	if err != nil {
		t.Fatal(err)
	}
	defer session.close()
	settings := "[/Script/RL2D.GameUserSettings_RL]\r\nbUseVSync=True\r\nFrameRateLimit=60.000000\r\n[Other]\r\nFrameRateLimit=45.000000\r\n"
	if session.frameRate != 180 {
		t.Fatalf("Lua requested %d FPS", session.frameRate)
	}
	if got, want := updateFrameLimitINI(settings, session.frameRate), strings.Replace(settings, "FrameRateLimit=60", "FrameRateLimit=180", 1); got != want {
		t.Errorf("updated settings %q, want %q", got, want)
	}
}
