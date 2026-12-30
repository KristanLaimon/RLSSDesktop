package main

import (
	"fmt"
	"os"
	"strings"
)

func writeLiveGamepadSettings(path string, selection gamepadSelection, mapping string) error {
	fields := []string{selection.slot, selection.guid, selection.name, mapping}
	for _, field := range fields {
		if strings.ContainsAny(field, "\r\n") {
			return fmt.Errorf("invalid controller settings")
		}
	}
	data := "RLSSPAD1\n" + strings.Join(fields, "\n") + "\nEND\n"
	if len(data) > 4096 {
		return fmt.Errorf("controller settings are too long")
	}
	return os.WriteFile(path, []byte(data), 0600)
}
