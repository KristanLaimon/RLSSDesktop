package main

import (
	"context"
	"crypto/rand"
	_ "embed"
	"encoding/hex"
	"encoding/json"
	"flag"
	"fmt"
	"html/template"
	"log"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"strings"
	"sync"
	"time"
)

//go:embed launcher.html
var page string

//go:embed control-xbox-white.jpg
var controllerImage []byte

type settings struct {
	FPS                  int
	Quality, Performance string
	ShowFPS              bool
}

type gamepad struct {
	Slot, Name string
	Mapped     bool
}

type launcher struct {
	root, dir, executable, route string
	mu                           sync.Mutex
	current                      settings
	running                      bool
}

func newLauncher(root, override string) *launcher {
	route := make([]byte, 24)
	if _, err := rand.Read(route); err != nil {
		panic(err)
	}
	executable := override
	if executable == "" {
		if runtime.GOOS == "windows" {
			executable = filepath.Join(root, "lunaria", "lunaria-2026-12-12-windows-x86_64", "lunaria-sideswipe.exe")
		} else {
			executable = filepath.Join(root, "lunaria", "linux-x86_64", "lunaria")
		}
	}
	return &launcher{root: root, dir: filepath.Dir(executable), executable: executable,
		route: "/" + hex.EncodeToString(route) + "/", current: settings{60, "default", "balanced", true}}
}

func (l *launcher) command(ctx context.Context, args ...string) *exec.Cmd {
	cmd := exec.CommandContext(ctx, l.executable, args...)
	cmd.Dir = l.dir
	cmd.Env = append(os.Environ(), "LUNARIA_GUEST_LIBC=0", "LUNARIA_A64_FASTMEM=1",
		"LUNARIA_SIDESWIPE_ASTC=1", "LUNARIA_COMPOSITOR=0", "LUNARIA_LOCALE=es-MX",
		"LUNARIA_EPIC_BROWSER=1", "LUNARIA_TIMER_1MS=1")
	if runtime.GOOS == "windows" {
		toolchain := filepath.Join(l.root, "msys64", "ucrt64")
		cmd.Env = append(cmd.Env, "PATH="+filepath.Join(toolchain, "bin")+string(os.PathListSeparator)+os.Getenv("PATH"),
			"SSL_CERT_FILE="+filepath.Join(toolchain, "etc", "ssl", "cert.pem"), "LUNARIA_EPIC_RETURN=1",
			"LUNARIA_RESIZE_MODE=fit")
	}
	return cmd
}

func (l *launcher) pads() ([]gamepad, error) {
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	output, err := l.command(ctx, "--list-gamepads").Output()
	if err != nil {
		return nil, err
	}
	var devices []gamepad
	for _, line := range strings.Split(strings.TrimSpace(string(output)), "\n") {
		items := strings.SplitN(strings.TrimSuffix(line, "\r"), "\t", 3)
		if len(items) == 3 {
			devices = append(devices, gamepad{items[0], items[2], items[1] == "1"})
		}
	}
	return devices, nil
}

func (l *launcher) launch(s settings, slot string) error {
	l.mu.Lock()
	defer l.mu.Unlock()
	if l.running {
		return fmt.Errorf("el juego ya se está ejecutando")
	}
	apk := filepath.Join(l.root, "RL_Sideswipe.apk")
	if _, err := os.Stat(apk); err != nil {
		return fmt.Errorf("no se encontró RL_Sideswipe.apk en %s", l.root)
	}
	if _, err := os.Stat(l.executable); err != nil {
		return fmt.Errorf("no se encontró Lunaria en %s", l.executable)
	}
	cmd := l.command(context.Background(), apk)
	cmd.Env = append(cmd.Env, "LUNARIA_GAMEPAD_SLOT="+slot, "LUNARIA_A64_ENGINES=2", "LUNARIA_SHOW_FPS=0")
	cmd.Env = append(cmd.Env, "LUNARIA_REFRESH_HZ="+strconv.Itoa(s.FPS))
	if s.ShowFPS {
		cmd.Env = append(cmd.Env, "LUNARIA_SHOW_FPS=1")
	}
	if s.Performance == "parallel" {
		cmd.Env = append(cmd.Env, "LUNARIA_A64_ENGINES=3")
	}
	if s.Quality == "low" {
		cmd.Env = append(cmd.Env, "LUNARIA_WIDTH=854", "LUNARIA_HEIGHT=480")
	}
	if err := cmd.Start(); err != nil {
		return err
	}
	l.running = true
	l.current = s
	go func() {
		_ = cmd.Wait()
		l.mu.Lock()
		l.running = false
		l.mu.Unlock()
	}()
	return nil
}

func (l *launcher) serve(listener net.Listener) error {
	tmpl := template.Must(template.New("launcher").Parse(page))
	router := http.NewServeMux()
	router.HandleFunc("GET "+l.route+"controller.jpg", func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "image/jpeg")
		_, _ = w.Write(controllerImage)
	})
	router.HandleFunc("GET "+l.route+"devices", func(w http.ResponseWriter, r *http.Request) {
		devices, err := l.pads()
		if err != nil {
			http.Error(w, "No se pudo consultar Lunaria.", http.StatusServiceUnavailable)
			return
		}
		w.Header().Set("Content-Type", "application/json")
		_ = json.NewEncoder(w).Encode(devices)
	})
	router.HandleFunc("GET "+l.route+"{$}", func(w http.ResponseWriter, r *http.Request) {
		l.mu.Lock()
		defer l.mu.Unlock()
		_ = tmpl.Execute(w, l.current)
	})
	router.HandleFunc("POST "+l.route+"launch", func(w http.ResponseWriter, r *http.Request) {
		r.Body = http.MaxBytesReader(w, r.Body, 4096)
		if err := r.ParseForm(); err != nil {
			http.Error(w, "Ajustes inválidos.", 400)
			return
		}
		fps, err := strconv.Atoi(r.PostForm.Get("fps"))
		slot := r.PostForm.Get("slot")
		quality, performance := r.PostForm.Get("quality"), r.PostForm.Get("performance")
		if err != nil || fps < 30 || fps > 180 || (quality != "default" && quality != "low") || (performance != "balanced" && performance != "parallel") {
			http.Error(w, "Ajustes inválidos.", 400)
			return
		}
		if slot != "" {
			id, err := strconv.Atoi(slot)
			if err != nil || id < 0 || id > 15 {
				http.Error(w, "Mando inválido.", 400)
				return
			}
		}
		err = l.launch(settings{fps, quality, performance, r.PostForm.Get("show") == "on"}, slot)
		if err != nil {
			http.Error(w, err.Error(), 409)
			return
		}
		_, _ = w.Write([]byte("Sideswipe se está iniciando."))
	})
	server := &http.Server{Handler: router, ReadHeaderTimeout: 3 * time.Second, ReadTimeout: 8 * time.Second, WriteTimeout: 10 * time.Second}
	return server.Serve(listener)
}

func main() {
	self, err := os.Executable()
	if err != nil {
		log.Fatal(err)
	}
	root := flag.String("root", filepath.Dir(self), "ruta del APK y del runtime")
	binary := flag.String("lunaria", "", "ruta de un ejecutable de Lunaria")
	open := flag.Bool("open", true, "abrir la interfaz en el navegador")
	flag.Parse()
	project, err := filepath.Abs(*root)
	if err != nil {
		log.Fatal(err)
	}
	if *binary != "" {
		*binary, err = filepath.Abs(*binary)
		if err != nil {
			log.Fatal(err)
		}
	}
	l := newLauncher(project, *binary)
	listener, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		log.Fatal(err)
	}
	address := "http://" + listener.Addr().String() + l.route
	fmt.Println(address)
	if *open {
		program, args := "xdg-open", []string{address}
		if runtime.GOOS == "windows" {
			program, args = "rundll32.exe", []string{"url.dll,FileProtocolHandler", address}
		}
		if err := exec.Command(program, args...).Start(); err != nil {
			log.Print(err)
		}
	}
	log.Fatal(l.serve(listener))
}
