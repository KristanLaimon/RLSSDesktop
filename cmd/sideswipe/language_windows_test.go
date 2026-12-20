package main

import (
	"path/filepath"
	"testing"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/test"
	"fyne.io/fyne/v2/widget"
)

func TestLauncherLanguageSelection(t *testing.T) {
	application := test.NewTempApp(t)
	window := application.NewWindow("RLSSDesk")
	window.Resize(fyne.NewSize(890, 725))
	defer window.Close()
	path := filepath.Join(t.TempDir(), "preferences.json")
	prefs, err := loadLauncherPreferences(path)
	if err != nil {
		t.Fatal(err)
	}
	showSettings(window, path, prefs, launcher{runtime: t.TempDir()})
	form := settingsForm(window.Content())
	if form == nil {
		t.Fatal("launcher form is missing")
	}
	selector := form.Items[0].Widget.(*widget.Select)
	if selector.Selected != "English" || form.Items[0].Text != "Language" {
		t.Fatalf("expected English by default, got %q / %q", selector.Selected, form.Items[0].Text)
	}
	test.Tap(selector)
	menu := window.Canvas().Focused().(*widget.PopUpMenu)
	menu.TypedKey(&fyne.KeyEvent{Name: fyne.KeyDown})
	menu.TypedKey(&fyne.KeyEvent{Name: fyne.KeyDown})
	menu.TypedKey(&fyne.KeyEvent{Name: fyne.KeyReturn})
	stored, err := loadLauncherPreferences(path)
	if err != nil || stored.Language != spanish || selector.Selected != "Español" || form.Items[0].Text != "Idioma" {
		t.Fatalf("Spanish selection was not applied and saved: %q / %q / %q, %v", stored.Language, selector.Selected, form.Items[0].Text, err)
	}
}

func settingsForm(object fyne.CanvasObject) *widget.Form {
	switch widget := object.(type) {
	case *widget.Form:
		return widget
	case *container.Scroll:
		return settingsForm(widget.Content)
	case *fyne.Container:
		for _, child := range widget.Objects {
			if form := settingsForm(child); form != nil {
				return form
			}
		}
	}
	return nil
}
