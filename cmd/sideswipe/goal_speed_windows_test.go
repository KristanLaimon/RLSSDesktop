package main

import (
	"path/filepath"
	"testing"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/test"
	"fyne.io/fyne/v2/widget"
)

func TestGoalSpeedUnitSelection(t *testing.T) {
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
	if form == nil {
		t.Fatal("launcher settings form is missing")
	}
	for _, item := range form.Items {
		if item.Text != "Goal speed" {
			continue
		}
		selectUnit := item.Widget.(*widget.Select)
		if selectUnit.Selected != goalSpeedKilometres {
			t.Fatalf("default speed unit = %q", selectUnit.Selected)
		}
		selectUnit.SetSelected(goalSpeedMiles)
		stored, err := loadLauncherPreferences(path)
		if err != nil || stored.GoalSpeedUnit != goalSpeedMiles {
			t.Fatalf("stored speed unit = %q, %v", stored.GoalSpeedUnit, err)
		}
		return
	}
	t.Fatal("goal speed unit setting is missing")
}
