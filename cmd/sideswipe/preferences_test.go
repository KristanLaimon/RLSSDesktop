package main

import (
	"os"
	"path/filepath"
	"testing"
)

func TestPortablePreferences(t *testing.T) {
	path := filepath.Join(t.TempDir(), "preferences.json")
	defaults, err := loadLauncherPreferences(path)
	if err != nil || defaults.Language != english || defaults.FPS != 60 || !defaults.ShowFPS || !defaults.GoalSpeedEnabled || defaults.GoalSpeedUnit != goalSpeedKilometres {
		t.Fatalf("default preferences = %+v, %v", defaults, err)
	}

	legacy := []byte(`{"apk":"C:/Games/Sideswipe.apk","fps":90,"show-fps":false,"gamepad-mapping":"B=Y,RT","fyne:fileDialogViewLayout":1}`)
	if err := os.WriteFile(path, legacy, 0600); err != nil {
		t.Fatal(err)
	}
	prefs, err := loadLauncherPreferences(path)
	want := launcherPreferences{APK: "C:/Games/Sideswipe.apk", Language: english, FPS: 90, GamepadMapping: "B=Y,RT", GoalSpeedEnabled: true, GoalSpeedUnit: goalSpeedKilometres}
	if err != nil || prefs != want {
		t.Fatalf("legacy preferences = %+v, %v", prefs, err)
	}
	want.GamepadMapping = ""
	want.Language = spanish
	want.WelcomeAcknowledged = true
	want.GoalSpeedEnabled = false
	want.GoalSpeedUnit = goalSpeedMiles
	if err := want.save(path); err != nil {
		t.Fatal(err)
	}
	if got, err := loadLauncherPreferences(path); err != nil || got != want {
		t.Fatalf("updated preferences = %+v, %v", got, err)
	}
	if err := os.WriteFile(path, []byte(`{"goal-speed-unit":"unknown"}`), 0600); err != nil {
		t.Fatal(err)
	}
	if got, err := loadLauncherPreferences(path); err != nil || got.GoalSpeedUnit != goalSpeedKilometres {
		t.Fatalf("invalid unit = %q, %v; want km/h", got.GoalSpeedUnit, err)
	}
}
