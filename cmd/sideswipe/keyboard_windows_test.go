package main

import (
	"path/filepath"
	"testing"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/test"
	"fyne.io/fyne/v2/widget"
)

func TestKeyboardMappingMenuSavesBindings(t *testing.T) {
	application := test.NewTempApp(t)
	window := application.NewWindow("RLSSDesk")
	window.Resize(fyne.NewSize(890, 605))
	defer window.Close()
	path := filepath.Join(t.TempDir(), "preferences.json")
	prefs := launcherPreferences{Language: english, FPS: 60, WelcomeAcknowledged: true, KeyboardMapping: "K;J;;;;;"}
	showSettings(window, path, prefs, launcher{runtime: t.TempDir()}, nil)
	open := keyboardDialogButton(window.Content(), "Configure keyboard…")
	if open == nil {
		t.Fatal("keyboard settings button is missing")
	}
	test.Tap(open)
	popup, ok := window.Canvas().Overlays().Top().(*widget.PopUp)
	if !ok {
		t.Fatal("keyboard settings dialog is missing")
	}
	form := settingsForm(popup.Content)
	if form == nil || len(form.Items) != 8 || form.Items[7].Text != "Half turn (LT)" {
		t.Fatal("keyboard actions are missing")
	}
	boost := form.Items[0].Widget.(*widget.Entry)
	jump := form.Items[1].Widget.(*widget.Entry)
	combo := form.Items[2].Widget.(*widget.Entry)
	trigger := form.Items[7].Widget.(*widget.Entry)
	if boost.Text != "K" || jump.Text != "J" || trigger.PlaceHolder != "L" {
		t.Fatal("old bindings or the new LT default are missing")
	}
	trigger.SetText("H")
	if combo.PlaceHolder != "Unassigned" {
		t.Fatalf("expected the default combo key to be removed, got %q", combo.PlaceHolder)
	}
	save := keyboardDialogButton(popup.Content, "Save")
	if save == nil {
		t.Fatal("keyboard save button is missing")
	}
	combo.SetText("K")
	if !save.Disabled() {
		t.Fatal("saving should be disabled while K is assigned to two actions")
	}
	combo.SetText("")
	if save.Disabled() {
		t.Fatal("saving should be enabled after the duplicate is cleared")
	}
	test.Tap(save)
	stored, err := loadLauncherPreferences(path)
	if err != nil || stored.KeyboardMapping != "K;J;;;;;;H" {
		t.Fatalf("saved keyboard mapping = %q, %v", stored.KeyboardMapping, err)
	}
	const want = "75;74;;87,265;83,264;65,263;68,262;72"
	if codes, err := keyboardMappingCodes(stored.KeyboardMapping, english); err != nil || codes != want {
		t.Fatalf("keyboard mapping codes = %q, %v, want %q", codes, err, want)
	}

	test.Tap(open)
	popup = window.Canvas().Overlays().Top().(*widget.PopUp)
	reset := keyboardDialogButton(popup.Content, "Reset")
	if reset == nil {
		t.Fatal("keyboard reset button is missing")
	}
	test.Tap(reset)
	test.Tap(keyboardDialogButton(popup.Content, "Save"))
	stored, err = loadLauncherPreferences(path)
	if err != nil || stored.KeyboardMapping != "" {
		t.Fatalf("reset keyboard mapping = %q, %v", stored.KeyboardMapping, err)
	}
}

func TestKeyboardMappingRejectsInvalidKeys(t *testing.T) {
	for _, mapping := range []string{"J, Space", "LeftShift,;;;;;;", "F12;;;;;;", "Shift;Left Shift;;;;;"} {
		if _, err := keyboardMappingCodes(mapping, english); err == nil {
			t.Errorf("keyboard mapping %q should be invalid", mapping)
		}
	}
}

func TestKeyboardMappingKeepsAvailableDefaultKeys(t *testing.T) {
	const want = "340,87;90;75;265;83,264;65,263;68,262;76"
	if codes, err := keyboardMappingCodes("LeftShift, W;Z;;;;;", english); err != nil || codes != want {
		t.Fatalf("keyboard mapping codes = %q, %v, want %q", codes, err, want)
	}
	bindings := resolveKeyboardBindings([]string{"K", "", "K", "", "", "", "", ""}, english)
	if bindings[0].err == nil || bindings[2].err == nil {
		t.Fatal("both actions should report an explicitly duplicated key")
	}
}

func keyboardDialogButton(object fyne.CanvasObject, text string) *widget.Button {
	switch object := object.(type) {
	case *widget.Button:
		if object.Text == text {
			return object
		}
	case *container.Scroll:
		return keyboardDialogButton(object.Content, text)
	case *container.ThemeOverride:
		return keyboardDialogButton(object.Content, text)
	case *fyne.Container:
		for _, child := range object.Objects {
			if button := keyboardDialogButton(child, text); button != nil {
				return button
			}
		}
	}
	return nil
}
