package main

import (
	"context"
	"fmt"
	"slices"
	"strings"
)

const (
	graphicsAutomatic = "auto"
	graphicsCPU       = "warp"
)

type graphicsAdapter struct {
	id, name string
}

func (l launcher) graphicsAdapters(ctx context.Context) []graphicsAdapter {
	output, err := l.command(ctx, "--list-graphics-adapters").Output()
	if err != nil {
		return nil
	}
	var adapters []graphicsAdapter
	for _, line := range strings.Split(string(output), "\n") {
		id, name, ok := strings.Cut(strings.TrimSpace(line), "\t")
		if ok && id != "" && name != "" {
			adapters = append(adapters, graphicsAdapter{id, name})
		}
	}
	return adapters
}

func graphicsLabels(language launcherLanguage, adapters []graphicsAdapter) []string {
	labels := []string{
		language.text("Automatic", "Automático"),
		language.text("CPU only (WARP)", "Solo CPU (WARP)"),
	}
	for _, adapter := range adapters {
		label := adapter.name
		for duplicate := 2; slices.Contains(labels, label); duplicate++ {
			label = fmt.Sprintf("%s (%d)", adapter.name, duplicate)
		}
		labels = append(labels, label)
	}
	return labels
}

func graphicsEnvironment(selection string) []string {
	backend, adapter := selection, ""
	if selection != graphicsAutomatic && selection != graphicsCPU {
		backend, adapter = "d3d11", selection
	}
	return []string{"LUNARIA_ANGLE_BACKEND=" + backend, "LUNARIA_ANGLE_ADAPTER=" + adapter}
}
