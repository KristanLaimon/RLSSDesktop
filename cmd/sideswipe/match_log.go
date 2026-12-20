package main

import (
	"bufio"
	"io"
	"os"
	"path/filepath"
	"regexp"
	"slices"
	"strconv"
	"strings"
	"time"
)

const sideswipeSaved = "data/com.Psyonix.RL2D"
const sideswipeUESaved = "UE4Game/RL2D/RL2D/Saved"

type sideswipeMatch struct {
	state, mode, score string
	online             bool
	overtime           bool
	ends               time.Time
}

// The game's outgoing EOS RichText includes the scoreboard and a localized clock label.
var sideswipeScoreboard = regexp.MustCompile(`^(.+) (-?\d+:-?\d+) \[(.+)\]$`)
var sideswipeClock = regexp.MustCompile(`^(\d{1,2}):([0-5]\d)(?: |$)`)

type sideswipeMatchLog struct {
	game          sideswipeLogTail
	runtime       sideswipeLogTail
	language      launcherLanguage
	playlistNames map[string]string
	match         sideswipeMatch
	menuWidgets   []sideswipeMenuWidget
	nativeClock   bool
}

type sideswipeMenuWidget struct {
	id    uint32
	state string
}

type sideswipeLogTail struct {
	path   string
	file   os.FileInfo
	offset int64
}

func newSideswipeMatchLog(data string, language launcherLanguage) *sideswipeMatchLog {
	path := filepath.Join(data, sideswipeSaved, "external/files", sideswipeUESaved, "Logs/RL2D.log")
	log := &sideswipeMatchLog{
		game: sideswipeLogTail{path: path}, playlistNames: make(map[string]string),
		match: sideswipeMatch{state: "starting"}, language: language,
	}
	if file, err := os.Open(path); err == nil {
		if info, err := file.Stat(); err == nil {
			log.game.file, log.game.offset = info, info.Size()
		}
		_ = file.Close()
	}
	return log
}

func (log *sideswipeMatchLog) update(now time.Time) {
	log.game.read(func() {
		clear(log.playlistNames)
		log.match = sideswipeMatch{state: "starting"}
		log.menuWidgets = nil
	}, func(line string) { log.observe(line, now) })
	if log.runtime.path != "" {
		log.runtime.read(func() {
			log.menuWidgets = nil
			log.nativeClock = false
		}, func(line string) { log.observeRuntime(line, now) })
	}
}

func (tail *sideswipeLogTail) read(reset func(), observe func(string)) {
	file, err := os.Open(tail.path)
	if err != nil {
		return
	}
	defer file.Close()
	info, err := file.Stat()
	if err != nil {
		return
	}
	if !os.SameFile(tail.file, info) || info.Size() < tail.offset {
		tail.offset = 0
		reset()
	}
	tail.file = info
	if info.Size() == tail.offset {
		return
	}
	if _, err := file.Seek(tail.offset, io.SeekStart); err != nil {
		return
	}
	lines := bufio.NewReader(file)
	for {
		line, err := lines.ReadString('\n')
		if err != nil {
			return
		}
		tail.offset += int64(len(line))
		observe(strings.TrimSpace(line))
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
		log.menuWidgets = nil
		switch {
		case strings.Contains(mapURL, "/Maps/MainMenu/"):
			log.match.state = "menu"
		case strings.Contains(mapURL, "/Maps/Tutorials/"):
			log.match.state = "training"
		case strings.Contains(mapURL, "/Maps/Arenas/"):
			log.match = sideswipeMatch{state: "loading", mode: log.language.text("Local match", "Partida local")}
			if !strings.HasPrefix(mapURL, "/") && strings.Contains(mapURL, "?SessionID=") {
				log.match.online = true
				log.match.mode = log.language.text("Online match", "Partida en línea")
				if _, game, found := strings.Cut(mapURL, "?game="); found {
					switch {
					case strings.Contains(game, "Heatseeker"):
						log.match.mode = "Heatseeker"
					case strings.Contains(game, "Hoops"):
						log.match.mode = log.language.text("Hoops", "Aros")
					case strings.Contains(game, "Volleyball"):
						log.match.mode = log.language.text("Volleyball", "Voleibol")
					case strings.Contains(game, "Squash"):
						log.match.mode = "Squash"
					case strings.Contains(game, "Soccar"):
						log.match.mode = log.language.text("Online Soccar", "Fútbol en línea")
					}
				}
			}
		}
		return
	}
	if _, id, ok := strings.Cut(line, "LogGameModeBase_RL: Using playlist "); ok && log.match.state == "loading" {
		if id == "9" && !log.match.online {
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
	if !log.nativeClock && log.canUpdateScoreboard() {
		const outgoingPresence = "LogOnline: OSS: EOSSDK-LogEOSPresence: Updating Presence to Online. LocalUserId=["
		if _, update, ok := strings.Cut(line, outgoingPresence); ok {
			_, richText, found := strings.Cut(update, "] RichText=[")
			if found && strings.HasSuffix(richText, "]") && len(richText) <= 128 {
				log.observeScoreboard(strings.TrimSuffix(richText, "]"), now)
			}
		}
	}
}

func (log *sideswipeMatchLog) observeRuntime(line string, now time.Time) {
	if scoreboard, ok := strings.CutPrefix(line, "[rlssdesk-clock-v1] "); ok {
		if scoreboard == "ready" {
			log.nativeClock = true
		} else if log.canUpdateScoreboard() {
			log.observeScoreboard(scoreboard, now)
		}
		return
	}
	if widget, ok := strings.CutPrefix(line, "[rlssdesk-ui-v1] "); ok {
		log.observeWidget(strings.Fields(widget))
	}
}

func (log *sideswipeMatchLog) observeWidget(widget []string) {
	if len(widget) != 3 || (widget[0] != "+" && widget[0] != "-") {
		return
	}
	screen := widget[2]
	switch screen {
	case "garage", "store", "season_pass":
	default:
		return
	}
	parsedID, err := strconv.ParseUint(widget[1], 10, 32)
	if err != nil {
		return
	}
	id := uint32(parsedID)
	log.menuWidgets = slices.DeleteFunc(log.menuWidgets, func(active sideswipeMenuWidget) bool { return active.id == id })
	if widget[0] == "+" {
		log.menuWidgets = append(log.menuWidgets, sideswipeMenuWidget{id: id, state: screen})
	}
}

func (log *sideswipeMatchLog) canUpdateScoreboard() bool {
	return log.match.state == "loading" || log.match.state == "in_match"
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
