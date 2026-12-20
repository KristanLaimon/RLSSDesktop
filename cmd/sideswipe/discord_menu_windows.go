package main

import (
	"bufio"
	"context"
	"io"
	"log"
	"os/exec"
	"path/filepath"
	"strconv"
	"syscall"

	"golang.org/x/sys/windows"
)

func startDiscordMenuObserver(ctx context.Context, runtime string, gamePID int, logger *log.Logger) (chan<- struct{}, <-chan string) {
	scans := make(chan struct{})
	screens := make(chan string, 1)
	go func() {
		defer close(screens)
		cmd := exec.CommandContext(ctx, filepath.Join(runtime, "lunaria-rlssdesk-menu.exe"), strconv.Itoa(gamePID))
		cmd.SysProcAttr = &syscall.SysProcAttr{CreationFlags: windows.CREATE_NO_WINDOW}
		cmd.Stderr = logger.Writer()
		requests, err := cmd.StdinPipe()
		if err != nil {
			logger.Printf("No se pudo preparar el lector de pantallas: %v", err)
			return
		}
		defer requests.Close()
		responses, err := cmd.StdoutPipe()
		if err != nil {
			logger.Printf("No se pudo preparar el lector de pantallas: %v", err)
			return
		}
		defer responses.Close()
		if err := cmd.Start(); err != nil {
			logger.Printf("No se pudo iniciar el lector de pantallas: %v", err)
			return
		}
		defer func() {
			_ = requests.Close()
			if err := cmd.Wait(); err != nil && ctx.Err() == nil {
				logger.Printf("El lector de pantallas terminó con un error: %v", err)
			}
		}()
		reader := bufio.NewScanner(responses)
		for {
			select {
			case <-ctx.Done():
				return
			case <-scans:
			}
			if _, err := io.WriteString(requests, "scan\n"); err != nil || !reader.Scan() {
				return
			}
			select {
			case <-screens:
			default:
			}
			screens <- reader.Text()
		}
	}()
	return scans, screens
}
