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
	"strconv"
	"time"

	"github.com/Microsoft/go-winio"
)

const (
	discordHandshake = 0
	discordFrame     = 1
	discordClose     = 2
	discordPing      = 3
	discordPong      = 4
)

func startDiscordPresence(done <-chan struct{}, logger *log.Logger) func(discordActivity) {
	updates := make(chan discordActivity, 1)
	go func() {
		var conn net.Conn
		var sent discordActivity
		var lastSent, retryAfter time.Time
		var nonce uint64
		defer func() {
			if conn != nil {
				_ = conn.SetDeadline(time.Now().Add(300 * time.Millisecond))
				_ = setDiscordActivity(conn, nonce+1, nil)
				_ = conn.Close()
			}
		}()
		for {
			select {
			case <-done:
				return
			case activity := <-updates:
				now := time.Now()
				if now.Before(retryAfter) || (activity == sent && now.Sub(lastSent) < 15*time.Second) {
					continue
				}
				if conn != nil && activity.applicationID != sent.applicationID {
					_ = conn.Close()
					conn = nil
				}
				var err error
				if conn == nil {
					conn, err = connectDiscord(activity.applicationID)
				}
				if err == nil {
					nonce++
					_ = conn.SetDeadline(time.Now().Add(time.Second))
					err = setDiscordActivity(conn, nonce, &activity)
				}
				if err != nil {
					logger.Printf("[Discord] %v", err)
					if conn != nil {
						_ = conn.Close()
						conn = nil
					}
					retryAfter = now.Add(15 * time.Second)
					continue
				}
				if sent.applicationID != activity.applicationID {
					logger.Print("[Discord] Rich Presence conectado")
				}
				sent, lastSent = activity, now
			}
		}
	}()
	return func(activity discordActivity) {
		select {
		case <-updates:
		default:
		}
		updates <- activity
	}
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
		if activity.Timestamps.End != 0 {
			value["timestamps"] = map[string]int64{"end": activity.Timestamps.End}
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
