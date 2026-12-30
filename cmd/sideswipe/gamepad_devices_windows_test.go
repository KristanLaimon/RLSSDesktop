package main

import "testing"

func TestWatchGamepadDevicesRegisters(t *testing.T) {
	stop, err := watchGamepadDevices(func() {})
	if err != nil {
		t.Fatal(err)
	}
	stop()
}
