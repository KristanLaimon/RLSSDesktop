package main

import (
	"context"
	"testing"
	"time"

	"fyne.io/fyne/v2"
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

func TestGamepadCaptureAndReset(t *testing.T) {
	application := test.NewTempApp(t)
	window := application.NewWindow("RLSSDesk")
	window.Resize(fyne.NewSize(890, 605))
	defer window.Close()
	captured := make(chan string, 1)
	canceled := make(chan struct{}, 1)
	capture := func(ctx context.Context, selection gamepadSelection) (string, error) {
		select {
		case name := <-captured:
			return name, nil
		case <-ctx.Done():
			canceled <- struct{}{}
			return "", ctx.Err()
		}
	}
	stored := ""
	selectedPad := func() gamepadSelection { return gamepadSelection{slot: "0"} }
	showGamepadMapping(window, english, "LEFT_SHOULDER=RIGHT_SHOULDER;RIGHT_SHOULDER=LEFT_SHOULDER", "Test", selectedPad, capture, func(mapping string) error { stored = mapping; return nil })
	editor := window.Canvas().Overlays().Top().(*widget.PopUp)
	button := keyboardDialogButton(editor.Content, "RB")
	if button == nil {
		t.Fatal("saved binding missing")
	}
	test.Tap(button)
	if window.Canvas().Overlays().Top() == editor {
		t.Fatal("capture prompt missing")
	}
	window.Canvas().OnTypedKey()(&fyne.KeyEvent{Name: fyne.KeyEscape})
	select {
	case <-canceled:
	case <-time.After(time.Second):
		t.Fatal("capture was not canceled")
	}
	if button.Text != "RB" {
		t.Fatal("cancel changed the binding")
	}
	test.Tap(button)
	window.Canvas().OnTypedKey()(&fyne.KeyEvent{Name: fyne.KeyBackspace})
	select {
	case <-canceled:
	case <-time.After(time.Second):
		t.Fatal("Backspace did not cancel capture")
	}
	test.Tap(button)
	captured <- "Y"
	deadline := time.Now().Add(time.Second)
	for button.Text != "Y" && time.Now().Before(deadline) {
		time.Sleep(time.Millisecond)
	}
	if button.Text != "Y" {
		t.Fatal("captured button was not assigned")
	}
	test.Tap(keyboardDialogButton(editor.Content, "Save"))
	if stored != "LEFT_SHOULDER=Y;RIGHT_SHOULDER=LEFT_SHOULDER" {
		t.Fatalf("saved mapping = %q", stored)
	}
	showGamepadMapping(window, english, stored, "Test", selectedPad, capture, func(mapping string) error { stored = mapping; return nil })
	editor = window.Canvas().Overlays().Top().(*widget.PopUp)
	test.Tap(keyboardDialogButton(editor.Content, "Reset"))
	test.Tap(keyboardDialogButton(editor.Content, "Save"))
	if stored != "" {
		t.Fatalf("reset mapping = %q", stored)
	}
}

func TestNewlyPressedGamepadControl(t *testing.T) {
	var previous, current [len(captureControls)]bool
	current[0] = true
	if got := newlyPressedGamepadControl(previous, current); got != "A" {
		t.Fatalf("pressed = %q", got)
	}
	if got := newlyPressedGamepadControl(current, current); got != "" {
		t.Fatalf("held = %q", got)
	}
	current[0], current[15] = false, true
	if got := newlyPressedGamepadControl(previous, current); got != "LT" {
		t.Fatalf("trigger = %q", got)
	}
}
