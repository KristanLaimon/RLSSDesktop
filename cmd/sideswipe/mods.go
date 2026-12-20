package main

import (
	"bufio"
	"context"
	"errors"
	"fmt"
	"io"
	"log"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"

	lua "github.com/yuin/gopher-lua"
)

const (
	renderStatsEvent  = "render.stats"
	renderStatsMarker = "[rlssdesk-render-v1] "
	luaCallTimeout    = 250 * time.Millisecond
)

type luaMod struct {
	name      string
	state     *lua.LState
	callbacks []*lua.LFunction
}

type renderStats struct {
	samples, totalNs, p95Ns, maxNs uint64
}

func listLuaMods(dir string) ([]string, error) {
	entries, err := os.ReadDir(dir)
	if errors.Is(err, os.ErrNotExist) {
		return nil, nil
	}
	if err != nil {
		return nil, fmt.Errorf("No se pudo leer la carpeta de mods: %w", err)
	}
	var paths []string
	for _, entry := range entries {
		if entry.Type().IsRegular() && strings.EqualFold(filepath.Ext(entry.Name()), ".lua") {
			paths = append(paths, filepath.Join(dir, entry.Name()))
		}
	}
	return paths, nil
}

func runLuaMods(paths []string, gameLog string, gameDone <-chan struct{}) error {
	input, err := os.Open(gameLog)
	if err != nil {
		return fmt.Errorf("No se pudo leer la telemetría de Lunaria: %w", err)
	}
	defer input.Close()
	outputPath := strings.TrimSuffix(gameLog, filepath.Ext(gameLog)) + ".mods.log"
	output, err := os.OpenFile(outputPath, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err != nil {
		return fmt.Errorf("No se pudo crear el registro de mods: %w", err)
	}
	defer output.Close()
	logger := log.New(output, "", log.Ltime)

	var mods []*luaMod
	for _, path := range paths {
		mod, err := loadLuaMod(path, logger)
		if err != nil {
			logger.Printf("[%s] %v", filepath.Base(path), err)
			continue
		}
		defer mod.state.Close()
		if len(mod.callbacks) != 0 {
			mods = append(mods, mod)
		}
	}
	if len(mods) == 0 {
		return nil
	}

	received := false
	lines := bufio.NewScanner(gameLogReader{file: input, done: gameDone})
	lines.Buffer(make([]byte, 4096), 1024*1024)
	for lines.Scan() {
		stats, ok := parseRenderStats(lines.Text())
		if !ok {
			continue
		}
		received = true
		for _, mod := range mods {
			mod.dispatchRenderStats(stats, logger)
		}
	}
	if err := lines.Err(); err != nil {
		logger.Printf("Error al leer la telemetría: %v", err)
	} else if !received {
		logger.Print("Lunaria no emitió muestras de renderizado durante esta sesión.")
	}
	return nil
}

func loadLuaMod(path string, logger *log.Logger) (*luaMod, error) {
	state := lua.NewState(lua.Options{SkipOpenLibs: true})
	mod := &luaMod{name: filepath.Base(path), state: state}
	for _, library := range []struct {
		name string
		open lua.LGFunction
	}{
		{lua.BaseLibName, lua.OpenBase},
		{lua.StringLibName, lua.OpenString},
		{lua.TabLibName, lua.OpenTable},
		{lua.MathLibName, lua.OpenMath},
	} {
		state.Push(state.NewFunction(library.open))
		state.Push(lua.LString(library.name))
		state.Call(1, 0)
	}
	for _, name := range []string{"dofile", "loadfile", "require", "module", "_printregs"} {
		state.SetGlobal(name, lua.LNil)
	}
	state.SetGlobal("print", state.NewFunction(func(l *lua.LState) int {
		values := make([]string, 0, l.GetTop())
		for i := 1; i <= l.GetTop(); i++ {
			values = append(values, l.ToStringMeta(l.Get(i)).String())
		}
		logger.Printf("[%s] %s", mod.name, strings.Join(values, "\t"))
		return 0
	}))
	registering := true
	api := state.NewTable()
	state.SetField(api, "on", state.NewFunction(func(l *lua.LState) int {
		if !registering {
			l.RaiseError("register callbacks when the mod loads")
		}
		if name := l.CheckString(1); name != renderStatsEvent {
			l.ArgError(1, "unsupported event: "+name)
		}
		mod.callbacks = append(mod.callbacks, l.CheckFunction(2))
		return 0
	}))
	state.SetGlobal("sideswipe", api)
	ctx, cancel := context.WithTimeout(context.Background(), luaCallTimeout)
	defer cancel()
	state.SetContext(ctx)
	if err := state.DoFile(path); err != nil {
		state.Close()
		return nil, err
	}
	state.RemoveContext()
	registering = false
	return mod, nil
}

func (mod *luaMod) dispatchRenderStats(stats renderStats, logger *log.Logger) {
	state := mod.state
	active := mod.callbacks[:0]
	for _, callback := range mod.callbacks {
		event := state.NewTable()
		state.SetField(event, "fps", lua.LNumber(float64(stats.samples)*1e9/float64(stats.totalNs)))
		state.SetField(event, "p95Ms", lua.LNumber(float64(stats.p95Ns)/1e6))
		state.SetField(event, "maxMs", lua.LNumber(float64(stats.maxNs)/1e6))
		state.SetField(event, "samples", lua.LNumber(stats.samples))
		ctx, cancel := context.WithTimeout(context.Background(), luaCallTimeout)
		state.SetContext(ctx)
		err := state.CallByParam(lua.P{Fn: callback, Protect: true}, event)
		state.RemoveContext()
		cancel()
		if err != nil {
			logger.Printf("[%s] Callback desactivado: %v", mod.name, err)
			continue
		}
		active = append(active, callback)
	}
	clear(mod.callbacks[len(active):])
	mod.callbacks = active
}

func parseRenderStats(line string) (renderStats, bool) {
	_, record, found := strings.Cut(line, renderStatsMarker)
	if !found {
		return renderStats{}, false
	}
	fields := strings.Fields(record)
	if len(fields) != 4 {
		return renderStats{}, false
	}
	var values [4]uint64
	for i, field := range fields {
		value, err := strconv.ParseUint(field, 10, 64)
		if err != nil || value == 0 {
			return renderStats{}, false
		}
		values[i] = value
	}
	if values[2] > values[3] || values[3] > values[1] {
		return renderStats{}, false
	}
	return renderStats{values[0], values[1], values[2], values[3]}, true
}

type gameLogReader struct {
	file *os.File
	done <-chan struct{}
}

func (r gameLogReader) Read(p []byte) (int, error) {
	for {
		n, err := r.file.Read(p)
		if err != io.EOF || n != 0 {
			return n, err
		}
		select {
		case <-r.done:
			return r.file.Read(p)
		case <-time.After(100 * time.Millisecond):
		}
	}
}
