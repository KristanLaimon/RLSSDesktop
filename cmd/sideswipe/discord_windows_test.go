package main

import (
	"context"
	"encoding/binary"
	"encoding/json"
	"io"
	"net"
	"os"
	"path/filepath"
	"testing"
	"time"
)

func TestDiscordPresenceResetsLatestLog(t *testing.T) {
	dir := t.TempDir()
	path := filepath.Join(dir, "latest.discord.log")
	if err := os.WriteFile(path, []byte("previous session\n"), 0600); err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	<-startDiscordPresence(ctx, newSideswipeMatchLog(dir, english), nil, filepath.Join(dir, "latest.log"))
	contents, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	if len(contents) != 0 {
		t.Fatalf("previous session is still in the latest Discord log: %s", contents)
	}
}

func TestDiscordActivityRPC(t *testing.T) {
	client, server := net.Pipe()
	defer client.Close()
	defer server.Close()
	_ = client.SetDeadline(time.Now().Add(time.Second))
	serverErr := make(chan error, 1)
	activities := make(chan map[string]any, 2)
	go func() {
		for range 2 {
			var header [8]byte
			if _, err := io.ReadFull(server, header[:]); err != nil {
				serverErr <- err
				return
			}
			payload := make([]byte, binary.LittleEndian.Uint32(header[4:]))
			if _, err := io.ReadFull(server, payload); err != nil {
				serverErr <- err
				return
			}
			var request struct {
				Command string `json:"cmd"`
				Nonce   string `json:"nonce"`
				Args    struct {
					Activity map[string]any `json:"activity"`
				} `json:"args"`
			}
			if err := json.Unmarshal(payload, &request); err != nil {
				serverErr <- err
				return
			}
			activities <- request.Args.Activity
			response, _ := json.Marshal(map[string]string{"cmd": request.Command, "nonce": request.Nonce})
			if err := writeDiscordFrame(server, discordFrame, response); err != nil {
				serverErr <- err
				return
			}
		}
		serverErr <- nil
	}()
	activity := discordActivity{Details: "En partida", State: "Dobles · 1:0", EndTimestamp: 1700000120}
	if err := setDiscordActivity(client, 1, &activity); err != nil {
		t.Fatal(err)
	}
	if err := setDiscordActivity(client, 2, nil); err != nil {
		t.Fatal(err)
	}
	if err := <-serverErr; err != nil {
		t.Fatal(err)
	}
	first, last := <-activities, <-activities
	stamp, ok := first["timestamps"].(map[string]any)
	if !ok || stamp["end"] != float64(activity.EndTimestamp) || first["details"] != activity.Details || first["state"] != activity.State || last != nil {
		t.Fatalf("unexpected set/clear payloads: %v / %v", first, last)
	}
}

func TestDiscordPresenceUsesLocalMatchClock(t *testing.T) {
	start := time.Unix(1700000000, 0)
	game := newSideswipeMatchLog(t.TempDir(), spanish)
	game.observe("LogLoad: LoadMap: 192.0.2.1:9027/Game/RL2D/Maps/Arenas/Stadium?SessionID=test?game=BP_Soccar_C", start)
	game.observe("LogPlayerController_RL: Warning: Map intro finished", start)
	friendUpdate := "LogOnline: OSS: EOSSDK-LogEOSPresence: Received presence update. LocalUserId=[local] PresenceUserId=[friend] RichText=[Doubles 1:1 [1:14 remaining]]"
	game.observe(friendUpdate, start)
	if activity := discordActivityForMatch(game.match, start, spanish); activity.EndTimestamp != 0 || activity.State != "Fútbol en línea" {
		t.Fatalf("the intro and friends must not start a timer: %+v", activity)
	}
	const localUpdate = "LogOnline: OSS: EOSSDK-LogEOSPresence: Updating Presence to Online. LocalUserId=[local] RichText="
	now := start.Add(time.Minute)
	game.observe(localUpdate+"[Dobles 2:1 [1:19 quedan]]", now)
	if activity := discordActivityForMatch(game.match, now, spanish); activity.EndTimestamp != now.Unix()+79 || activity.State != "Dobles · 2:1" {
		t.Fatalf("unexpected local scoreboard: %+v", activity)
	}
	if activity := discordActivityForMatch(game.match, now.Add(80*time.Second), spanish); activity.EndTimestamp != 0 {
		t.Fatalf("stale countdown: %+v", activity)
	}
	game.observeRuntime("[rlssdesk-clock-v1] ready", now)
	game.observeRuntime("[rlssdesk-clock-v1] Dobles 2:2 [0:18 quedan]", now)
	if activity := discordActivityForMatch(game.match, now, spanish); activity.EndTimestamp != now.Unix()+18 {
		t.Fatalf("unexpected clock from the native hook: %+v", activity)
	}
	game.observeRuntime("[rlssdesk-clock-v1] Dobles 2:2 [Tiempo adicional]", now)
	game.observe(localUpdate+"[Dobles 2:1 [1:19 quedan]]", now)
	if activity := discordActivityForMatch(game.match, now, spanish); activity.EndTimestamp != 0 || activity.State != "Dobles · 2:2 · Tiempo adicional" {
		t.Fatalf("unexpected overtime: %+v", activity)
	}
	game.observe("LogNet: World NetDriver shutdown IpNetDriver_1 [GameNetDriver]", now)
	game.observeRuntime("[rlssdesk-clock-v1] Dobles 2:2 [0:00 quedan]", now)
	if activity := discordActivityForMatch(game.match, now, spanish); activity.Details != "En el menú" || activity.State != "" || activity.EndTimestamp != 0 {
		t.Fatalf("a late scoreboard must not resurrect the match: %+v", activity)
	}
}

func TestDiscordPresenceTracksWidgetLifecycle(t *testing.T) {
	game := newSideswipeMatchLog(t.TempDir(), english)
	for _, transition := range []struct{ event, screen string }{
		{"+ 10 garage", "garage"},
		{"+ 11 garage", "garage"},
		{"- 11 garage", "garage"},
		{"- 10 garage", ""},
		{"+ 20 store", "store"},
		{"+ 20 store", "store"},
		{"- 20 other", "store"},
		{"- 20 store", ""},
		{"+ 30 season_pass", "season_pass"},
		{"- 30 season_pass", ""},
	} {
		game.observeRuntime("[rlssdesk-ui-v1] "+transition.event, time.Now())
		got := ""
		if count := len(game.menuWidgets); count > 0 {
			got = game.menuWidgets[count-1].state
		}
		if got != transition.screen {
			t.Fatalf("%s: got %q, want %q", transition.event, got, transition.screen)
		}
	}
}

func TestDiscordPresenceMenuActivities(t *testing.T) {
	for _, test := range []struct{ state, en, es string }{
		{"menu", "In the menu", "En el menú"},
		{"garage", "Modifying car", "Personalizando el coche"},
		{"store", "In the store", "En la tienda"},
		{"season_pass", "In the season pass", "En el pase de temporada"},
		{"training", "In training", "En entrenamiento"},
		{"loading", "Loading match", "Cargando partida"},
		{"starting", "Starting Sideswipe", "Iniciando Sideswipe"},
	} {
		for _, language := range []launcherLanguage{english, spanish} {
			activity := discordActivityForMatch(sideswipeMatch{state: test.state}, time.Now(), language)
			if activity.Details != language.text(test.en, test.es) || activity.EndTimestamp != 0 {
				t.Errorf("%s in %s: %+v", test.state, language, activity)
			}
		}
	}
}

func TestEnglishPresenceUsesEnglishGameMode(t *testing.T) {
	now := time.Unix(1700000000, 0)
	game := newSideswipeMatchLog(t.TempDir(), english)
	game.observe("LogLoad: LoadMap: 192.0.2.1:9027/Game/RL2D/Maps/Arenas/Stadium?SessionID=test?game=BP_Hoops_C", now)
	if activity := discordActivityForMatch(game.match, now, english); activity.Details != "Loading match" || activity.State != "Hoops" {
		t.Fatalf("unexpected English loading activity: %+v", activity)
	}
	game.observeRuntime("[rlssdesk-clock-v1] Doubles 2:2 [Overtime]", now)
	if activity := discordActivityForMatch(game.match, now, english); activity.Details != "In a match" || activity.State != "Doubles · 2:2 · Overtime" {
		t.Fatalf("unexpected English match activity: %+v", activity)
	}
}
