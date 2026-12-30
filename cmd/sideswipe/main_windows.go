package main

import (
	"context"
	"errors"
	"fmt"
	"maps"
	"os"
	"os/exec"
	"path/filepath"
	"slices"
	"strconv"
	"strings"
	"syscall"
	"time"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/app"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/storage"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
	"github.com/aperturerobotics/go-winjob"
	"golang.org/x/sys/windows"
)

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

var windowAspectRatios = []string{"", "5:4", "4:3", "3:2", "16:10", "16:9", "21:9"}

func windowSizeEnvironment(size resolution) []string {
	if size.width == 0 {
		return nil
	}
	return []string{
		"LUNARIA_RESIZE_MODE=fixed",
		"LUNARIA_WINDOW_WIDTH=" + strconv.Itoa(size.width),
		"LUNARIA_WINDOW_HEIGHT=" + strconv.Itoa(size.height),
	}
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
		"LUNARIA_COMPOSITOR=0", "LUNARIA_TIMER_1MS=1",
		"LUNARIA_EPIC_BROWSER=1", "LUNARIA_EPIC_RETURN=1", "LUNARIA_RESIZE_MODE=fit",
		"LUNARIA_PROFILE_PROMPT=0")
	if os.Getenv("LUNARIA_GL_BATCH") == "" {
		cmd.Env = append(cmd.Env, "LUNARIA_GL_BATCH=1")
	}
	return cmd
}

type gamepadSelection struct {
	slot, guid, name string
}

func (l launcher) gamepads() ([]string, map[string]gamepadSelection, string, error) {
	ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
	defer cancel()
	output, err := l.command(ctx, "--list-gamepads").Output()
	if err != nil {
		return nil, nil, "", err
	}
	var labels []string
	var firstConnectedName string
	selections := make(map[string]gamepadSelection)
	for _, line := range strings.Split(strings.TrimSpace(string(output)), "\n") {
		fields := strings.SplitN(strings.TrimSuffix(line, "\r"), "\t", 4)
		if len(fields) < 3 {
			continue
		}
		if firstConnectedName == "" {
			firstConnectedName = fields[2]
		}
		if fields[1] == "1" {
			label := fields[0] + " · " + fields[2]
			labels = append(labels, label)
			selection := gamepadSelection{slot: fields[0], name: fields[2]}
			if len(fields) == 4 {
				selection.guid = fields[3]
			}
			selections[label] = selection
		}
	}
	return labels, selections, firstConnectedName, nil
}

func refreshGamepadOptions(pads *widget.Select, automatic string, labels []string, selections map[string]gamepadSelection, selectConnected bool) {
	selected := pads.Selected
	pads.SetOptions(append([]string{automatic}, labels...))
	pads.SetSelectedIndex(0)
	if _, found := selections[selected]; found {
		pads.SetSelected(selected)
	} else if selectConnected && len(labels) > 0 {
		pads.SetSelected(labels[0])
	}
}

func main() {
	application := app.NewWithID("")
	application.Settings().SetTheme(launcherTheme{theme.DarkTheme()})
	window := application.NewWindow("RLSSDesk")
	window.SetPadded(false)
	window.SetIcon(launcherAsset("app-icon.png"))
	loading, animation := loadingScreen()
	window.SetContent(loading)
	window.Resize(fyne.NewSize(970, 605))
	animation.Start()
	window.SetOnClosed(animation.Stop)
	go func() {
		executable, err := os.Executable()
		base := filepath.Join(filepath.Dir(executable), "RLSSDesk-data")
		preferencesPath := filepath.Join(base, "preferences.json")
		var preferences launcherPreferences
		var adapters []graphicsAdapter
		l := launcher{data: filepath.Join(base, "game")}
		if err == nil {
			preferences, err = loadLauncherPreferences(preferencesPath)
		}
		if err == nil {
			l.runtime, err = prepareRuntime(filepath.Join(base, "runtime"))
		}
		if err == nil {
			ctx, cancel := context.WithTimeout(context.Background(), 4*time.Second)
			adapters = l.graphicsAdapters(ctx)
			cancel()
		}
		fyne.Do(func() {
			animation.Stop()
			if err != nil {
				window.SetContent(widget.NewLabel(preferences.Language.text("Could not prepare Lunaria.", "No se pudo preparar Lunaria.")))
				message := dialog.NewError(err, window)
				message.SetDismissText(preferences.Language.text("Close", "Cerrar"))
				message.Show()
				return
			}
			showSettings(window, preferencesPath, preferences, l, adapters)
		})
	}()
	window.ShowAndRun()
}

func showSettings(window fyne.Window, preferencesPath string, prefs launcherPreferences, l launcher, adapters []graphicsAdapter) {
	text := func(en, es string) string { return prefs.Language.text(en, es) }
	showError := func(err error) {
		message := dialog.NewError(err, window)
		message.SetDismissText(text("Close", "Cerrar"))
		message.Show()
	}
	executableDir := filepath.Dir(filepath.Dir(preferencesPath))
	apk := prefs.APK
	if apk != "" && filepath.IsLocal(apk) {
		apk = filepath.Join(executableDir, apk)
	}
	apkLabel := widget.NewLabel("")
	apkLabel.Truncation = fyne.TextTruncateEllipsis
	var play, update, versions *widget.Button
	var updateBusy bool
	setUpdateButtonsEnabled := func(enabled bool) {
		if enabled {
			update.Enable()
			versions.Enable()
		} else {
			update.Disable()
			versions.Disable()
		}
	}
	apkMissing := launcherImage("apk-missing.png")
	apkReady := launcherImage("apk-ready.png")
	updateAPK := func() {
		if apk == "" {
			apkLabel.SetText(text("Bring your own Sideswipe APK", "Selecciona tu APK de Sideswipe"))
			apkReady.Hide()
			apkMissing.Show()
			play.Disable()
		} else {
			apkLabel.SetText(filepath.Base(apk))
			apkMissing.Hide()
			apkReady.Show()
			if !updateBusy {
				play.Enable()
			}
		}
	}
	browse := widget.NewButton("", func() {
		picker := dialog.NewFileOpen(func(file fyne.URIReadCloser, err error) {
			if err != nil {
				showError(err)
			} else if file != nil {
				apk = file.URI().Path()
				_ = file.Close()
				updateAPK()
			}
		}, window)
		picker.SetTitleText(text("Choose a Sideswipe APK", "Elegir un APK de Sideswipe"))
		picker.SetConfirmText(text("Open", "Abrir"))
		picker.SetDismissText(text("Cancel", "Cancelar"))
		picker.SetFilter(storage.NewExtensionFileFilter([]string{".apk", ".APK"}))
		picker.Show()
	})
	fps := widget.NewEntry()
	fps.SetText(strconv.Itoa(prefs.FPS))
	fps.Validator = func(value string) error {
		n, err := strconv.Atoi(value)
		if err != nil || n < 30 || n > 180 {
			return errors.New(text("Enter a value from 30 to 180 FPS", "Introduce un valor entre 30 y 180 FPS"))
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
	windowLabels := append([]string(nil), labels...)
	for index, size := range renderSizes {
		if size.height >= 720 {
			windowLabels[index] = strconv.Itoa(size.height) + "p"
		}
	}
	windowSize := widget.NewSelect(windowLabels, nil)
	windowSize.SetSelectedIndex(max(0, slices.Index(labels, prefs.WindowSize)))
	aspectLabels := append([]string(nil), windowAspectRatios...)
	aspectLabels[0] = text("Resizable (Any aspect ratio)", "Redimensionable (cualquier proporción)")
	windowAspect := widget.NewSelect(aspectLabels, nil)
	windowAspect.SetSelectedIndex(max(0, slices.Index(windowAspectRatios, prefs.WindowAspectRatio)))
	graphics := widget.NewSelect(nil, nil)
	graphicsIDs := []string{graphicsAutomatic, graphicsCPU}
	for _, adapter := range adapters {
		graphicsIDs = append(graphicsIDs, adapter.id)
	}
	graphicsSelection := prefs.Graphics
	if graphicsSelection == "" && os.Getenv("LUNARIA_ANGLE_BACKEND") == graphicsCPU {
		graphicsSelection = graphicsCPU
	}
	if !slices.Contains(graphicsIDs, graphicsSelection) {
		graphicsSelection = graphicsAutomatic
	}
	graphics.OnChanged = func(_ string) {
		index := graphics.SelectedIndex()
		if index < 0 || graphicsIDs[index] == graphicsSelection {
			return
		}
		updated := prefs
		updated.Graphics = graphicsIDs[index]
		if err := updated.save(preferencesPath); err != nil {
			graphics.SetSelectedIndex(slices.Index(graphicsIDs, graphicsSelection))
			showError(err)
			return
		}
		prefs = updated
		graphicsSelection = updated.Graphics
	}
	performanceKeys := []string{"Equilibrado", "Paralelo"}
	performance := widget.NewSelect(performanceKeys, nil)
	performance.SetSelectedIndex(0)
	performance.SetSelected(prefs.Performance)
	goalSpeed := widget.NewButton("", func() {
		unit := widget.NewSelect([]string{goalSpeedKilometres, goalSpeedMiles}, nil)
		unit.SetSelected(prefs.GoalSpeedUnit)
		enabled := widget.NewCheck(text("Enabled", "Activado"), nil)
		enabled.SetChecked(prefs.GoalSpeedEnabled)
		if !enabled.Checked {
			unit.Disable()
		}
		enabled.OnChanged = func(checked bool) {
			if checked {
				unit.Enable()
			} else {
				unit.Disable()
			}
		}
		settings := container.NewVBox(enabled, widget.NewLabel(text("Unit", "Unidad")), unit)
		dialog.NewCustomConfirm(text("Goal speed", "Velocidad del gol"), text("Save", "Guardar"), text("Cancel", "Cancelar"), settings, func(save bool) {
			if !save {
				return
			}
			updated := prefs
			updated.GoalSpeedEnabled, updated.GoalSpeedUnit = enabled.Checked, unit.Selected
			if err := updated.save(preferencesPath); err != nil {
				showError(err)
				return
			}
			prefs = updated
		}, window).Show()
	})
	overlay := widget.NewCheck("", nil)
	overlay.SetChecked(prefs.ShowFPS)
	languageSelect := widget.NewSelect([]string{"English", "Español"}, nil)
	languageSelect.SetSelected(text("English", "Español"))

	pads := widget.NewSelect(nil, nil)
	selections := make(map[string]gamepadSelection)
	var detectedLabels []string
	var firstConnectedName string
	var livePadPath string
	refreshingPads := false
	publishGamepad := func() error {
		if livePadPath == "" {
			return nil
		}
		return writeLiveGamepadSettings(livePadPath, selections[pads.Selected], prefs.GamepadMapping)
	}
	controllerImage := launcherImage(disconnectedControllerArtwork)
	controllerImage.Translucency = disconnectedControllerTranslucency
	pads.OnChanged = func(selected string) {
		if _, found := selections[selected]; !found {
			selected = ""
			if len(detectedLabels) != 0 {
				selected = detectedLabels[0]
			}
		}
		_, name, _ := strings.Cut(selected, " · ")
		if name == "" {
			name = firstConnectedName
		}
		asset := controllerArtwork(name)
		if controllerImage.Resource.Name() != asset {
			controllerImage.Translucency = 0
			if asset == disconnectedControllerArtwork {
				controllerImage.Translucency = disconnectedControllerTranslucency
			}
			controllerImage.Resource = launcherAsset(asset)
			controllerImage.Refresh()
		}
		if !refreshingPads {
			if err := publishGamepad(); err != nil {
				showError(fmt.Errorf(text("Could not update the running game's controller: %w", "No se pudo actualizar el mando del juego: %w"), err))
			}
		}
	}
	refreshPads := func(selectConnected bool) {
		refreshingPads = true
		refreshGamepadOptions(pads, text("Automatic", "Automático"), detectedLabels, selections, selectConnected)
		refreshingPads = false
		if err := publishGamepad(); err != nil {
			showError(fmt.Errorf(text("Could not update the running game's controller: %w", "No se pudo actualizar el mando del juego: %w"), err))
		}
	}
	closing := false
	var stopPadRefresh func()
	scanningPads := false
	padRefreshPending := false
	padStatus := widget.NewLabel("")
	padStatus.Wrapping = fyne.TextWrapWord
	var padMessage [2]string
	setPadStatus := func(en, es string) {
		padMessage = [2]string{en, es}
		padStatus.SetText(text(en, es))
	}
	status := widget.NewLabel("")
	status.Wrapping = fyne.TextWrapWord
	var failureLog string
	scan := widget.NewButton("", nil)
	configurePad := widget.NewButton("", func() {
		selectedPad := func() gamepadSelection {
			selection := selections[pads.Selected]
			if selection.slot == "" && len(detectedLabels) > 0 {
				selection = selections[detectedLabels[0]]
			}
			return selection
		}
		showGamepadMapping(window, prefs.Language, prefs.GamepadMapping, pads.Selected, selectedPad, l.captureGamepad, func(mapping string) error {
			updated := prefs
			updated.GamepadMapping = mapping
			if err := updated.save(preferencesPath); err != nil {
				return err
			}
			prefs = updated
			return publishGamepad()
		})
	})
	configureKeyboard := widget.NewButton("", func() {
		showKeyboardMapping(window, prefs.Language, prefs.KeyboardMapping, func(mapping string) error {
			updated := prefs
			updated.KeyboardMapping = mapping
			if err := updated.save(preferencesPath); err != nil {
				return err
			}
			prefs = updated
			return nil
		})
	})
	var refreshControllers func(bool)
	refreshControllers = func(manual bool) {
		if closing {
			return
		}
		if scanningPads {
			padRefreshPending = true
			return
		}
		scanningPads = true
		scan.Disable()
		if manual {
			setPadStatus("Looking for controllers…", "Buscando mandos…")
		}
		go func() {
			labels, detected, firstName, err := l.gamepads()
			fyne.Do(func() {
				if closing {
					return
				}
				scanningPads = false
				if padRefreshPending {
					padRefreshPending = false
					refreshControllers(false)
					return
				}
				scan.Enable()
				if err != nil {
					setPadStatus("Could not detect controllers", "No se pudieron consultar los mandos")
					return
				}
				changed := !slices.Equal(detectedLabels, labels) || !maps.Equal(selections, detected) || firstConnectedName != firstName
				detectedLabels, selections, firstConnectedName = labels, detected, firstName
				if changed {
					refreshPads(true)
				}
				if len(labels) == 0 {
					setPadStatus("No compatible controllers connected", "No hay mandos compatibles conectados")
				} else {
					setPadStatus("Controller detected", "Mando detectado")
				}
			})
		}()
	}
	scan.OnTapped = func() { refreshControllers(true) }

	var job *winjob.JobObject
	var stopDiscord func()
	window.SetCloseIntercept(func() {
		if updateBusy {
			return
		}
		closing = true
		if stopPadRefresh != nil {
			stopPadRefresh()
		}
		if livePadPath != "" {
			_ = os.Remove(livePadPath)
			livePadPath = ""
		}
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
	signOut := widget.NewButton("", func() {
		if job != nil {
			showError(errors.New(text("Close the game before signing out", "Cierra el juego antes de cerrar sesión")))
			return
		}
		confirm := dialog.NewConfirm(
			text("Sign out", "Cerrar sesión"),
			text("This signs out of Epic Games on this PC and clears its cache. Game progress is kept.",
				"Esto cierra la sesión de Epic Games en este PC y borra su caché. Tu progreso se conserva."),
			func(confirmed bool) {
				if !confirmed {
					return
				}
				removed, err := clearEpicSession(l.data)
				if err != nil {
					showError(fmt.Errorf(text("Could not sign out of Epic Games: %w", "No se pudo cerrar la sesión de Epic Games: %w"), err))
					return
				}
				if removed {
					status.SetText(text("Epic Games session closed", "Sesión de Epic Games cerrada"))
				} else {
					status.SetText(text("There is no Epic Games session to close", "No hay una sesión de Epic Games que cerrar"))
				}
			},
			window,
		)
		confirm.SetConfirmText(text("Sign out", "Cerrar sesión"))
		confirm.SetDismissText(text("Cancel", "Cancelar"))
		confirm.Show()
	})
	openReleases := func(manageVersions bool) {
		updateBusy = true
		setUpdateButtonsEnabled(false)
		play.Disable()
		showLauncherReleases(window, prefs.Language, manageVersions, func() {
			updateBusy = false
			setUpdateButtonsEnabled(true)
			updateAPK()
		})
	}
	update = widget.NewButton("", func() { openReleases(false) })
	versions = widget.NewButton("", func() { openReleases(true) })
	play = widget.NewButton("", func() {
		if err := fps.Validate(); err != nil {
			showError(err)
			return
		}
		if !strings.EqualFold(filepath.Ext(apk), ".apk") || !filepath.IsAbs(apk) {
			showError(errors.New(text("Select a Sideswipe APK file", "Selecciona un archivo APK de Sideswipe")))
			return
		}
		keyboardCodes, err := keyboardMappingCodes(prefs.KeyboardMapping, prefs.Language)
		if err != nil {
			showError(err)
			return
		}
		play.Disable()
		setUpdateButtonsEnabled(false)
		browse.Disable()
		languageSelect.Disable()
		signOut.Disable()
		failureLog = ""
		status.SetText(text("Checking APK…", "Comprobando APK…"))
		appliedPath, appliedFPS, appliedOverlay := apk, fps.Text, overlay.Checked
		appliedLanguage := prefs.Language
		appliedGraphics := graphicsSelection
		appliedPerformance := performanceKeys[performance.SelectedIndex()]
		size := renderSizes[quality.SelectedIndex()]
		windowTarget := renderSizes[windowSize.SelectedIndex()]
		aspectRatio := windowAspectRatios[windowAspect.SelectedIndex()]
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
			gameLogPath := filepath.Join(filepath.Dir(l.data), "logs", "latest.log")
			var matchLog *sideswipeMatchLog
			var frameLimitErr error
			requestedFPS, _ := strconv.Atoi(appliedFPS)
			if checkErr == nil {
				mods, modsErr = listLuaMods(filepath.Join(executableDir, "mods"))
				gameLogErr = os.MkdirAll(filepath.Dir(gameLogPath), 0700)
				if gameLogErr == nil {
					gameLog, gameLogErr = os.OpenFile(gameLogPath, os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0600)
				}
				matchLog = newSideswipeMatchLog(l.data, appliedLanguage)
				if len(mods) != 0 && gameLogErr == nil {
					session, modsErr = prepareLuaMods(mods, gameLog.Name(), requestedFPS)
				}
				if err := applySideswipeFrameLimit(l.data, requestedFPS); err != nil {
					frameLimitErr = fmt.Errorf(appliedLanguage.text("Could not apply the %d FPS target: %w", "No se pudo aplicar el objetivo de %d FPS: %w"), requestedFPS, err)
				} else if session != nil {
					session.logger.Printf(appliedLanguage.text("[FPS] Applied the %d FPS target to the Sideswipe profile", "[FPS] Objetivo de %d FPS aplicado al perfil de Sideswipe"), requestedFPS)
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
					setUpdateButtonsEnabled(true)
					languageSelect.Enable()
					signOut.Enable()
					updateAPK()
					showError(fmt.Errorf(text("Could not open the Sideswipe APK.\n%s", "No se pudo abrir el APK de Sideswipe.\n%s"), strings.TrimSpace(string(output))))
					return
				}
				cmd := l.command(context.Background(), "--profile", "default", appliedPath)
				pad := selections[pads.Selected]
				mapping := prefs.GamepadMapping
				cmd.Env = append(cmd.Env, graphicsEnvironment(appliedGraphics)...)
				cmd.Env = append(cmd.Env, windowSizeEnvironment(windowTarget)...)
				cmd.Env = append(cmd.Env, "LUNARIA_WINDOW_ASPECT_RATIO="+aspectRatio)
				engines := "2"
				if appliedPerformance == "Paralelo" {
					engines = "3"
				}
				showFPS := "0"
				if appliedOverlay {
					showFPS = "1"
				}
				cmd.Env = append(cmd.Env, "LUNARIA_GAMEPAD_SLOT="+pad.slot,
					"LUNARIA_GAMEPAD_GUID="+pad.guid, "LUNARIA_GAMEPAD_NAME="+pad.name,
					"LUNARIA_REFRESH_HZ="+strconv.Itoa(requestedFPS),
					"LUNARIA_LOCALE="+appliedLanguage.gameLocale(),
					"LUNARIA_GAMEPAD_MAPPING="+mapping,
					"LUNARIA_GOAL_SPEED_UNIT="+prefs.GoalSpeedUnit,
					"LUNARIA_GOAL_SPEED_ENABLED="+strconv.FormatBool(prefs.GoalSpeedEnabled),
					"LUNARIA_KEYBOARD_MAPPING="+keyboardCodes,
					"LUNARIA_A64_ENGINES="+engines, "LUNARIA_SHOW_FPS="+showFPS, "LUNARIA_RLSSDESK_PRESENCE=1")
				if requestedFPS > 60 && os.Getenv("LUNARIA_A64_SLICE_MS") == "" {
					// At high refresh a 10 ms guest time slice can outlast an entire frame.
					cmd.Env = append(cmd.Env, "LUNARIA_A64_SLICE_MS=4")
				}
				if size.width != 0 {
					cmd.Env = append(cmd.Env, fmt.Sprintf("LUNARIA_WIDTH=%d", size.width), fmt.Sprintf("LUNARIA_HEIGHT=%d", size.height))
				}
				cmd.Env = append(cmd.Env, "LUNARIA_RLSSDESK_RENDER_STATS=1")
				err := errors.Join(gameLogErr, frameLimitErr)
				var gamepadFile *os.File
				if err == nil {
					err = os.MkdirAll(l.data, 0700)
				}
				if err == nil {
					gamepadFile, err = os.CreateTemp(l.data, ".gamepad-live-*")
				}
				if err == nil {
					err = gamepadFile.Close()
				}
				if err == nil {
					err = writeLiveGamepadSettings(gamepadFile.Name(), pad, mapping)
				}
				if err == nil {
					cmd.Env = append(cmd.Env, "LUNARIA_GAMEPAD_LIVE_FILE="+gamepadFile.Name())
					cmd.Stdout, cmd.Stderr = gameLog, gameLog
					job, err = winjob.Start(cmd, winjob.WithKillOnJobClose())
				}
				if gameLog != nil {
					_ = gameLog.Close()
				}
				if err != nil {
					if gamepadFile != nil {
						_ = os.Remove(gamepadFile.Name())
					}
					if session != nil {
						session.close()
					}
					status.SetText("")
					browse.Enable()
					setUpdateButtonsEnabled(true)
					languageSelect.Enable()
					signOut.Enable()
					updateAPK()
					showError(fmt.Errorf(text("Could not start Lunaria: %w", "No se pudo iniciar Lunaria: %w"), err))
					return
				}
				livePadPath = gamepadFile.Name()
				status.SetText(text("Sideswipe is running", "Sideswipe en ejecución"))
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
					showError(modsErr)
				}
				prefs.APK = appliedPath
				if relative, err := filepath.Rel(executableDir, appliedPath); err == nil && filepath.IsLocal(relative) {
					prefs.APK = relative
				}
				prefs.Quality = size.label
				prefs.WindowSize = windowTarget.label
				prefs.WindowAspectRatio = aspectRatio
				prefs.Performance = appliedPerformance
				prefs.ShowFPS = appliedOverlay
				prefs.FPS = requestedFPS
				if err := prefs.save(preferencesPath); err != nil {
					showError(err)
				}
				go func() {
					err := cmd.Wait()
					finishPresence()
					fyne.Do(func() {
						_ = os.Remove(gamepadFile.Name())
						if job == nil {
							return
						}
						_ = job.Close()
						job = nil
						livePadPath = ""
						stopDiscord = nil
						browse.Enable()
						setUpdateButtonsEnabled(true)
						languageSelect.Enable()
						signOut.Enable()
						updateAPK()
						crashDetected := sessionLogIndicatesCrash(gameLogPath)
						if err == nil && !crashDetected {
							status.SetText("")
						} else {
							if err == nil {
								err = errors.New("Lunaria recorded a fatal error before exiting")
							}
							failureLog = gameLogPath
							deviceDetails := crashDeviceDetails(prefs, size, windowTarget, adapters)
							report, reportErr := persistCrashReport(l.data, gameLogPath, err, deviceDetails)
							if reportErr != nil {
								report += "\nReport collection warning: " + reportErr.Error()
							}
							showCrashReport(window, prefs.Language, report)
							status.SetText(text("Lunaria exited with an error. Log: ", "Lunaria terminó con un error. Registro: ") + failureLog)
						}
					})
				}()
			})
		}()
	})
	play.Importance = widget.HighImportance
	setupHeading := launcherHeading("", 22)
	controllerHeading := launcherHeading("", 19)
	configHeading := launcherHeading("", 19)
	region := launcherParagraph("")
	about := widget.NewButton("", func() { showAbout(window, prefs.Language) })
	creditsButton := widget.NewButton("", func() { showCredits(window, prefs.Language) })
	apkIcon := container.NewGridWrap(fyne.NewSize(31, 31), container.NewStack(apkMissing, apkReady))
	setup := container.NewVBox(setupHeading,
		container.NewBorder(nil, nil, apkIcon, browse, apkLabel), widget.NewSeparator())
	controllerArt := container.NewGridWrap(fyne.NewSize(185, 125), controllerImage)
	controller := container.NewVBox(controllerHeading, container.NewCenter(controllerArt),
		padStatus, configurePad, configureKeyboard, pads, scan)
	fields := []struct {
		en, es string
		input  fyne.CanvasObject
	}{
		{"Render size", "Resolución", quality},
		{"Window size", "Ventana", windowSize},
		{"Aspect ratio", "Proporción", windowAspect},
		{"Graphics", "Gráficos", graphics},
		{"Max FPS", "FPS máx.", fps},
		{"Language", "Idioma", languageSelect},
		{"Engines", "Motores", performance},
		{"Goal speed", "Vel. del gol", goalSpeed},
	}
	items := make([]*widget.FormItem, len(fields))
	for index, field := range fields {
		items[index] = widget.NewFormItem(text(field.en, field.es), field.input)
	}
	form := widget.NewForm(items...)
	config := container.NewVBox(configHeading, form, overlay, region, signOut)
	options := container.NewVBox(container.NewGridWithColumns(2, controller, config), status)
	window.SetContent(mainMenu(setup, options, play, update, versions, creditsButton, about))
	applyLanguage := func() {
		for index, field := range fields {
			items[index].Text = text(field.en, field.es)
		}
		qualityIndex, performanceIndex := quality.SelectedIndex(), performance.SelectedIndex()
		windowIndex := windowSize.SelectedIndex()
		labels[0] = text("Default", "Predeterminada")
		quality.SetOptions(labels)
		quality.SetSelectedIndex(qualityIndex)
		windowLabels[0] = text("Match render size", "Igual a resolución")
		windowSize.SetOptions(windowLabels)
		windowSize.SetSelectedIndex(windowIndex)
		aspectIndex := windowAspect.SelectedIndex()
		aspectLabels[0] = text("Resizable (Any aspect ratio)", "Redimensionable (cualquier proporción)")
		windowAspect.SetOptions(aspectLabels)
		windowAspect.SetSelectedIndex(aspectIndex)
		graphics.SetOptions(graphicsLabels(prefs.Language, adapters))
		graphics.SetSelectedIndex(slices.Index(graphicsIDs, graphicsSelection))
		performance.SetOptions([]string{text("Balanced", "Equilibrado"), text("Parallel", "Paralelo")})
		performance.SetSelectedIndex(performanceIndex)
		browse.SetText(text("Select .APK", "Elegir .APK"))
		play.SetText(text("Play", "Jugar"))
		update.SetText(text("Update", "Actualizar"))
		versions.SetText(text("Versions manager", "Gestor de versiones"))
		scan.SetText(text("Detect controllers", "Detectar mandos"))
		goalSpeed.SetText(text("Configure...", "Configurar..."))
		configurePad.SetText(text("Configure buttons…", "Configurar botones…"))
		configureKeyboard.SetText(text("Configure keyboard…", "Configurar teclado…"))
		overlay.SetText(text("Show FPS counter", "Mostrar contador de FPS"))
		padStatus.SetText(text(padMessage[0], padMessage[1]))
		if failureLog != "" {
			status.SetText(text("Lunaria exited with an error. Log: ", "Lunaria terminó con un error. Registro: ") + failureLog)
		}
		setupHeading.Text = text("Setup", "Preparación")
		setupHeading.Refresh()
		controllerHeading.Text = text("Controller", "Mando")
		controllerHeading.Refresh()
		configHeading.Text = text("Configuration", "Configuración")
		configHeading.Refresh()
		region.SetText(text("Change region in-game", "Cambia la región en el juego"))
		about.SetText(text("About", "Acerca de"))
		creditsButton.SetText(text("Credits", "Créditos"))
		signOut.SetText(text("Sign out", "Cerrar sesión"))
		form.Refresh()
		refreshPads(false)
		updateAPK()
		window.Content().Refresh()
	}
	languageSelect.OnChanged = func(selected string) {
		language := english
		if selected == "Español" {
			language = spanish
		}
		if language == prefs.Language {
			return
		}
		updated := prefs
		updated.Language = language
		if err := updated.save(preferencesPath); err != nil {
			languageSelect.SetSelected(text("English", "Español"))
			showError(err)
			return
		}
		prefs = updated
		applyLanguage()
	}
	applyLanguage()
	var notificationErr error
	stopPadRefresh, notificationErr = watchGamepadDevices(func() { fyne.Do(func() { refreshControllers(false) }) })
	if notificationErr != nil {
		setPadStatus("Automatic controller detection unavailable; use Detect controllers", "Deteccion automatica no disponible; usa Detectar mandos")
	}
	scan.OnTapped()
	if !prefs.WelcomeAcknowledged {
		showWelcome(window, prefs.Language, func() error {
			updated := prefs
			updated.WelcomeAcknowledged = true
			if err := updated.save(preferencesPath); err != nil {
				return err
			}
			prefs = updated
			return nil
		})
	}
}
