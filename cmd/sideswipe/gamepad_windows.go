package main

import (
	"context"
	"fmt"
	"strings"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/widget"
)

func showGamepadMapping(window fyne.Window, language launcherLanguage, mapping, selected string, selectedPad func() gamepadSelection, capture func(context.Context, gamepadSelection) (string, error), saveMapping func(string) error) {
	text := language.text
	saved := make(map[string]string)
	for _, assignment := range strings.Split(mapping, ";") {
		if output, sources, ok := strings.Cut(assignment, "="); ok {
			saved[output] = sources
		}
	}
	var bindings [len(gamepadControls)]string
	var entries [len(gamepadControls)]*widget.Button
	var cancelCapture context.CancelFunc
	for i, control := range gamepadControls {
		bindings[i] = saved[control.name]
		entries[i] = widget.NewButton("", nil)
	}
	updateEntries := func() {
		for i, entry := range entries {
			label := bindings[i]
			if label == "" {
				label = text("Default", "Predeterminado")
			} else {
				names := strings.Split(label, ",")
				for j, name := range names {
					for k, control := range gamepadControls {
						if name == control.name {
							names[j] = gamepadControlLabel(k, language)
							break
						}
					}
				}
				label = strings.Join(names, ", ")
			}
			entry.SetText(label)
		}
	}
	updateEntries()

	controller := widget.NewLabelWithStyle(text("Controller · ", "Mando · ")+selected, fyne.TextAlignTrailing, fyne.TextStyle{})
	controller.Wrapping = fyne.TextWrapWord
	instructions := widget.NewLabel(text(
		"Click a control, then press a controller button to assign it. Saved changes apply while the game is running.",
		"Haz clic en un control y pulsa un botón del mando para asignarlo. Los cambios guardados se aplican mientras el juego está abierto.",
	))
	instructions.Wrapping = fyne.TextWrapWord
	feedback := widget.NewLabel("")
	feedback.Wrapping = fyne.TextWrapWord
	feedback.Hide()
	for i, entry := range entries {
		index := i
		entry.OnTapped = func() {
			selection := selectedPad()
			if selection.slot == "" {
				feedback.SetText(text("Connect and select a compatible controller first.", "Conecta y selecciona primero un mando compatible."))
				feedback.Show()
				return
			}
			ctx, cancel := context.WithCancel(context.Background())
			cancelCapture = cancel
			message := widget.NewLabel(fmt.Sprintf(text("Press any button to map to %s", "Pulsa cualquier botón para asignarlo a %s"), gamepadControlLabel(index, language)))
			message.Wrapping = fyne.TextWrapWord
			prompt := widget.NewLabel(text("Or press Esc / Backspace to cancel", "O pulsa Esc / Retroceso para cancelar"))
			var popup *widget.PopUp
			previousKeyHandler := window.Canvas().OnTypedKey()
			closePrompt := func() {
				cancel()
				cancelCapture = nil
				window.Canvas().SetOnTypedKey(previousKeyHandler)
				popup.Hide()
			}
			popup = widget.NewModalPopUp(container.NewPadded(container.NewVBox(message, prompt,
				widget.NewButton(text("Cancel", "Cancelar"), closePrompt))), window.Canvas())
			window.Canvas().SetOnTypedKey(func(event *fyne.KeyEvent) {
				if event.Name == fyne.KeyEscape || event.Name == fyne.KeyBackspace {
					closePrompt()
				}
			})
			popup.Show()
			window.Canvas().Unfocus()
			go func() {
				name, err := capture(ctx, selection)
				fyne.Do(func() {
					if ctx.Err() != nil {
						return
					}
					closePrompt()
					if err != nil {
						feedback.SetText(text("Could not read the controller. Check that it is connected.", "No se pudo leer el mando. Comprueba que esté conectado."))
						feedback.Show()
						return
					}
					bindings[index] = name
					updateEntries()
					feedback.Hide()
				})
			}()
		}
	}
	diagram := container.NewScroll(newGamepadDiagram(entries, language))
	compactDiagram := container.NewThemeOverride(diagram, launcherSizedTheme{
		Theme: fyne.CurrentApp().Settings().Theme(), textSize: 15, innerPadding: 5,
	})
	heading := container.NewBorder(nil, nil, launcherHeading(text("Configure buttons", "Configurar botones"), 24), nil, controller)
	header := container.NewVBox(heading, instructions)
	var editor *widget.PopUp
	var parentLayout *launcherLayout
	if content, ok := window.Content().(*fyne.Container); ok {
		parentLayout, _ = content.Layout.(*launcherLayout)
	}
	closeEditor := func() {
		if cancelCapture != nil {
			cancelCapture()
		}
		if parentLayout != nil {
			parentLayout.onResize = nil
		}
		editor.Hide()
	}
	save := widget.NewButton(text("Save", "Guardar"), func() {
		var assignments []string
		for i, binding := range bindings {
			sources, err := normalizeGamepadSources(binding, language)
			if err != nil {
				feedback.SetText(gamepadControlLabel(i, language) + " · " + err.Error())
				feedback.Show()
				editor.Content.Refresh()
				return
			}
			if sources != "" {
				assignments = append(assignments, gamepadControls[i].name+"="+sources)
			}
		}
		if err := saveMapping(strings.Join(assignments, ";")); err != nil {
			feedback.SetText(err.Error())
			feedback.Show()
			editor.Content.Refresh()
			return
		}
		closeEditor()
	})
	save.Importance = widget.HighImportance
	footer := container.NewHBox(
		layout.NewSpacer(),
		widget.NewButton(text("Reset", "Restablecer"), func() {
			bindings = [len(gamepadControls)]string{}
			updateEntries()
			feedback.Hide()
			editor.Content.Refresh()
		}),
		widget.NewButton(text("Cancel", "Cancelar"), closeEditor),
		save,
	)
	body := container.NewBorder(header, container.NewVBox(feedback, footer), nil, nil, compactDiagram)
	editor = widget.NewModalPopUp(container.NewPadded(body), window.Canvas())
	var lastSize fyne.Size
	resize := func(parentSize fyne.Size) {
		if lastSize != parentSize {
			lastSize = parentSize
			editor.Resize(fyne.NewSize(.95*parentSize.Width, .95*parentSize.Height))
		}
	}
	resize(window.Canvas().Size())
	editor.Show()
	if parentLayout != nil {
		parentLayout.onResize = resize
	}
}

func normalizeGamepadSources(value string, language launcherLanguage) (string, error) {
	if strings.TrimSpace(value) == "" {
		return "", nil
	}
	sources := strings.Split(value, ",")
	for i, source := range sources {
		name := strings.TrimSpace(source)
		sources[i] = ""
		for index, control := range gamepadControls {
			if strings.EqualFold(name, control.name) || strings.EqualFold(name, gamepadControlLabel(index, language)) {
				sources[i] = control.name
				break
			}
		}
		if sources[i] == "" {
			return "", fmt.Errorf(language.text("invalid physical button %q", "botón físico inválido %q"), source)
		}
	}
	return strings.Join(sources, ","), nil
}
