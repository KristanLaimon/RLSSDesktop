package main

import (
	"path/filepath"
	"slices"
	"testing"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/test"
	"fyne.io/fyne/v2/widget"
)

func TestLauncherGraphicsSelection(t *testing.T) {
	t.Setenv("LUNARIA_ANGLE_BACKEND", "")
	application := test.NewTempApp(t)
	window := application.NewWindow("RLSSDesk")
	window.Resize(fyne.NewSize(890, 725))
	defer window.Close()
	path := filepath.Join(t.TempDir(), "preferences.json")
	prefs, err := loadLauncherPreferences(path)
	if err != nil {
		t.Fatal(err)
	}
	prefs.WelcomeAcknowledged = true
	adapters := []graphicsAdapter{{"gpu-one", "Test GPU"}, {"gpu-two", "Test GPU"}}
	showSettings(window, path, prefs, launcher{runtime: t.TempDir()}, adapters)
	form := settingsForm(window.Content())
	if form == nil {
		t.Fatal("launcher form is missing")
	}
	var selector *widget.Select
	for _, item := range form.Items {
		if item.Text == "Graphics" {
			selector = item.Widget.(*widget.Select)
			break
		}
	}
	if selector == nil || !slices.Equal(selector.Options, []string{"Automatic", "CPU only (WARP)", "Test GPU", "Test GPU (2)"}) {
		t.Fatal("expected Automatic, WARP and two distinct GPU options")
	}
	if selector.SelectedIndex() != 0 {
		t.Fatal("missing graphics preference should select Automatic")
	}
	for _, selection := range []struct {
		index                int
		id, backend, adapter string
	}{
		{3, "gpu-two", "d3d11", "gpu-two"},
		{1, graphicsCPU, "warp", ""},
		{0, graphicsAutomatic, "auto", ""},
	} {
		selector.SetSelectedIndex(selection.index)
		stored, err := loadLauncherPreferences(path)
		if err != nil || stored.Graphics != selection.id {
			t.Fatalf("expected saved graphics selection %q, got %q, %v", selection.id, stored.Graphics, err)
		}
		want := []string{"LUNARIA_ANGLE_BACKEND=" + selection.backend, "LUNARIA_ANGLE_ADAPTER=" + selection.adapter}
		if env := graphicsEnvironment(stored.Graphics); !slices.Equal(env, want) {
			t.Fatalf("graphics environment %v, want %v", env, want)
		}
	}
}
