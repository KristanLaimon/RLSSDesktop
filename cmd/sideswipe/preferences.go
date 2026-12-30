package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
)

type launcherPreferences struct {
	WelcomeAcknowledged bool             `json:"welcome-acknowledged,omitempty"`
	APK                 string           `json:"apk"`
	Language            launcherLanguage `json:"language"`
	FPS                 int              `json:"fps"`
	Quality             string           `json:"quality"`
	WindowSize          string           `json:"window-size,omitempty"`
	WindowAspectRatio   string           `json:"window-aspect-ratio,omitempty"`
	Graphics            string           `json:"graphics,omitempty"`
	Performance         string           `json:"performance"`
	ShowFPS             bool             `json:"show-fps"`
	GamepadMapping      string           `json:"gamepad-mapping"`
	KeyboardMapping     string           `json:"keyboard-mapping,omitempty"`
	GoalSpeedEnabled    bool             `json:"goal-speed-enabled"`
	GoalSpeedUnit       string           `json:"goal-speed-unit,omitempty"`
}

const (
	goalSpeedKilometres = "km/h"
	goalSpeedMiles      = "mph"
)

func loadLauncherPreferences(path string) (launcherPreferences, error) {
	prefs := launcherPreferences{Language: english, FPS: 60, ShowFPS: true, GoalSpeedEnabled: true, GoalSpeedUnit: goalSpeedKilometres}
	data, err := os.ReadFile(path)
	if errors.Is(err, os.ErrNotExist) {
		return prefs, nil
	}
	if err == nil {
		err = json.Unmarshal(data, &prefs)
	}
	if prefs.Language != spanish {
		prefs.Language = english
	}
	if prefs.GoalSpeedUnit != goalSpeedMiles {
		prefs.GoalSpeedUnit = goalSpeedKilometres
	}
	if err != nil {
		return prefs, fmt.Errorf(prefs.Language.text("Could not read the settings at %s: %w", "No se pudo leer la configuración %s: %w"), path, err)
	}
	return prefs, nil
}

func (prefs launcherPreferences) save(path string) error {
	err := prefs.write(path)
	if err != nil {
		return fmt.Errorf(prefs.Language.text("Could not save the settings at %s: %w", "No se pudo guardar la configuración %s: %w"), path, err)
	}
	return nil
}

func (prefs launcherPreferences) write(path string) error {
	file, err := os.CreateTemp(filepath.Dir(path), ".preferences-*.tmp")
	if err != nil {
		return err
	}
	defer os.Remove(file.Name())

	writeErr := json.NewEncoder(file).Encode(prefs)
	if err := errors.Join(writeErr, file.Close()); err != nil {
		return err
	}
	return os.Rename(file.Name(), path)
}
