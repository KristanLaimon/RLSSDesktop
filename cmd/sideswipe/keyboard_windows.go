package main

import (
	"fmt"
	"strconv"
	"strings"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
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
}

func showKeyboardMapping(window fyne.Window, language launcherLanguage, saved string, saveMapping func(string) error) {
	text := language.text
	fields := make([]*widget.FormItem, len(keyboardActions))
	entries := make([]*widget.Entry, len(keyboardActions))
	bindings := strings.Split(saved, ";")
	for i, action := range keyboardActions {
		entry := widget.NewEntry()
		entry.SetPlaceHolder(action.defaults)
		if len(bindings) == len(keyboardActions) {
			entry.SetText(bindings[i])
		}
		entries[i] = entry
		fields[i] = widget.NewFormItem(text(action.en, action.es), entry)
	}
	instructions := widget.NewLabel(text(
		"Enter key names such as Space, LeftShift, or Up. Separate alternatives with commas. Leave a field empty to use its default. Changes apply the next time you start the game.",
		"Escribe nombres de teclas como Space, LeftShift o Up. Separa las alternativas con comas. Deja un campo vacío para usar su valor predeterminado. Los cambios se aplican al iniciar el juego.",
	))
	instructions.Wrapping = fyne.TextWrapWord
	feedback := widget.NewLabel("")
	feedback.Wrapping = fyne.TextWrapWord
	feedback.Hide()
	form := widget.NewForm(fields...)
	content := container.NewBorder(instructions, feedback, nil, nil, container.NewVScroll(form))
	editor := dialog.NewCustomWithoutButtons(text("Configure keyboard", "Configurar teclado"), content, window)
	save := widget.NewButton(text("Save", "Guardar"), func() {
		bindings := make([]string, len(entries))
		for i, entry := range entries {
			bindings[i] = strings.TrimSpace(entry.Text)
		}
		mapping := strings.Join(bindings, ";")
		if strings.Trim(mapping, ";") == "" {
			mapping = ""
		}
		_, err := keyboardMappingCodes(mapping, language)
		if err == nil {
			err = saveMapping(mapping)
		}
		if err != nil {
			feedback.SetText(err.Error())
			feedback.Show()
			return
		}
		editor.Hide()
	})
	save.Importance = widget.HighImportance
	editor.SetButtons([]fyne.CanvasObject{
		widget.NewButton(text("Reset", "Restablecer"), func() {
			for _, entry := range entries {
				entry.SetText("")
			}
			feedback.Hide()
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
	bindings := strings.Split(mapping, ";")
	if len(bindings) != len(keyboardActions) {
		return "", fmt.Errorf("%s", language.text("Invalid keyboard configuration. Open Configure keyboard to reset it.",
			"Configuración de teclado inválida. Abre Configurar teclado para restablecerla."))
	}
	for i, action := range keyboardActions {
		if strings.TrimSpace(bindings[i]) == "" {
			bindings[i] = action.defaults
		}
		keys := strings.Split(bindings[i], ",")
		for j, source := range keys {
			key := keyboardGLFWKey(source)
			if key == glfw.KeyUnknown {
				return "", fmt.Errorf(language.text("%s: invalid key %q", "%s: tecla inválida %q"), language.text(action.en, action.es), source)
			}
			keys[j] = strconv.Itoa(int(key))
		}
		bindings[i] = strings.Join(keys, ",")
	}
	return strings.Join(bindings, ";"), nil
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
