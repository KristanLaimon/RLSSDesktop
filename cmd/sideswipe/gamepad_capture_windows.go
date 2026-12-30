package main

import (
	"context"
	"errors"
	"path/filepath"
	"runtime"
	"strconv"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
)

// SDL's gamepad button order, followed by its two trigger axes.
var captureControls = [...]string{"A", "B", "X", "Y", "BACK", "", "START", "LEFT_THUMB", "RIGHT_THUMB", "LEFT_SHOULDER", "RIGHT_SHOULDER", "DPAD_UP", "DPAD_DOWN", "DPAD_LEFT", "DPAD_RIGHT", "LT", "RT"}

var gamepadCaptureLock = make(chan struct{}, 1)

func (l launcher) captureGamepad(ctx context.Context, selection gamepadSelection) (string, error) {
	select {
	case gamepadCaptureLock <- struct{}{}:
		defer func() { <-gamepadCaptureLock }()
	case <-ctx.Done():
		return "", ctx.Err()
	}
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	dll, err := windows.LoadDLL(filepath.Join(l.runtime, "SDL3.dll"))
	if err != nil {
		return "", err
	}
	defer dll.Release()
	functions := map[string]*windows.Proc{}
	for _, name := range []string{"SDL_SetMainReady", "SDL_SetHintWithPriority", "SDL_InitSubSystem", "SDL_QuitSubSystem", "SDL_GetJoysticks", "SDL_GetJoystickNameForID", "SDL_free", "SDL_IsGamepad", "SDL_OpenGamepad", "SDL_CloseGamepad", "SDL_GetGamepadJoystick", "SDL_OpenJoystick", "SDL_CloseJoystick", "SDL_JoystickConnected", "SDL_UpdateJoysticks", "SDL_GetGamepadButton", "SDL_GetGamepadAxis", "SDL_GetNumJoystickAxes", "SDL_GetNumJoystickButtons", "SDL_GetNumJoystickHats", "SDL_GetJoystickButton", "SDL_GetJoystickAxis", "SDL_GetJoystickHat"} {
		functions[name], err = dll.FindProc(name)
		if err != nil {
			return "", err
		}
	}
	call := func(name string, args ...uintptr) uintptr {
		result, _, _ := functions[name].Call(args...)
		return result
	}
	hint, _ := windows.BytePtrFromString("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS")
	value, _ := windows.BytePtrFromString("1")
	call("SDL_SetMainReady")
	call("SDL_SetHintWithPriority", uintptr(unsafe.Pointer(hint)), uintptr(unsafe.Pointer(value)), 2)
	const gamepadSubsystem = 0x2000
	if call("SDL_InitSubSystem", gamepadSubsystem) == 0 {
		return "", errors.New("SDL could not initialize controllers")
	}
	defer call("SDL_QuitSubSystem", gamepadSubsystem)
	slot, err := strconv.Atoi(selection.slot)
	if err != nil || slot < 0 {
		return "", errors.New("no controller selected")
	}
	var count int32
	ids := call("SDL_GetJoysticks", uintptr(unsafe.Pointer(&count)))
	if ids == 0 {
		return "", errors.New("controller disconnected")
	}
	defer call("SDL_free", ids)
	if slot >= int(count) {
		return "", errors.New("controller disconnected")
	}
	var id uint32
	if err := windows.ReadProcessMemory(windows.CurrentProcess(), ids+uintptr(slot)*4, (*byte)(unsafe.Pointer(&id)), 4, nil); err != nil {
		return "", err
	}
	name := call("SDL_GetJoystickNameForID", uintptr(id))
	nameBytes := make([]byte, len(selection.name)+1)
	if name == 0 || windows.ReadProcessMemory(windows.CurrentProcess(), name, &nameBytes[0], uintptr(len(nameBytes)), nil) != nil || string(nameBytes[:len(nameBytes)-1]) != selection.name || nameBytes[len(nameBytes)-1] != 0 {
		return "", errors.New("selected controller changed")
	}
	var gamepad, joystick uintptr
	if call("SDL_IsGamepad", uintptr(id)) != 0 {
		gamepad = call("SDL_OpenGamepad", uintptr(id))
		if gamepad != 0 {
			defer call("SDL_CloseGamepad", gamepad)
			joystick = call("SDL_GetGamepadJoystick", gamepad)
		}
	} else {
		joystick = call("SDL_OpenJoystick", uintptr(id))
		if joystick != 0 {
			defer call("SDL_CloseJoystick", joystick)
		}
	}
	if joystick == 0 {
		return "", errors.New("could not open controller")
	}
	read := func() ([len(captureControls)]bool, error) {
		var pressed [len(captureControls)]bool
		call("SDL_UpdateJoysticks")
		if call("SDL_JoystickConnected", joystick) == 0 {
			return pressed, errors.New("controller disconnected")
		}
		if gamepad != 0 {
			for i := 0; i < 15; i++ {
				pressed[i] = call("SDL_GetGamepadButton", gamepad, uintptr(i)) != 0
			}
			for i := 0; i < 2; i++ {
				pressed[15+i] = int16(call("SDL_GetGamepadAxis", gamepad, uintptr(4+i))) >= 9830
			}
			return pressed, nil
		}
		axes, buttons, hats := int(call("SDL_GetNumJoystickAxes", joystick)), int(call("SDL_GetNumJoystickButtons", joystick)), int(call("SDL_GetNumJoystickHats", joystick))
		if axes < 4 || axes > 6 || buttons < 10 || hats != 1 {
			return pressed, errors.New("controller is not compatible")
		}
		physical := func(index int) bool { return call("SDL_GetJoystickButton", joystick, uintptr(index)) != 0 }
		for i, index := range []int{0, 1, 2, 3, -1, -1, -1, -1, -1, 4, 5} {
			if index >= 0 {
				pressed[i] = physical(index)
			}
		}
		back := 6
		if buttons >= 12 {
			back = 8
			pressed[15], pressed[16] = physical(6), physical(7)
		}
		pressed[4], pressed[6], pressed[7], pressed[8] = physical(back), physical(back+1), physical(back+2), physical(back+3)
		hat := call("SDL_GetJoystickHat", joystick, 0)
		pressed[11], pressed[12], pressed[13], pressed[14] = hat&1 != 0, hat&4 != 0, hat&8 != 0, hat&2 != 0
		axis := func(index int) int16 { return int16(call("SDL_GetJoystickAxis", joystick, uintptr(index))) }
		if buttons < 12 && axes == 5 {
			pressed[15], pressed[16] = axis(2) >= 9830, axis(2) <= -9830
		}
		if buttons < 12 && axes == 6 {
			pressed[15], pressed[16] = axis(4) >= -13107, axis(5) >= -13107
		}
		return pressed, nil
	}
	previous, err := read()
	if err != nil {
		return "", err
	}
	ticker := time.NewTicker(20 * time.Millisecond)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			return "", ctx.Err()
		case <-ticker.C:
			current, err := read()
			if err != nil {
				return "", err
			}
			if name := newlyPressedGamepadControl(previous, current); name != "" {
				return name, nil
			}
			previous = current
		}
	}
}

func newlyPressedGamepadControl(previous, current [len(captureControls)]bool) string {
	for i, name := range captureControls {
		if name != "" && current[i] && !previous[i] {
			return name
		}
	}
	return ""
}
