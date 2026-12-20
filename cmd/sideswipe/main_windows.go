package main

import (
	"context"
	_ "embed"
	"errors"
	"fmt"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"syscall"
	"time"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/app"
	"fyne.io/fyne/v2/canvas"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/storage"
	"fyne.io/fyne/v2/widget"
	"github.com/aperturerobotics/go-winjob"
	"golang.org/x/sys/windows"
)

//go:embed assets/credits-fox.png
var creditsFoxPNG []byte

type resolution struct {
	label         string
	width, height int
}

var renderSizes = []resolution{
	{"Predeterminada", 0, 0},
	{"640 × 360", 640, 360},
	{"854 × 480", 854, 480},
	{"1280 × 720 · HD", 1280, 720},
	{"1920 × 1080 · Full HD", 1920, 1080},
}

type launcher struct {
	runtime, data string
}

func (l launcher) command(ctx context.Context, args ...string) *exec.Cmd {
	cmd := exec.CommandContext(ctx, filepath.Join(l.runtime, "lunaria-sideswipe.exe"), args...)
	cmd.Dir = l.runtime
	cmd.SysProcAttr = &syscall.SysProcAttr{CreationFlags: windows.CREATE_NO_WINDOW}
	cmd.Env = append(cmd.Environ(),
		"SSL_CERT_FILE="+filepath.Join(l.runtime, "cert.pem"),
		"LUNARIA_DATA_ROOT="+l.data,
		"LUNARIA_CACHE_DIR="+filepath.Join(l.data, "cache", "packages"),
		"LUNARIA_CONF="+filepath.Join(l.data, "lunaria.conf"),
		"LUNARIA_GUEST_LIBC=0", "LUNARIA_A64_FASTMEM=1", "LUNARIA_SIDESWIPE_ASTC=1",
		"LUNARIA_COMPOSITOR=0", "LUNARIA_LOCALE=es-MX", "LUNARIA_TIMER_1MS=1",
		"LUNARIA_EPIC_BROWSER=1", "LUNARIA_EPIC_RETURN=1", "LUNARIA_RESIZE_MODE=fit",
		"LUNARIA_PROFILE_PROMPT=0")
	return cmd
}

func (l launcher) gamepads() ([]string, map[string]string, error) {
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	output, err := l.command(ctx, "--list-gamepads").Output()
	if err != nil {
		return nil, nil, err
	}
	labels := []string{"Automático"}
	slots := map[string]string{"Automático": ""}
	for _, line := range strings.Split(strings.TrimSpace(string(output)), "\n") {
		fields := strings.SplitN(strings.TrimSuffix(line, "\r"), "\t", 3)
		if len(fields) == 3 && fields[1] == "1" {
			label := fields[0] + " · " + fields[2]
			labels = append(labels, label)
			slots[label] = fields[0]
		}
	}
	return labels, slots, nil
}

func main() {
	application := app.NewWithID("")
	window := application.NewWindow("RLSSDesk")
	window.Resize(fyne.NewSize(890, 725))
	window.SetContent(widget.NewLabel("Preparando Lunaria…"))
	go func() {
		executable, err := os.Executable()
		base := filepath.Join(filepath.Dir(executable), "RLSSDesk-data")
		preferencesPath := filepath.Join(base, "preferences.json")
		var preferences launcherPreferences
		l := launcher{data: filepath.Join(base, "game")}
		if err == nil {
			preferences, err = loadLauncherPreferences(preferencesPath)
		}
		if err == nil {
			l.runtime, err = prepareRuntime(filepath.Join(base, "runtime"))
		}
		fyne.Do(func() {
			if err != nil {
				window.SetContent(widget.NewLabel("No se pudo preparar Lunaria."))
				dialog.ShowError(err, window)
				return
			}
			showSettings(window, preferencesPath, preferences, l)
		})
	}()
	window.ShowAndRun()
}

func showSettings(window fyne.Window, preferencesPath string, prefs launcherPreferences, l launcher) {
	executableDir := filepath.Dir(filepath.Dir(preferencesPath))
	apk := prefs.APK
	if apk != "" && filepath.IsLocal(apk) {
		apk = filepath.Join(executableDir, apk)
	}
	apkLabel := widget.NewLabel("")
	apkLabel.Truncation = fyne.TextTruncateEllipsis
	var play *widget.Button
	updateAPK := func() {
		if apk == "" {
			apkLabel.SetText("Selecciona el APK de Sideswipe")
			play.Disable()
		} else {
			apkLabel.SetText(filepath.Base(apk))
			play.Enable()
		}
	}
	browse := widget.NewButton("Elegir APK…", func() {
		picker := dialog.NewFileOpen(func(file fyne.URIReadCloser, err error) {
			if err != nil {
				dialog.ShowError(err, window)
			} else if file != nil {
				apk = file.URI().Path()
				_ = file.Close()
				updateAPK()
			}
		}, window)
		picker.SetFilter(storage.NewExtensionFileFilter([]string{".apk", ".APK"}))
		picker.Show()
	})
	fps := widget.NewEntry()
	fps.SetText(strconv.Itoa(prefs.FPS))
	fps.Validator = func(value string) error {
		n, err := strconv.Atoi(value)
		if err != nil || n < 30 || n > 180 {
			return fmt.Errorf("Introduce un valor entre 30 y 180 FPS")
		}
		return nil
	}
	labels := make([]string, len(renderSizes))
	for i, size := range renderSizes {
		labels[i] = size.label
	}
	quality := widget.NewSelect(labels, nil)
	quality.SetSelectedIndex(0)
	quality.SetSelected(prefs.Quality)
	performance := widget.NewSelect([]string{"Equilibrado", "Paralelo"}, nil)
	performance.SetSelectedIndex(0)
	performance.SetSelected(prefs.Performance)
	overlay := widget.NewCheck("Mostrar contador de FPS", nil)
	overlay.SetChecked(prefs.ShowFPS)

	pads := widget.NewSelect([]string{"Automático"}, nil)
	pads.SetSelectedIndex(0)
	slots := map[string]string{"Automático": ""}
	closing := false
	padStatus := widget.NewLabel("")
	status := widget.NewLabel("")
	status.Wrapping = fyne.TextWrapWord
	scan := widget.NewButton("Detectar mandos", nil)
	configurePad := widget.NewButton("Configurar botones…", func() {
		showGamepadMapping(window, prefs.GamepadMapping, pads.Selected, func(mapping string) error {
			updated := prefs
			updated.GamepadMapping = mapping
			if err := updated.save(preferencesPath); err != nil {
				return err
			}
			prefs = updated
			return nil
		})
	})
	scan.OnTapped = func() {
		scan.Disable()
		padStatus.SetText("Buscando mandos…")
		selected := pads.Selected
		go func() {
			labels, detected, err := l.gamepads()
			fyne.Do(func() {
				if closing {
					return
				}
				scan.Enable()
				if err != nil {
					padStatus.SetText("No se pudieron consultar los mandos")
					return
				}
				slots = detected
				pads.SetOptions(labels)
				pads.SetSelectedIndex(0)
				pads.SetSelected(selected)
				if len(labels) == 1 {
					padStatus.SetText("No hay mandos compatibles conectados")
				} else {
					padStatus.SetText("")
				}
			})
		}()
	}

	var job *winjob.JobObject
	var stopDiscord func()
	window.SetCloseIntercept(func() {
		closing = true
		if job != nil {
			_ = job.Close()
			job = nil
		}
		if stopDiscord != nil {
			stopDiscord()
		}
		window.SetCloseIntercept(nil)
		window.Close()
	})
	play = widget.NewButton("Jugar", func() {
		if err := fps.Validate(); err != nil {
			dialog.ShowError(err, window)
			return
		}
		if !strings.EqualFold(filepath.Ext(apk), ".apk") || !filepath.IsAbs(apk) {
			dialog.ShowError(fmt.Errorf("Selecciona un archivo APK de Sideswipe"), window)
			return
		}
		play.Disable()
		browse.Disable()
		status.SetText("Comprobando APK…")
		appliedPath, appliedFPS, appliedOverlay := apk, fps.Text, overlay.Checked
		appliedQuality, appliedPerformance := quality.Selected, performance.Selected
		size := renderSizes[quality.SelectedIndex()]
		slot := slots[pads.Selected]
		mapping := prefs.GamepadMapping
		go func() {
			ctx, cancel := context.WithTimeout(context.Background(), 15*time.Second)
			check := l.command(ctx, "--check-apk", appliedPath)
			output, checkErr := check.CombinedOutput()
			cancel()
			var mods []string
			var modsErr error
			var session *modSession
			var gameLog *os.File
			var gameLogErr error
			var matchLog *sideswipeMatchLog
			var frameLimitErr error
			requestedFPS, _ := strconv.Atoi(appliedFPS)
			if checkErr == nil {
				mods, modsErr = listLuaMods(filepath.Join(executableDir, "mods"))
				gameLog, gameLogErr = os.CreateTemp(filepath.Dir(l.data), "lunaria-*.log")
				matchLog = newSideswipeMatchLog(l.data)
				if len(mods) != 0 && gameLogErr == nil {
					session, modsErr = prepareLuaMods(mods, gameLog.Name(), requestedFPS)
				}
				if err := applySideswipeFrameLimit(l.data, requestedFPS); err != nil {
					frameLimitErr = fmt.Errorf("No se pudo aplicar el objetivo de %d FPS: %w", requestedFPS, err)
				} else if session != nil {
					session.logger.Printf("[FPS] Objetivo de %d FPS aplicado al perfil de Sideswipe", requestedFPS)
				}
			}
			fyne.Do(func() {
				if closing {
					if gameLog != nil {
						_ = gameLog.Close()
					}
					if session != nil {
						session.close()
					}
					return
				}
				if checkErr != nil {
					status.SetText("")
					browse.Enable()
					updateAPK()
					dialog.ShowError(fmt.Errorf("No se pudo abrir el APK de Sideswipe.\n%s", strings.TrimSpace(string(output))), window)
					return
				}
				cmd := l.command(context.Background(), "--profile", "default", appliedPath)
				engines := "2"
				if appliedPerformance == "Paralelo" {
					engines = "3"
				}
				showFPS := "0"
				if appliedOverlay {
					showFPS = "1"
				}
				cmd.Env = append(cmd.Env, "LUNARIA_GAMEPAD_SLOT="+slot, "LUNARIA_REFRESH_HZ="+strconv.Itoa(requestedFPS),
					"LUNARIA_GAMEPAD_MAPPING="+mapping,
					"LUNARIA_A64_ENGINES="+engines, "LUNARIA_SHOW_FPS="+showFPS, "LUNARIA_RLSSDESK_PRESENCE=1")
				if requestedFPS > 60 && os.Getenv("LUNARIA_A64_SLICE_MS") == "" {
					// At high refresh a 10 ms guest time slice can outlast an entire frame.
					cmd.Env = append(cmd.Env, "LUNARIA_A64_SLICE_MS=4")
				}
				if size.width != 0 {
					cmd.Env = append(cmd.Env, fmt.Sprintf("LUNARIA_WIDTH=%d", size.width), fmt.Sprintf("LUNARIA_HEIGHT=%d", size.height))
				}
				if session != nil {
					cmd.Env = append(cmd.Env, "LUNARIA_RLSSDESK_RENDER_STATS=1")
				}
				err := errors.Join(gameLogErr, frameLimitErr)
				if err == nil {
					cmd.Stdout, cmd.Stderr = gameLog, gameLog
					job, err = winjob.Start(cmd, winjob.WithKillOnJobClose())
				}
				if gameLog != nil {
					_ = gameLog.Close()
				}
				if err != nil {
					if session != nil {
						session.close()
					}
					status.SetText("")
					browse.Enable()
					updateAPK()
					dialog.ShowError(fmt.Errorf("No se pudo iniciar Lunaria: %w", err), window)
					return
				}
				status.SetText("Sideswipe en ejecución")
				activityContext, cancelActivity := context.WithCancel(context.Background())
				var matches chan sideswipeMatch
				if session != nil {
					matches = make(chan sideswipeMatch, 1)
					go session.run(gameLog.Name(), matches, activityContext.Done())
				}
				discordStopped := startDiscordPresence(activityContext, matchLog, matches, gameLog.Name())
				finishPresence := func() {
					cancelActivity()
					<-discordStopped
				}
				stopDiscord = finishPresence
				if modsErr != nil {
					dialog.ShowError(modsErr, window)
				}
				prefs.APK = appliedPath
				if relative, err := filepath.Rel(executableDir, appliedPath); err == nil && filepath.IsLocal(relative) {
					prefs.APK = relative
				}
				prefs.Quality = appliedQuality
				prefs.Performance = appliedPerformance
				prefs.ShowFPS = appliedOverlay
				prefs.FPS = requestedFPS
				if err := prefs.save(preferencesPath); err != nil {
					dialog.ShowError(err, window)
				}
				go func() {
					err := cmd.Wait()
					finishPresence()
					fyne.Do(func() {
						if job == nil {
							return
						}
						_ = job.Close()
						job = nil
						stopDiscord = nil
						browse.Enable()
						updateAPK()
						if err == nil {
							status.SetText("")
						} else {
							status.SetText("Lunaria terminó con un error. Registro: " + gameLog.Name())
						}
					})
				}()
			})
		}()
	})
	play.Importance = widget.HighImportance
	updateAPK()

	form := widget.NewForm(
		widget.NewFormItem("APK", container.NewBorder(nil, nil, nil, browse, apkLabel)),
		widget.NewFormItem("Objetivo de FPS", fps),
		widget.NewFormItem("Resolución de renderizado", quality),
		widget.NewFormItem("Motores de traducción", performance),
		widget.NewFormItem("Mando", container.NewVBox(
			container.NewBorder(nil, nil, nil, scan, pads), padStatus, configurePad)),
		widget.NewFormItem("", overlay),
	)
	author := widget.NewHyperlink("Ported by @KristanLaimon", &url.URL{
		Scheme: "https", Host: "github.com", Path: "/KristanLaimon",
	})
	clan := widget.NewHyperlink("Join us in KL! (Kings of Logic, RLSS Clan) (Spanish/English Clan)", &url.URL{
		Scheme: "https", Host: "www.kingsoflogic.site", Path: "/es",
	})
	clan.Alignment = fyne.TextAlignCenter
	fox := canvas.NewImageFromResource(fyne.NewStaticResource("credits-fox.png", creditsFoxPNG))
	fox.FillMode = canvas.ImageFillContain
	fox.SetMinSize(fyne.NewSize(64, 64))
	authorCredit := container.NewCenter(container.NewHBox(fox, container.NewCenter(author)))
	footer := container.NewVBox(status, authorCredit, clan, play)
	window.SetContent(container.NewPadded(container.NewBorder(nil, footer, nil, nil, container.NewVScroll(form))))
	scan.OnTapped()
}
