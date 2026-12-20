package main

import "testing"

func TestControllerArtwork(t *testing.T) {
	for _, device := range []struct{ name, asset string }{
		{"", "disconnected-controller.png"},
		{"PS4 Controller", "playstation-controller.png"},
		{"Sony DualSense Edge", "playstation-controller.png"},
		{"Xbox 360 Controller", "xbox-controller.png"},
		{"8BitDo Pro 2", "generic-controller.png"},
		{"Wireless Controller", "generic-controller.png"},
	} {
		if got := controllerArtwork(device.name); got != device.asset {
			t.Errorf("controllerArtwork(%q) = %q, want %q", device.name, got, device.asset)
		}
	}
}
