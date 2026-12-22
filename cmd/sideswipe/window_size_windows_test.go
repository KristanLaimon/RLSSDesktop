package main

import (
	"path/filepath"
	"slices"
	"testing"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/test"
	"fyne.io/fyne/v2/widget"
)

func TestLauncherKeepsRenderAndWindowSizesIndependent(t *testing.T) {
	application := test.NewTempApp(t)
	window := application.NewWindow("RLSSDesk")
	window.Resize(fyne.NewSize(890, 725))
	defer window.Close()
	path := filepath.Join(t.TempDir(), "preferences.json")
	prefs := launcherPreferences{
		Language: english, FPS: 30, WelcomeAcknowledged: true,
		Quality: renderSizes[1].label, WindowSize: renderSizes[4].label, WindowAspectRatio: "5:4",
	}
	if err := prefs.save(path); err != nil {
		t.Fatal(err)
	}
	prefs, err := loadLauncherPreferences(path)
	if err != nil {
		t.Fatal(err)
	}
	showSettings(window, path, prefs, launcher{runtime: t.TempDir()}, nil)
	form := settingsForm(window.Content())
	if form == nil {
		t.Fatal("launcher form is missing")
	}
	selected := make(map[string]int)
	for _, item := range form.Items {
		if item.Text == "Aspect ratio" {
			aspect := item.Widget.(*widget.Select)
			if aspect.Selected != "5:4" || !slices.Equal(aspect.Options[:3], []string{"Resizable (Any aspect ratio)", "5:4", "4:3"}) {
				t.Fatalf("aspect ratio selection %q, options %v", aspect.Selected, aspect.Options)
			}
			selected[item.Text] = aspect.SelectedIndex()
		}
		if item.Text == "Render size" || item.Text == "Window size" {
			selected[item.Text] = item.Widget.(*widget.Select).SelectedIndex()
		}
	}
	if selected["Render size"] != 1 || selected["Window size"] != 4 || selected["Aspect ratio"] != 1 {
		t.Fatalf("expected 640x360 render and 1920x1080 window, got %v", selected)
	}
	want := []string{"LUNARIA_RESIZE_MODE=fixed", "LUNARIA_WINDOW_WIDTH=1920", "LUNARIA_WINDOW_HEIGHT=1080"}
	if env := windowSizeEnvironment(renderSizes[selected["Window size"]]); !slices.Equal(env, want) {
		t.Fatalf("window size environment %v, want %v", env, want)
	}
	if env := windowSizeEnvironment(renderSizes[0]); len(env) != 0 {
		t.Fatalf("default window size should keep the existing resize mode, got %v", env)
	}
}
