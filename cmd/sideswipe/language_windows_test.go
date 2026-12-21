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
	prefs.WelcomeAcknowledged = true
	showSettings(window, path, prefs, launcher{runtime: t.TempDir()}, nil)
	form := settingsForm(window.Content())
	if form == nil {
		t.Fatal("launcher form is missing")
	}
	var languageItem *widget.FormItem
	for _, item := range form.Items {
		if item.Text == "Language" {
			languageItem = item
			break
		}
	}
	if languageItem == nil {
		t.Fatal("language control is missing")
	}
	selector := languageItem.Widget.(*widget.Select)
	if selector.Selected != "English" {
		t.Fatalf("expected English by default, got %q", selector.Selected)
	}
	test.Tap(selector)
	menu := window.Canvas().Focused().(*widget.PopUpMenu)
	menu.TypedKey(&fyne.KeyEvent{Name: fyne.KeyDown})
	menu.TypedKey(&fyne.KeyEvent{Name: fyne.KeyDown})
	menu.TypedKey(&fyne.KeyEvent{Name: fyne.KeyReturn})
	stored, err := loadLauncherPreferences(path)
	if err != nil || stored.Language != spanish || selector.Selected != "Español" || languageItem.Text != "Idioma" {
		t.Fatalf("Spanish selection was not applied and saved: %q / %q / %q, %v", stored.Language, selector.Selected, languageItem.Text, err)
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
