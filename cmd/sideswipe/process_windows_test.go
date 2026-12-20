package main

import (
	"bufio"
	"fmt"
	"os"
	"os/exec"
	"testing"
	"time"

	"github.com/aperturerobotics/go-winjob"
)

func TestClosingJobStopsGame(t *testing.T) {
	if os.Getenv("RLSSDESK_PROCESS_FIXTURE") == "1" {
		fmt.Println("ready")
		time.Sleep(time.Minute)
		return
	}
	cmd := exec.Command(os.Args[0], "-test.run=^TestClosingJobStopsGame$")
	cmd.Env = append(os.Environ(), "RLSSDESK_PROCESS_FIXTURE=1")
	output, err := cmd.StdoutPipe()
	if err != nil {
		t.Fatal(err)
	}
	job, err := winjob.Start(cmd, winjob.WithKillOnJobClose())
	if err != nil {
		t.Fatal(err)
	}
	line := make(chan string, 1)
	go func() {
		text, _ := bufio.NewReader(output).ReadString('\n')
		line <- text
	}()
	select {
	case ready := <-line:
		if ready != "ready\n" {
			t.Error("child did not start")
		}
	case <-time.After(5 * time.Second):
		t.Error("child did not become ready")
	}
	if err := job.Close(); err != nil {
		_ = cmd.Process.Kill()
		t.Fatal(err)
	}
	stopped := make(chan error, 1)
	go func() { stopped <- cmd.Wait() }()
	select {
	case err := <-stopped:
		if err == nil {
			t.Fatal("child returned without being terminated")
		}
	case <-time.After(5 * time.Second):
		_ = cmd.Process.Kill()
		t.Fatal("child survived closure of the job")
	}
}
