package main

import "testing"

func TestNormalizeGamepadSources(t *testing.T) {
	for _, test := range []struct {
		input, want string
		invalid     bool
	}{
		{input: "  "},
		{input: "y, rt ", want: "Y,RT"},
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
