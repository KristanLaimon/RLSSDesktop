package main

import (
	"encoding/binary"
	"encoding/json"
	"io"
	"net"
	"testing"
	"time"
)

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
	activity := discordActivity{Details: "En partida", State: "Tiempo estimado"}
	activity.Timestamps.End = 1700000120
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
	if !ok || stamp["end"] != float64(activity.Timestamps.End) || first["details"] != activity.Details || last != nil {
		t.Fatalf("unexpected set/clear payloads: %v / %v", first, last)
	}
}
