package main

import (
	"context"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"io"
	"log"
	"net"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"

	"github.com/Microsoft/go-winio"
)

const (
	discordApplicationID = "1584075846807724199"

	discordHandshake = 0
	discordFrame     = 1
	discordClose     = 2
	discordPing      = 3
	discordPong      = 4
)

type discordActivity struct {
	Details, State string
	EndTimestamp   int64
}

func startDiscordPresence(ctx context.Context, matchLog *sideswipeMatchLog, matches chan sideswipeMatch, gameLog, runtime string, gamePID int) <-chan struct{} {
	stopped := make(chan struct{})
	go func() {
		defer close(stopped)
		logger := log.Default()
		path := strings.TrimSuffix(gameLog, filepath.Ext(gameLog)) + ".discord.log"
		if output, err := os.OpenFile(path, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600); err == nil {
			defer output.Close()
			logger = log.New(output, "", log.Ltime)
		}
		ticker := time.NewTicker(time.Second)
		defer ticker.Stop()
		var conn net.Conn
		var sent discordActivity
		var lastSent, retryAfter time.Time
		var nonce uint64
		var menuScans chan<- struct{}
		var menuScreens <-chan string
		var menuStarted bool
		var lastMenuScan time.Time
		menuScreen := "menu"
		defer func() {
			if conn != nil {
				_ = conn.SetDeadline(time.Now().Add(300 * time.Millisecond))
				_ = setDiscordActivity(conn, nonce+1, nil)
				_ = conn.Close()
			}
		}()
		for now := time.Now(); ; now = time.Now() {
			if ctx.Err() != nil {
				return
			}
			matchLog.update(now)
			if matches != nil {
				select {
				case <-matches:
				default:
				}
				matches <- matchLog.match
			}
			match := matchLog.match
			select {
			case screen, ok := <-menuScreens:
				if !ok {
					menuScans, menuScreens = nil, nil
				} else if match.state == "menu" {
					menuScreen = screen
				}
			default:
			}
			if match.state == "menu" && conn != nil {
				if !menuStarted {
					menuScans, menuScreens = startDiscordMenuObserver(ctx, runtime, gamePID, logger)
					menuStarted = true
				}
				if now.Sub(lastMenuScan) >= 2*time.Second {
					select {
					case menuScans <- struct{}{}:
						lastMenuScan = now
					default:
					}
				}
				match.state = menuScreen
			} else {
				menuScreen = "menu"
			}
			activity := discordActivityForMatch(match, now)
			if !now.Before(retryAfter) && (conn == nil || activity != sent || now.Sub(lastSent) >= 15*time.Second) {
				connecting := conn == nil
				var err error
				if connecting {
					conn, err = connectDiscord(discordApplicationID)
				}
				if err == nil {
					nonce++
					_ = conn.SetDeadline(time.Now().Add(time.Second))
					err = setDiscordActivity(conn, nonce, &activity)
				}
				if err != nil {
					logger.Print(err)
					if conn != nil {
						_ = conn.Close()
						conn = nil
					}
					retryAfter = now.Add(15 * time.Second)
				} else {
					if connecting {
						logger.Print("Rich Presence conectado")
					}
					if activity.Details != sent.Details {
						logger.Printf("Actividad: %s", activity.Details)
					}
					sent, lastSent = activity, now
				}
			}
			select {
			case <-ctx.Done():
				return
			case <-ticker.C:
			}
		}
	}()
	return stopped
}

func discordActivityForMatch(match sideswipeMatch, now time.Time) discordActivity {
	activity := discordActivity{Details: "Iniciando Sideswipe"}
	switch match.state {
	case "menu":
		activity.Details = "En el menú"
	case "garage":
		activity.Details = "Modifying car"
	case "store":
		activity.Details = "In the store"
	case "season_pass":
		activity.Details = "In the season pass"
	case "training":
		activity.Details = "En entrenamiento"
	case "loading":
		activity.Details, activity.State = "Cargando partida", match.mode
	case "in_match":
		activity.Details, activity.State = "En partida", match.mode
		if match.score != "" {
			activity.State += " · " + match.score
		}
		if match.overtime {
			activity.State += " · Tiempo adicional"
		}
		if match.ends.After(now) {
			activity.EndTimestamp = match.ends.Unix()
		}
	}
	return activity
}

func connectDiscord(applicationID string) (net.Conn, error) {
	ctx, cancel := context.WithTimeout(context.Background(), 400*time.Millisecond)
	defer cancel()
	for i := 0; i < 10 && ctx.Err() == nil; i++ {
		pipe := fmt.Sprintf(`\\.\pipe\discord-ipc-%d`, i)
		conn, err := winio.DialPipeContext(ctx, pipe)
		if err != nil {
			continue
		}
		_ = conn.SetDeadline(time.Now().Add(time.Second))
		payload, _ := json.Marshal(map[string]any{"v": 1, "client_id": applicationID})
		err = writeDiscordFrame(conn, discordHandshake, payload)
		if err == nil {
			err = readDiscordReply(conn, "")
		}
		if err == nil {
			return conn, nil
		}
		_ = conn.Close()
		return nil, fmt.Errorf("Discord rechazó el inicio de sesión RPC: %w", err)
	}
	return nil, fmt.Errorf("cliente de escritorio de Discord no disponible")
}

func setDiscordActivity(conn net.Conn, nonce uint64, activity *discordActivity) error {
	var value map[string]any
	if activity != nil {
		value = map[string]any{"details": activity.Details}
		if activity.State != "" {
			value["state"] = activity.State
		}
		if activity.EndTimestamp != 0 {
			value["timestamps"] = map[string]int64{"end": activity.EndTimestamp}
		}
	}
	id := strconv.FormatUint(nonce, 10)
	payload, err := json.Marshal(map[string]any{
		"cmd": "SET_ACTIVITY", "nonce": id,
		"args": map[string]any{"pid": os.Getpid(), "activity": value},
	})
	if err != nil {
		return err
	}
	if err := writeDiscordFrame(conn, discordFrame, payload); err != nil {
		return err
	}
	return readDiscordReply(conn, id)
}

func writeDiscordFrame(w io.Writer, opcode uint32, payload []byte) error {
	frame := make([]byte, 8+len(payload))
	binary.LittleEndian.PutUint32(frame, opcode)
	binary.LittleEndian.PutUint32(frame[4:], uint32(len(payload)))
	copy(frame[8:], payload)
	_, err := w.Write(frame)
	return err
}

func readDiscordReply(conn io.ReadWriter, nonce string) error {
	for {
		var header [8]byte
		if _, err := io.ReadFull(conn, header[:]); err != nil {
			return err
		}
		size := binary.LittleEndian.Uint32(header[4:])
		if size > 1024*1024 {
			return fmt.Errorf("respuesta RPC de Discord demasiado grande")
		}
		payload := make([]byte, size)
		if _, err := io.ReadFull(conn, payload); err != nil {
			return err
		}
		switch binary.LittleEndian.Uint32(header[:]) {
		case discordClose:
			return fmt.Errorf("Discord cerró la conexión RPC")
		case discordPing:
			if err := writeDiscordFrame(conn, discordPong, payload); err != nil {
				return err
			}
		case discordFrame:
			var response struct {
				Event string `json:"evt"`
				Nonce string `json:"nonce"`
				Data  struct {
					Message string `json:"message"`
				} `json:"data"`
			}
			if err := json.Unmarshal(payload, &response); err != nil {
				return err
			}
			if response.Event == "ERROR" && response.Nonce == nonce {
				return fmt.Errorf("Discord RPC: %s", response.Data.Message)
			}
			if (nonce == "" && response.Event == "READY") || (nonce != "" && response.Nonce == nonce) {
				return nil
			}
		}
	}
}
