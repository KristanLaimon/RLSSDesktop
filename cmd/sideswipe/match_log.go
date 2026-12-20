package main

import (
	"bufio"
	"io"
	"os"
	"path/filepath"
	"regexp"
	"strconv"
	"strings"
	"time"
)

const sideswipeSaved = "data/com.Psyonix.RL2D"
const sideswipeUESaved = "UE4Game/RL2D/RL2D/Saved"

type sideswipeMatch struct {
	state, mode, score string
	overtime           bool
	ends               time.Time
}

// The game's outgoing EOS RichText includes the scoreboard and a localized clock label.
var sideswipeScoreboard = regexp.MustCompile(`^(.+) (-?\d+:-?\d+) \[(.+)\]$`)
var sideswipeClock = regexp.MustCompile(`^(\d{1,2}):([0-5]\d)(?: |$)`)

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
		clear(log.playlistNames)
		log.match = sideswipeMatch{state: "starting"}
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
		log.match = sideswipeMatch{state: "starting"}
		switch {
		case strings.Contains(mapURL, "/Maps/MainMenu/"):
			log.match.state = "menu"
		case strings.Contains(mapURL, "/Maps/Tutorials/"):
			log.match.state = "training"
		case strings.Contains(mapURL, "/Maps/Arenas/"):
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
		return
	}
	if log.match.state == "loading" || log.match.state == "in_match" || log.match.state == "training" {
		if strings.Contains(line, "LogGameState: Match State Changed from InProgress to ") ||
			(strings.Contains(line, "LogNet: World NetDriver shutdown") && strings.Contains(line, "[GameNetDriver]")) {
			log.match = sideswipeMatch{state: "menu"}
			return
		}
	}
	if log.match.state == "loading" || log.match.state == "in_match" {
		const outgoingPresence = "LogOnline: OSS: EOSSDK-LogEOSPresence: Updating Presence to Online. LocalUserId=["
		if _, update, ok := strings.Cut(line, outgoingPresence); ok {
			_, richText, found := strings.Cut(update, "] RichText=[")
			if found && strings.HasSuffix(richText, "]") && len(richText) <= 128 {
				log.observeScoreboard(strings.TrimSuffix(richText, "]"), now)
			}
		}
	}
}

func (log *sideswipeMatchLog) observeScoreboard(richText string, now time.Time) {
	fields := sideswipeScoreboard.FindStringSubmatch(richText)
	if fields == nil || strings.Contains(fields[2], "-") {
		return
	}
	match := sideswipeMatch{state: "in_match", mode: fields[1], score: fields[2]}
	switch fields[3] {
	case "Overtime", "Tiempo adicional":
		match.overtime = true
	default:
		if clock := sideswipeClock.FindStringSubmatch(fields[3]); clock != nil {
			minutes, _ := strconv.Atoi(clock[1])
			seconds, _ := strconv.Atoi(clock[2])
			match.ends = now.Add(time.Duration(60*minutes+seconds) * time.Second)
		}
	}
	log.match = match
}
