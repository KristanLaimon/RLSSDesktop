package main

import (
	"fmt"
	"strconv"
	"strings"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
	"github.com/go-gl/glfw/v3.3/glfw"
)

// Keep the action order in sync with Lunaria's LunaKeyboardGamepad.
var keyboardActions = [...]struct {
	en, es, defaults string
}{
	{"Boost", "Turbo", "J"},
	{"Jump", "Salto", "Space"},
	{"Boost + Jump", "Turbo + salto", "K"},
	{"Up", "Arriba", "W, Up"},
	{"Down", "Abajo", "S, Down"},
	{"Left", "Izquierda", "A, Left"},
	{"Right", "Derecha", "D, Right"},
	{"Half turn (LT)", "Media vuelta (LT)", "L"},
}

func showKeyboardMapping(window fyne.Window, language launcherLanguage, saved string, saveMapping func(string) error) {
	text := language.text
	fields := make([]*widget.FormItem, len(keyboardActions))
	entries := make([]*widget.Entry, len(keyboardActions))
	bindings := splitKeyboardMapping(saved)
	for i, action := range keyboardActions {
		entry := widget.NewEntry()
		entry.AlwaysShowValidationError = true
		if len(bindings) == len(keyboardActions) {
			entry.SetText(bindings[i])
		}
		entries[i] = entry
		fields[i] = widget.NewFormItem(text(action.en, action.es), entry)
	}
	instructions := widget.NewLabel(text(
		"Separate alternative keys with commas. Empty fields use any default keys still available. Changes apply the next time you start the game.",
		"Separa las teclas alternativas con comas. Los campos vacíos usan las teclas predeterminadas que sigan disponibles. Los cambios se aplican al iniciar el juego.",
	))
	instructions.Wrapping = fyne.TextWrapWord
	message := &widget.TextSegment{Style: widget.RichTextStyle{ColorName: theme.ColorNameError}}
	feedback := widget.NewRichText(message)
	feedback.Wrapping = fyne.TextWrapWord
	feedback.Hide()
	form := widget.NewForm(fields...)
	content := container.NewBorder(instructions, feedback, nil, nil, container.NewVScroll(form))
	showError := func(err error) {
		if err == nil {
			feedback.Hide()
		} else {
			message.Text = err.Error()
			feedback.Show()
			feedback.Refresh()
		}
		content.Refresh()
	}
	editor := dialog.NewCustomWithoutButtons(text("Configure keyboard", "Configurar teclado"), content, window)
	entryBindings := func() []string {
		bindings := make([]string, len(entries))
		for i, entry := range entries {
			bindings[i] = strings.TrimSpace(entry.Text)
		}
		return bindings
	}
	save := widget.NewButton(text("Save", "Guardar"), func() {
		mapping := strings.Join(entryBindings(), ";")
		if strings.Trim(mapping, ";") == "" {
			mapping = ""
		}
		_, err := keyboardMappingCodes(mapping, language)
		if err == nil {
			err = saveMapping(mapping)
		}
		if err != nil {
			showError(err)
			return
		}
		editor.Hide()
	})
	save.Importance = widget.HighImportance
	update := func() {
		var firstError error
		for i, binding := range resolveKeyboardBindings(entryBindings(), language) {
			entries[i].SetPlaceHolder(binding.placeholder)
			entries[i].SetValidationError(binding.err)
			if firstError == nil {
				firstError = binding.err
			}
		}
		showError(firstError)
		if firstError != nil {
			save.Disable()
		} else {
			save.Enable()
		}
	}
	for _, entry := range entries {
		entry.OnChanged = func(string) { update() }
	}
	update()
	editor.SetButtons([]fyne.CanvasObject{
		widget.NewButton(text("Reset", "Restablecer"), func() {
			for _, entry := range entries {
				entry.SetText("")
			}
			update()
		}),
		widget.NewButton(text("Cancel", "Cancelar"), editor.Hide),
		save,
	})
	size := window.Canvas().Size()
	editor.Resize(fyne.NewSize(min(540, .9*size.Width), min(495, .9*size.Height)))
	editor.Show()
}

func keyboardMappingCodes(mapping string, language launcherLanguage) (string, error) {
	if mapping == "" {
		return "", nil
	}
	bindings := splitKeyboardMapping(mapping)
	if len(bindings) != len(keyboardActions) {
		return "", fmt.Errorf("%s", language.text("Invalid keyboard configuration. Open Configure keyboard to reset it.",
			"Configuración de teclado inválida. Abre Configurar teclado para restablecerla."))
	}
	for i, binding := range resolveKeyboardBindings(bindings, language) {
		if binding.err != nil {
			return "", binding.err
		}
		bindings[i] = strings.Join(binding.codes, ",")
	}
	return strings.Join(bindings, ";"), nil
}

func splitKeyboardMapping(mapping string) []string {
	bindings := strings.Split(mapping, ";")
	// Older preferences have no field for the left trigger.
	if len(bindings) == len(keyboardActions)-1 {
		bindings = append(bindings, "")
	}
	return bindings
}

type keyboardBinding struct {
	codes       []string
	placeholder string
	err         error
}

func resolveKeyboardBindings(bindings []string, language launcherLanguage) [len(keyboardActions)]keyboardBinding {
	text := language.text
	var resolved [len(keyboardActions)]keyboardBinding
	claimed := make(map[glfw.Key]int)
	for i, binding := range bindings {
		if strings.TrimSpace(binding) == "" {
			continue
		}
		for _, source := range strings.Split(binding, ",") {
			key := keyboardGLFWKey(source)
			if key == glfw.KeyUnknown {
				action := keyboardActions[i]
				resolved[i].err = fmt.Errorf(text("%s: invalid key %q", "%s: tecla inválida %q"), text(action.en, action.es), source)
				continue
			}
			if previous, exists := claimed[key]; exists {
				if previous != i {
					first, second := keyboardActions[previous], keyboardActions[i]
					err := fmt.Errorf(text("%s is assigned to both %s and %s.", "%s está asignada a %s y %s."),
						strings.TrimSpace(source), text(first.en, first.es), text(second.en, second.es))
					resolved[previous].err = err
					resolved[i].err = err
				}
				continue
			}
			claimed[key] = i
			resolved[i].codes = append(resolved[i].codes, strconv.Itoa(int(key)))
		}
	}
	for i, action := range keyboardActions {
		var defaults []string
		for _, source := range strings.Split(action.defaults, ", ") {
			key := keyboardGLFWKey(source)
			if _, taken := claimed[key]; taken {
				continue
			}
			defaults = append(defaults, source)
			if strings.TrimSpace(bindings[i]) == "" {
				resolved[i].codes = append(resolved[i].codes, strconv.Itoa(int(key)))
			}
		}
		resolved[i].placeholder = strings.Join(defaults, ", ")
		if resolved[i].placeholder == "" {
			resolved[i].placeholder = text("Unassigned", "Sin asignar")
		}
	}
	return resolved
}

var keyboardNamedKeys = map[string]glfw.Key{
	"SPACE": glfw.KeySpace, "UP": glfw.KeyUp, "DOWN": glfw.KeyDown, "LEFT": glfw.KeyLeft, "RIGHT": glfw.KeyRight,
	"SHIFT": glfw.KeyLeftShift, "LEFTSHIFT": glfw.KeyLeftShift, "RIGHTSHIFT": glfw.KeyRightShift,
	"CTRL": glfw.KeyLeftControl, "LEFTCTRL": glfw.KeyLeftControl, "RIGHTCTRL": glfw.KeyRightControl,
	"ALT": glfw.KeyLeftAlt, "LEFTALT": glfw.KeyLeftAlt, "RIGHTALT": glfw.KeyRightAlt,
	"ENTER": glfw.KeyEnter, "TAB": glfw.KeyTab, "BACKSPACE": glfw.KeyBackspace, "DELETE": glfw.KeyDelete,
	"INSERT": glfw.KeyInsert, "HOME": glfw.KeyHome, "END": glfw.KeyEnd, "PAGEUP": glfw.KeyPageUp, "PAGEDOWN": glfw.KeyPageDown,
	"COMMA": glfw.KeyComma, "SEMICOLON": glfw.KeySemicolon, ".": glfw.KeyPeriod, "/": glfw.KeySlash, "\\": glfw.KeyBackslash,
	"'": glfw.KeyApostrophe, "-": glfw.KeyMinus, "=": glfw.KeyEqual, "[": glfw.KeyLeftBracket, "]": glfw.KeyRightBracket, "`": glfw.KeyGraveAccent,
}

func keyboardGLFWKey(source string) glfw.Key {
	name := strings.ToUpper(strings.ReplaceAll(strings.TrimSpace(source), " ", ""))
	if len(name) == 1 && (name[0] >= 'A' && name[0] <= 'Z' || name[0] >= '0' && name[0] <= '9') {
		return glfw.Key(name[0])
	}
	if len(name) == 4 && strings.HasPrefix(name, "NUM") && name[3] >= '0' && name[3] <= '9' {
		return glfw.KeyKP0 + glfw.Key(name[3]-'0')
	}
	if key, ok := keyboardNamedKeys[name]; ok {
		return key
	}
	return glfw.KeyUnknown
}
