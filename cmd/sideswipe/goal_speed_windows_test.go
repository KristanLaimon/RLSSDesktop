package main

import (
	"path/filepath"
	"testing"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/test"
	"fyne.io/fyne/v2/widget"
)

func TestGoalSpeedSettings(t *testing.T) {
	application := test.NewTempApp(t)
	window := application.NewWindow("RLSSDesk")
	window.Resize(fyne.NewSize(970, 605))
	defer window.Close()
	path := filepath.Join(t.TempDir(), "preferences.json")
	prefs, err := loadLauncherPreferences(path)
	if err != nil {
		t.Fatal(err)
	}
	prefs.WelcomeAcknowledged = true
	showSettings(window, path, prefs, launcher{runtime: t.TempDir()}, nil)
	form := settingsForm(window.Content())
	var button *widget.Button
	for _, item := range form.Items {
		if item.Text == "Goal speed" {
			button, _ = item.Widget.(*widget.Button)
		}
	}
	if button == nil {
		t.Fatal("goal speed button missing")
	}
	test.Tap(button)
	popup := window.Canvas().Overlays().Top().(*widget.PopUp)
	var enabled *widget.Check
	var unit *widget.Select
	var visit func(fyne.CanvasObject)
	visit = func(object fyne.CanvasObject) {
		switch obj := object.(type) {
		case *widget.Check:
			enabled = obj
		case *widget.Select:
			unit = obj
		case *fyne.Container:
			for _, child := range obj.Objects {
				visit(child)
			}
		case *container.Scroll:
			visit(obj.Content)
		}
	}
	visit(popup.Content)
	if enabled == nil || unit == nil || !enabled.Checked || unit.Selected != goalSpeedKilometres || unit.Disabled() {
		t.Fatal("incorrect initial goal speed settings")
	}
	unit.SetSelected(goalSpeedMiles)
	enabled.SetChecked(false)
	if !unit.Disabled() {
		t.Fatal("unit remains enabled")
	}
	test.Tap(keyboardDialogButton(popup.Content, "Save"))
	stored, err := loadLauncherPreferences(path)
	if err != nil || stored.GoalSpeedEnabled || stored.GoalSpeedUnit != goalSpeedMiles {
		t.Fatalf("stored settings = %+v, %v", stored, err)
	}
	test.Tap(button)
	popup = window.Canvas().Overlays().Top().(*widget.PopUp)
	visit(popup.Content)
	if enabled.Checked || !unit.Disabled() || unit.Selected != goalSpeedMiles {
		t.Fatal("saved settings not restored")
	}
	enabled.SetChecked(true)
	if unit.Disabled() {
		t.Fatal("unit remains disabled")
	}
	test.Tap(keyboardDialogButton(popup.Content, "Cancel"))
	stored, _ = loadLauncherPreferences(path)
	if stored.GoalSpeedEnabled {
		t.Fatal("cancel saved the change")
	}
}
