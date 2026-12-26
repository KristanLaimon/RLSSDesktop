package main

import (
	"context"
	"crypto/sha256"
	_ "embed"
	"encoding/base64"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"syscall"
	"time"
	"unicode/utf16"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/widget"
	"golang.org/x/sys/windows"
)

//go:embed install-update.ps1
var installUpdateScript string

var updateHTTPClient = &http.Client{
	CheckRedirect: func(req *http.Request, via []*http.Request) error {
		switch req.URL.Host {
		case "api.github.com", "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com":
			if req.URL.Scheme == "https" && len(via) < 10 {
				return nil
			}
		}
		return fmt.Errorf("unexpected GitHub update redirect")
	},
}

func showLauncherReleases(window fyne.Window, language launcherLanguage, manageVersions bool, finish func()) {
	text := language.text
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	checking := showUpdateProgress(window, language, text("Checking for updates…", "Buscando actualizaciones…"), cancel)
	go func() {
		endpoint := "https://api.github.com/repos/" + updateRepository + "/releases"
		releases, err := loadLauncherReleases(ctx, updateHTTPClient, endpoint)
		var release launcherRelease
		if err == nil && !manageVersions {
			release, err = latestLauncherUpdate(releases, launcherUpdateVersion)
		}
		fyne.Do(func() {
			if ctx.Err() != nil {
				err = ctx.Err()
			}
			checking.Hide()
			if err != nil {
				finish()
				if !errors.Is(err, context.Canceled) {
					showUpdateError(window, language, fmt.Errorf(text("Could not load releases: %w", "No se pudieron consultar las versiones: %w"), err))
				}
				return
			}
			if manageVersions && len(releases) > 0 {
				showVersionManager(window, language, releases, finish)
				return
			}
			if release.Tag == "" {
				finish()
				title, body := text("Update", "Actualizar"), text("You have the latest compatible release.", "Tienes la versión compatible más reciente.")
				if manageVersions {
					title, body = text("Versions manager", "Gestor de versiones"), text("No published releases found.", "No se encontraron versiones publicadas.")
				}
				message := dialog.NewInformation(title, body, window)
				message.SetDismissText(text("Close", "Cerrar"))
				message.Show()
				return
			}
			_, notes := releaseNotes(release.Notes)
			dialog.NewCustomConfirm(fmt.Sprintf(text("What's new in %s", "Novedades en %s"), release.Tag),
				text("Install and restart", "Instalar y reiniciar"), text("Cancel", "Cancelar"), notes,
				func(confirmed bool) {
					if confirmed {
						installLauncherRelease(window, language, release, finish)
					} else {
						finish()
					}
				}, window).Show()
		})
	}()
}

func showVersionManager(window fyne.Window, language launcherLanguage, releases []launcherRelease, finish func()) {
	text := language.text
	choices := make([]string, len(releases))
	for i, release := range releases {
		label := release.Tag
		if release.Tag == launcherUpdateVersion {
			label += text(" · Installed", " · Instalada")
		}
		if release.Installer.Label != updaterAssetLabel {
			label += text(" · No updater", " · Sin actualizador")
		}
		choices[i] = label
	}
	notes, scroll := releaseNotes("")
	status := widget.NewLabel("")
	status.Wrapping = fyne.TextWrapWord
	versions := widget.NewSelect(choices, nil)
	manager := dialog.NewCustomWithoutButtons(text("Versions manager", "Gestor de versiones"),
		container.NewVBox(versions, status, scroll), window)
	var installing bool
	install := widget.NewButton(text("Install and restart", "Instalar y reiniciar"), func() {
		release := releases[versions.SelectedIndex()]
		if release.Installer.Label != updaterAssetLabel {
			warning := dialog.NewConfirm(fmt.Sprintf(text("Install %s?", "¿Instalar %s?"), release.Tag),
				text("This version has no updater. To update again, download a newer RLSSDesk.exe from GitHub Releases.",
					"Esta versión no tiene actualizador. Para actualizar de nuevo, descarga un RLSSDesk.exe más reciente desde GitHub Releases."),
				func(confirmed bool) {
					if confirmed {
						installing = true
						manager.Hide()
						installLauncherRelease(window, language, release, finish)
					}
				}, window)
			warning.SetConfirmText(text("Install and restart", "Instalar y reiniciar"))
			warning.SetDismissText(text("Cancel", "Cancelar"))
			warning.Show()
			return
		}
		installing = true
		manager.Hide()
		installLauncherRelease(window, language, release, finish)
	})
	install.Importance = widget.HighImportance
	versions.OnChanged = func(string) {
		release := releases[versions.SelectedIndex()]
		notes.ParseMarkdown(release.Notes)
		scroll.ScrollToTop()
		status.SetText("")
		install.Disable()
		switch {
		case release.Tag == launcherUpdateVersion:
			status.SetText(text("Currently installed", "Instalada actualmente"))
		case release.Installer.URL == "":
			status.SetText(text("No verified Windows download is available for this release.", "Esta versión no tiene una descarga verificada para Windows."))
		default:
			install.Enable()
		}
	}
	manager.SetButtons([]fyne.CanvasObject{widget.NewButton(text("Close", "Cerrar"), manager.Hide), install})
	manager.SetOnClosed(func() {
		if !installing {
			finish()
		}
	})
	versions.SetSelectedIndex(0)
	manager.Show()
}

func installLauncherRelease(window fyne.Window, language launcherLanguage, release launcherRelease, finish func()) {
	text := language.text
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Minute)
	progress := showUpdateProgress(window, language, fmt.Sprintf(text("Downloading %s…", "Descargando %s…"), release.Tag), cancel)
	go func() {
		defer cancel()
		err := stageLauncherUpdate(ctx, release.Installer, language)
		fyne.Do(func() {
			if err == nil {
				window.SetCloseIntercept(nil)
				window.Close()
				return
			}
			progress.Hide()
			finish()
			if !errors.Is(err, context.Canceled) {
				showUpdateError(window, language, fmt.Errorf(text("Could not install release: %w", "No se pudo instalar la versión: %w"), err))
			}
		})
	}()
}

func showUpdateProgress(window fyne.Window, language launcherLanguage, title string, cancel context.CancelFunc) *dialog.CustomDialog {
	progress := dialog.NewCustom(title, language.text("Cancel", "Cancelar"), widget.NewProgressBarInfinite(), window)
	progress.SetOnClosed(cancel)
	progress.Show()
	return progress
}

func releaseNotes(markdown string) (*widget.RichText, *container.Scroll) {
	notes := widget.NewRichTextFromMarkdown(markdown)
	notes.Wrapping = fyne.TextWrapWord
	scroll := container.NewVScroll(notes)
	scroll.SetMinSize(fyne.NewSize(440, 210))
	return notes, scroll
}

func showUpdateError(window fyne.Window, language launcherLanguage, err error) {
	message := dialog.NewError(err, window)
	message.SetDismissText(language.text("Close", "Cerrar"))
	message.Show()
}

func stageLauncherUpdate(ctx context.Context, asset updateAsset, language launcherLanguage) error {
	executable, err := os.Executable()
	if err != nil {
		return err
	}
	original, err := os.Open(executable)
	if err != nil {
		return err
	}
	originalHash := sha256.New()
	_, hashErr := io.Copy(originalHash, original)
	if err := errors.Join(hashErr, original.Close()); err != nil {
		return err
	}
	staged, err := os.CreateTemp(filepath.Dir(executable), ".rlssdesk-update-*.download")
	if err != nil {
		return err
	}
	handedOff := false
	defer func() {
		if !handedOff {
			os.Remove(staged.Name())
		}
	}()
	downloadErr := downloadLauncherUpdate(ctx, updateHTTPClient, asset, staged)
	if downloadErr == nil {
		downloadErr = staged.Sync()
	}
	if err := errors.Join(downloadErr, staged.Close()); err != nil {
		return err
	}
	systemDirectory, err := windows.GetSystemDirectory()
	if err != nil {
		return err
	}
	powershell := filepath.Join(systemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")
	// Use a constant command and pass paths through the environment to preserve literal Windows filenames.
	command := utf16.Encode([]rune(installUpdateScript))
	commandBytes := make([]byte, 0, 2*len(command))
	for _, unit := range command {
		commandBytes = append(commandBytes, byte(unit), byte(unit>>8))
	}
	cmd := exec.Command(powershell, "-NoProfile", "-NonInteractive", "-EncodedCommand", base64.StdEncoding.EncodeToString(commandBytes))
	cmd.SysProcAttr = &syscall.SysProcAttr{CreationFlags: windows.CREATE_NO_WINDOW}
	cmd.Env = append(cmd.Environ(),
		"RLSSDESK_UPDATE_TARGET="+executable,
		"RLSSDESK_UPDATE_STAGED="+staged.Name(),
		"RLSSDESK_UPDATE_PARENT="+strconv.Itoa(os.Getpid()),
		fmt.Sprintf("RLSSDESK_UPDATE_MUTEX=Local\\RLSSDeskUpdate-%x", sha256.Sum256([]byte(strings.ToUpper(executable)))),
		"RLSSDESK_UPDATE_DIGEST="+strings.TrimPrefix(asset.Digest, "sha256:"),
		fmt.Sprintf("RLSSDESK_UPDATE_ORIGINAL=%x", originalHash.Sum(nil)),
		"RLSSDESK_UPDATE_ERROR="+language.text("Could not install the update.", "No se pudo instalar la actualización."))
	if err := ctx.Err(); err != nil {
		return err
	}
	if err := cmd.Start(); err != nil {
		return err
	}
	handedOff = true
	_ = cmd.Process.Release()
	return nil
}
