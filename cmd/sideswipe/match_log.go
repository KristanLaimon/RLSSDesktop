package main

import (
	"bufio"
	"io"
	"os"
	"path/filepath"
	"strings"
	"time"
)

const sideswipeSaved = "data/com.Psyonix.RL2D"
const sideswipeUESaved = "UE4Game/RL2D/RL2D/Saved"

type sideswipeMatch struct {
	state, mode string
	ends        time.Time
}

type sideswipeMatchLog struct {
	path          string
	file          os.FileInfo
	offset        int64
	playlistNames map[string]string
	match         sideswipeMatch
}

func newSideswipeMatchLog(data string) *sideswipeMatchLog {
	path := filepath.Join(data, sideswipeSaved, "external/files", sideswipeUESaved, "Logs/RL2D.log")
	log := &sideswipeMatchLog{path: path, playlistNames: make(map[string]string), match: sideswipeMatch{state: "starting"}}
	if file, err := os.Open(path); err == nil {
		if info, err := file.Stat(); err == nil {
			log.file, log.offset = info, info.Size()
		}
		_ = file.Close()
	}
	return log
}

func (log *sideswipeMatchLog) update(now time.Time) {
	file, err := os.Open(log.path)
	if err != nil {
		return
	}
	defer file.Close()
	info, err := file.Stat()
	if err != nil {
		return
	}
	if !os.SameFile(log.file, info) || info.Size() < log.offset {
		log.offset = 0
	}
	log.file = info
	if info.Size() == log.offset {
		return
	}
	if _, err := file.Seek(log.offset, io.SeekStart); err != nil {
		return
	}
	lines := bufio.NewReader(file)
	for {
		line, err := lines.ReadString('\n')
		if err != nil {
			return
		}
		log.offset += int64(len(line))
		log.observe(strings.TrimSpace(line), now)
	}
}

func (log *sideswipeMatchLog) observe(line string, now time.Time) {
	if _, entry, ok := strings.Cut(line, "LogTemp: LogMatchmaking_RL PsyNetHardCodedPlaylistID="); ok {
		id, name, found := strings.Cut(entry, ", PlaylistName=")
		if found {
			name, _, _ = strings.Cut(name, ", RandomMapPool.Num=")
			log.playlistNames[id] = name
		}
		return
	}
	if _, mapURL, ok := strings.Cut(line, "LogLoad: LoadMap: "); ok {
		log.match = sideswipeMatch{state: "menu"}
		if strings.Contains(mapURL, "/Maps/Arenas/") {
			log.match = sideswipeMatch{state: "loading", mode: "Partida local"}
			if !strings.HasPrefix(mapURL, "/") && strings.Contains(mapURL, "?SessionID=") {
				log.match.mode = "Partida en línea"
				if _, game, found := strings.Cut(mapURL, "?game="); found {
					switch {
					case strings.Contains(game, "Heatseeker"):
						log.match.mode = "Heatseeker"
					case strings.Contains(game, "Hoops"):
						log.match.mode = "Aros"
					case strings.Contains(game, "Volleyball"):
						log.match.mode = "Voleibol"
					case strings.Contains(game, "Squash"):
						log.match.mode = "Squash"
					case strings.Contains(game, "Soccar"):
						log.match.mode = "Fútbol en línea"
					}
				}
			}
		}
		return
	}
	if _, id, ok := strings.Cut(line, "LogGameModeBase_RL: Using playlist "); ok && log.match.state == "loading" {
		if id == "9" && log.match.mode == "Partida local" {
			log.match = sideswipeMatch{state: "training"}
		} else if name := log.playlistNames[id]; name != "" {
			log.match.mode = name
		}
		return
	}
	if log.match.state == "loading" && (strings.Contains(line, "LogPlayerController_RL: Warning: Map intro finished") ||
		strings.Contains(line, "LogGameState: Match State Changed from WaitingToStart to InProgress")) {
		log.match.state = "in_match"
		// The game log has no HUD clock. Only standard online Soccar gets an estimate.
		if log.match.mode == "Fútbol en línea" {
			log.match.ends = now.Add(2 * time.Minute)
		}
		return
	}
	if (log.match.state == "loading" || log.match.state == "in_match") &&
		(strings.Contains(line, "LogGameState: Match State Changed from InProgress to ") ||
			strings.Contains(line, "LogNet: World NetDriver shutdown")) {
		log.match = sideswipeMatch{state: "menu"}
	}
}
