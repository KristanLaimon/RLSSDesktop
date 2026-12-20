package main

import (
	"fmt"
	"strings"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/widget"
)

const gamepadMappingPreference = "gamepad-mapping"

func showGamepadMapping(window fyne.Window, prefs fyne.Preferences, selected string) {
	saved := make(map[string]string)
	for _, assignment := range strings.Split(prefs.String(gamepadMappingPreference), ";") {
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

	controller := widget.NewLabel("Mando · " + selected)
	controller.Wrapping = fyne.TextWrapWord
	instructions := widget.NewLabel("Escribe los botones físicos que activan cada salida (por ejemplo, Y, RT). Un campo vacío conserva el botón original. Los cambios se aplican al iniciar el juego.")
	instructions.Wrapping = fyne.TextWrapWord
	feedback := widget.NewLabel("")
	feedback.Wrapping = fyne.TextWrapWord
	feedback.Hide()
	diagram := container.NewScroll(newGamepadDiagram(entries))
	editor := dialog.NewCustomWithoutButtons("Configurar botones",
		container.NewBorder(container.NewVBox(controller, instructions), feedback, nil, nil, diagram), window)
	save := widget.NewButton("Guardar", func() {
		var assignments []string
		for i, entry := range entries {
			sources, err := normalizeGamepadSources(entry.Text)
			if err != nil {
				feedback.SetText(gamepadControls[i].label + " · " + err.Error())
				feedback.Show()
				window.Canvas().Focus(entry)
				return
			}
			if sources != "" {
				assignments = append(assignments, gamepadControls[i].name+"="+sources)
			}
		}
		prefs.SetString(gamepadMappingPreference, strings.Join(assignments, ";"))
		editor.Hide()
	})
	save.Importance = widget.HighImportance
	editor.SetButtons([]fyne.CanvasObject{
		widget.NewButton("Restablecer", func() {
			for _, entry := range entries {
				entry.SetText("")
			}
			feedback.Hide()
		}),
		widget.NewButton("Cancelar", editor.Hide),
		save,
	})
	editor.Resize(window.Canvas().Size().Subtract(fyne.NewSize(32, 32)))
	editor.Show()
}

func normalizeGamepadSources(value string) (string, error) {
	if strings.TrimSpace(value) == "" {
		return "", nil
	}
	sources := strings.Split(value, ",")
	for i, source := range sources {
		name := strings.ToUpper(strings.TrimSpace(source))
		found := false
		for _, control := range gamepadControls {
			if name == control.name {
				found = true
				break
			}
		}
		if !found {
			return "", fmt.Errorf("botón físico inválido %q", source)
		}
		sources[i] = name
	}
	return strings.Join(sources, ","), nil
}
