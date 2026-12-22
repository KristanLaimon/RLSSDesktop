package main

import (
	"fmt"
	"strings"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/widget"
)

func showGamepadMapping(window fyne.Window, language launcherLanguage, mapping, selected string, saveMapping func(string) error) {
	text := language.text
	saved := make(map[string]string)
	for _, assignment := range strings.Split(mapping, ";") {
		if output, sources, ok := strings.Cut(assignment, "="); ok {
			saved[output] = sources
		}
	}
	var entries [len(gamepadControls)]*widget.Entry
	for i, control := range gamepadControls {
		entry := widget.NewEntry()
		entry.SetPlaceHolder(control.name)
		entry.SetText(saved[control.name])
		entries[i] = entry
	}

	controller := widget.NewLabelWithStyle(text("Controller · ", "Mando · ")+selected, fyne.TextAlignTrailing, fyne.TextStyle{})
	controller.Wrapping = fyne.TextWrapWord
	instructions := widget.NewLabel(text(
		"Enter the physical buttons that trigger each output (for example, Y, RT). Leave a field blank to keep the original button. Changes apply the next time you start the game.",
		"Escribe los botones físicos que activan cada salida (por ejemplo, Y, RT). Un campo vacío conserva el botón original. Los cambios se aplican al iniciar el juego.",
	))
	instructions.Wrapping = fyne.TextWrapWord
	feedback := widget.NewLabel("")
	feedback.Wrapping = fyne.TextWrapWord
	feedback.Hide()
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
		if parentLayout != nil {
			parentLayout.onResize = nil
		}
		editor.Hide()
	}
	save := widget.NewButton(text("Save", "Guardar"), func() {
		var assignments []string
		for i, entry := range entries {
			sources, err := normalizeGamepadSources(entry.Text, language)
			if err != nil {
				feedback.SetText(gamepadControlLabel(i, language) + " · " + err.Error())
				feedback.Show()
				editor.Content.Refresh()
				window.Canvas().Focus(entry)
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
			for _, entry := range entries {
				entry.SetText("")
			}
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
