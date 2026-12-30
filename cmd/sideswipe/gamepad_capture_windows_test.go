package main

import (
	"context"
	"os"
	"path/filepath"
	"runtime"
	"strconv"
	"testing"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
)

func TestCaptureVirtualGamepad(t *testing.T) {
	runtimePath, err := filepath.Abs("../../.cache/dev-runtime")
	if err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(filepath.Join(runtimePath, "SDL3.dll")); os.IsNotExist(err) {
		t.Skip("local SDL runtime is not built")
	}
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	dll, err := windows.LoadDLL(filepath.Join(runtimePath, "SDL3.dll"))
	if err != nil {
		t.Fatal(err)
	}
	defer dll.Release()
	call := func(name string, args ...uintptr) uintptr {
		proc, err := dll.FindProc(name)
		if err != nil {
			t.Fatal(err)
		}
		value, _, _ := proc.Call(args...)
		return value
	}
	call("SDL_SetMainReady")
	if call("SDL_InitSubSystem", 0x2000) == 0 {
		t.Fatal("could not initialize SDL")
	}
	defer call("SDL_QuitSubSystem", 0x2000)
	// Matches SDL_VirtualJoystickDesc in SDL3; version is the structure size.
	type virtualGamepad struct {
		version                                                            uint32
		kind, padding, vendor, product, axes, buttons, balls, hats         uint16
		touchpads, sensors, padding2a, padding2b                           uint16
		buttonMask, axisMask                                               uint32
		name, touchpad, sensor, userdata, update, player, rumble, triggers uintptr
		led, effect, sensorsEnabled, cleanup                               uintptr
	}
	name, _ := windows.BytePtrFromString("RLSS virtual capture test")
	desc := virtualGamepad{version: uint32(unsafe.Sizeof(virtualGamepad{})), kind: 1, axes: 6, buttons: 15, name: uintptr(unsafe.Pointer(name))}
	id := call("SDL_AttachVirtualJoystick", uintptr(unsafe.Pointer(&desc)))
	runtime.KeepAlive(name)
	if id == 0 {
		t.Fatal("could not attach virtual controller")
	}
	defer call("SDL_DetachVirtualJoystick", id)
	joystick := call("SDL_OpenJoystick", id)
	if joystick == 0 {
		t.Fatal("could not open virtual controller")
	}
	defer call("SDL_CloseJoystick", joystick)
	var count int32
	ids := call("SDL_GetJoysticks", uintptr(unsafe.Pointer(&count)))
	if ids == 0 {
		t.Fatal("could not list controllers")
	}
	defer call("SDL_free", ids)
	slot := -1
	for i := 0; i < int(count); i++ {
		var candidate uint32
		if err := windows.ReadProcessMemory(windows.CurrentProcess(), ids+uintptr(i)*4, (*byte)(unsafe.Pointer(&candidate)), 4, nil); err != nil {
			t.Fatal(err)
		}
		if uintptr(candidate) == id {
			slot = i
			break
		}
	}
	if slot < 0 {
		t.Fatal("virtual controller is missing")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	type result struct {
		name string
		err  error
	}
	results := make(chan result, 1)
	go func() {
		name, err := (launcher{runtime: runtimePath}).captureGamepad(ctx, gamepadSelection{slot: strconv.Itoa(slot), name: "RLSS virtual capture test"})
		results <- result{name, err}
	}()
	for {
		select {
		case got := <-results:
			if got.err != nil || got.name != "A" {
				t.Fatalf("captured %q: %v", got.name, got.err)
			}
			return
		case <-ctx.Done():
			t.Fatal("timed out waiting for controller capture")
		case <-time.After(80 * time.Millisecond):
			if call("SDL_SetJoystickVirtualButton", joystick, 0, 1) == 0 {
				t.Fatal("could not press virtual button")
			}
			time.Sleep(40 * time.Millisecond)
			call("SDL_SetJoystickVirtualButton", joystick, 0, 0)
		}
	}
}
