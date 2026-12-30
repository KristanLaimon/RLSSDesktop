package main

import (
	"path/filepath"
	"testing"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/test"
	"fyne.io/fyne/v2/widget"
)

func TestNormalizeGamepadSources(t *testing.T) {
	for _, test := range []struct {
		input, want string
		invalid     bool
	}{
		{input: "  "},
		{input: "y, rt ", want: "Y,RT"},
		{input: " rb ", want: "RIGHT_SHOULDER"},
		{input: "LB", want: "LEFT_SHOULDER"},
		{input: "L3, View, D-pad up", want: "LEFT_THUMB,BACK,DPAD_UP"},
		{input: " DPAD_UP , left_thumb ", want: "DPAD_UP,LEFT_THUMB"},
		{input: "X,", invalid: true},
		{input: "X;A=B", invalid: true},
	} {
		got, err := normalizeGamepadSources(test.input, english)
		if got != test.want || (err != nil) != test.invalid {
			t.Errorf("normalizeGamepadSources(%q) = %q, %v; want %q, invalid=%v",
				test.input, got, err, test.want, test.invalid)
		}
	}
}

func TestRefreshGamepadOptions(t *testing.T) {
	test.NewTempApp(t)
	pads := widget.NewSelect(nil, nil)
	first, second := "0 · First", "1 · Second"
	refreshGamepadOptions(pads, "Automatic", nil, nil, false)
	refreshGamepadOptions(pads, "Automatic", []string{first, second}, map[string]gamepadSelection{first: {}, second: {}}, true)
	if pads.Selected != first {
		t.Fatalf("connected controller = %q, want %q", pads.Selected, first)
	}
	pads.SetSelected(second)
	refreshGamepadOptions(pads, "Automatic", []string{first, second}, map[string]gamepadSelection{first: {}, second: {}}, true)
	if pads.Selected != second {
		t.Fatalf("manual selection = %q, want %q", pads.Selected, second)
	}
	refreshGamepadOptions(pads, "Automatic", []string{first}, map[string]gamepadSelection{first: {}}, true)
	if pads.Selected != first {
		t.Fatalf("after disconnect = %q, want %q", pads.Selected, first)
	}
	refreshGamepadOptions(pads, "Automatic", nil, nil, true)
	if pads.Selected != "Automatic" {
		t.Fatalf("after all disconnect = %q, want Automatic", pads.Selected)
	}
}

func TestGamepadSettingsSaveAndResetShoulderSwap(t *testing.T) {
	for _, scenario := range []struct {
		label, open, save, reset string
		language                 launcherLanguage
	}{
		{"English", "Configure buttons…", "Save", "Reset", english},
		{"Spanish", "Configurar botones…", "Guardar", "Restablecer", spanish},
	} {
		t.Run(scenario.label, func(t *testing.T) {
			application := test.NewTempApp(t)
			window := application.NewWindow("RLSSDesk")
			window.Resize(fyne.NewSize(890, 605))
			defer window.Close()
			path := filepath.Join(t.TempDir(), "preferences.json")
			prefs := launcherPreferences{Language: scenario.language, FPS: 60, WelcomeAcknowledged: true}
			showSettings(window, path, prefs, launcher{runtime: t.TempDir()}, nil)
			open := keyboardDialogButton(window.Content(), scenario.open)
			if open == nil {
				t.Fatal("controller settings button is missing")
			}
			openEditor := func() (*widget.PopUp, map[string]*widget.Entry) {
				t.Helper()
				test.Tap(open)
				popup, ok := window.Canvas().Overlays().Top().(*widget.PopUp)
				if !ok {
					t.Fatal("controller settings popup is missing")
				}
				entries := make(map[string]*widget.Entry)
				collectGamepadEntries(popup.Content, entries)
				if entries["LEFT_SHOULDER"] == nil || entries["RIGHT_SHOULDER"] == nil {
					t.Fatal("LB or RB entry is missing")
				}
				return popup, entries
			}
			assertStoredMapping := func(want string) {
				t.Helper()
				stored, err := loadLauncherPreferences(path)
				if err != nil || stored.GamepadMapping != want {
					t.Fatalf("stored mapping = %q, %v, want %q", stored.GamepadMapping, err, want)
				}
			}
			popup, entries := openEditor()
			test.Type(entries["LEFT_SHOULDER"], " rb ")
			test.Type(entries["RIGHT_SHOULDER"], "LB")
			test.Tap(keyboardDialogButton(popup.Content, scenario.save))
			const swap = "LEFT_SHOULDER=RIGHT_SHOULDER;RIGHT_SHOULDER=LEFT_SHOULDER"
			assertStoredMapping(swap)

			popup, entries = openEditor()
			if entries["LEFT_SHOULDER"].Text != "RIGHT_SHOULDER" || entries["RIGHT_SHOULDER"].Text != "LEFT_SHOULDER" {
				t.Fatal("reopened settings lost the saved LB/RB mapping")
			}
			entries["LEFT_SHOULDER"].SetText("RB,")
			test.Tap(keyboardDialogButton(popup.Content, scenario.save))
			if window.Canvas().Overlays().Top() != popup {
				t.Fatal("invalid mapping closed the editor")
			}
			assertStoredMapping(swap)

			test.Tap(keyboardDialogButton(popup.Content, scenario.reset))
			test.Tap(keyboardDialogButton(popup.Content, scenario.save))
			assertStoredMapping("")
		})
	}
}

func collectGamepadEntries(object fyne.CanvasObject, entries map[string]*widget.Entry) {
	switch object := object.(type) {
	case *widget.Entry:
		entries[object.PlaceHolder] = object
	case *container.Scroll:
		collectGamepadEntries(object.Content, entries)
	case *container.ThemeOverride:
		collectGamepadEntries(object.Content, entries)
	case *fyne.Container:
		for _, child := range object.Objects {
			collectGamepadEntries(child, entries)
		}
	}
}
