package main

import (
	"bufio"
	"fmt"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"time"
	"unsafe"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/dialog"
	"fyne.io/fyne/v2/widget"
	"golang.org/x/sys/windows"
	"golang.org/x/sys/windows/registry"
)

const crashLogTailLines = 180

func persistCrashReport(dataDir, sessionLog string, err error, details string) (string, error) {
	logTail, readErr := tailLines(sessionLog, crashLogTailLines)
	importantLines, importantErr := importantLogLines(sessionLog, 80)
	if readErr == nil {
		readErr = importantErr
	}
	if readErr != nil && logTail == "" {
		logTail = "No se pudo leer el registro de la sesión: " + readErr.Error()
	}
	var report strings.Builder
	fmt.Fprintf(&report, "RLSSDesk crash report\nTime: %s\nExit: %v\n\n%s\nImportant recent log lines:\n%s\n\nRecent Lunaria log (%d lines max):\n%s\n",
		time.Now().Format(time.RFC3339), err, details, importantLines, crashLogTailLines, logTail)
	path := filepath.Join(filepath.Dir(dataDir), "crash.log")
	if writeErr := os.WriteFile(path, []byte(report.String()), 0600); writeErr != nil {
		return report.String(), fmt.Errorf("could not write crash report: %w", writeErr)
	}
	return report.String(), readErr
}

func importantLogLines(path string, limit int) (string, error) {
	file, err := os.Open(path)
	if err != nil {
		return "", err
	}
	defer file.Close()
	markers := []string{"[arm_exec] init_host_egl", "[egl] selected graphics adapter", "[egl] fixed render size", "[rlssdesk-performance]", "[fatal]", "Fatal signal ", "[arm64] SIGSEGV", "[egl]"}
	lines := make([]string, 0, limit)
	scanner := bufio.NewScanner(file)
	scanner.Buffer(make([]byte, 64*1024), 1024*1024)
	for scanner.Scan() {
		line := scanner.Text()
		for _, marker := range markers {
			if strings.Contains(line, marker) {
				if len(lines) == limit {
					copy(lines, lines[1:])
					lines = lines[:limit-1]
				}
				lines = append(lines, line)
				break
			}
		}
	}
	return strings.Join(lines, "\n"), scanner.Err()
}

func tailLines(path string, limit int) (string, error) {
	file, err := os.Open(path)
	if err != nil {
		return "", err
	}
	defer file.Close()
	lines := make([]string, 0, limit)
	scanner := bufio.NewScanner(file)
	scanner.Buffer(make([]byte, 64*1024), 1024*1024)
	for scanner.Scan() {
		if len(lines) == limit {
			copy(lines, lines[1:])
			lines = lines[:limit-1]
		}
		lines = append(lines, scanner.Text())
	}
	return strings.Join(lines, "\n"), scanner.Err()
}

func crashDeviceDetails(prefs launcherPreferences, render, window resolution, adapters []graphicsAdapter) string {
	graphics := "Automatic"
	if prefs.Graphics == graphicsCPU {
		graphics = "CPU only (WARP)"
	} else if prefs.Graphics != "" && prefs.Graphics != graphicsAutomatic {
		for _, adapter := range adapters {
			if adapter.id == prefs.Graphics {
				graphics = adapter.name
				break
			}
		}
	}
	if render.width == 0 {
		render.label = "Default"
	}
	if window.width == 0 {
		window.label = "Match render size"
	}
	var gpuNames []string
	for _, adapter := range adapters {
		gpuNames = append(gpuNames, adapter.name)
	}
	if len(gpuNames) == 0 {
		gpuNames = []string{"No DXGI adapter detected"}
	}
	osVersion := windows.RtlGetVersion()
	osName := fmt.Sprintf("Windows %d.%d.%d", osVersion.MajorVersion, osVersion.MinorVersion, osVersion.BuildNumber)
	cpuName := "Unknown"
	if key, err := registry.OpenKey(registry.LOCAL_MACHINE, `HARDWARE\DESCRIPTION\System\CentralProcessor\0`, registry.QUERY_VALUE); err == nil {
		cpuName, _, err = key.GetStringValue("ProcessorNameString")
		_ = key.Close()
		if err != nil {
			cpuName = "Unknown"
		}
	}
	var memory struct {
		Length, MemoryLoad                                 uint32
		TotalPhys, AvailPhys, TotalPageFile, AvailPageFile uint64
		TotalVirtual, AvailVirtual, AvailExtendedVirtual   uint64
	}
	memory.Length = uint32(unsafe.Sizeof(memory))
	if memoryStatus := windows.NewLazySystemDLL("kernel32.dll").NewProc("GlobalMemoryStatusEx"); memoryStatus.Find() == nil {
		_, _, _ = memoryStatus.Call(uintptr(unsafe.Pointer(&memory)))
	}
	return fmt.Sprintf("Device\nOS: %s (%s/%s)\nCPU: %s\nLogical CPUs: %d\nRAM: %.1f GiB\nDetected GPUs: %s\n\nSession settings\nRenderer: %s\nRender size: %s\nWindow size: %s\nFPS target: %d\nPerformance mode: %s\n",
		osName, runtime.GOOS, runtime.GOARCH, cpuName, runtime.NumCPU(), float64(memory.TotalPhys)/(1<<30), strings.Join(gpuNames, ", "), graphics,
		render.label, window.label, prefs.FPS, prefs.Performance)
}

func sessionLogIndicatesCrash(path string) bool {
	tail, err := tailLines(path, crashLogTailLines)
	if err != nil {
		return false
	}
	for _, marker := range []string{"[fatal]", "Fatal signal ", "[arm64] SIGSEGV", "panic:"} {
		if strings.Contains(tail, marker) {
			return true
		}
	}
	return false
}

func showCrashReport(window fyne.Window, language launcherLanguage, report string) {
	text := func(en, es string) string { return language.text(en, es) }
	entry := widget.NewMultiLineEntry()
	entry.SetText(report)
	entry.SetMinRowsVisible(22)
	entry.Wrapping = fyne.TextWrapOff
	copyButton := widget.NewButton(text("Copy report", "Copiar reporte"), func() {
		window.Clipboard().SetContent(report)
	})
	closeButton := widget.NewButton(text("Close", "Cerrar"), nil)
	content := container.NewBorder(nil, container.NewHBox(copyButton, closeButton), nil, nil, entry)
	crash := dialog.NewCustom(text("Crash report", "Reporte del cierre"), text("Close", "Cerrar"), content, window)
	closeButton.OnTapped = crash.Hide
	crash.Resize(fyne.NewSize(800, 620))
	crash.Show()
}
