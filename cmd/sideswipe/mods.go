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
	matchStateEvent   = "match.state"
	renderStatsMarker = "[rlssdesk-render-v1] "
	luaCallTimeout    = 250 * time.Millisecond
)

type luaMod struct {
	name      string
	state     *lua.LState
	callbacks map[string][]*lua.LFunction
}

type modSession struct {
	mods            []*luaMod
	log             *os.File
	logger          *log.Logger
	frameRate       int
	publishPresence func(discordActivity)
}

type discordActivity struct {
	applicationID  string
	Details, State string
	Timestamps     struct{ End int64 }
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

func prepareLuaMods(paths []string, gameLog string, requestedFPS int) (*modSession, error) {
	outputPath := strings.TrimSuffix(gameLog, filepath.Ext(gameLog)) + ".mods.log"
	output, err := os.OpenFile(outputPath, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err != nil {
		return nil, fmt.Errorf("No se pudo crear el registro de mods: %w", err)
	}
	session := &modSession{log: output, logger: log.New(output, "", log.Ltime)}

	for _, path := range paths {
		mod, frameRate, err := session.loadLuaMod(path, requestedFPS)
		if err != nil {
			session.logger.Printf("[%s] %v", filepath.Base(path), err)
			continue
		}
		session.mods = append(session.mods, mod)
		if frameRate != 0 {
			session.frameRate = frameRate
		}
	}
	return session, nil
}

func (session *modSession) close() {
	for _, mod := range session.mods {
		mod.state.Close()
	}
	_ = session.log.Close()
}

func (session *modSession) run(gameLog string, matchLog *sideswipeMatchLog, gameDone <-chan struct{}) {
	defer session.close()
	matchEnabled, renderEnabled := false, false
	for _, mod := range session.mods {
		matchEnabled = matchEnabled || len(mod.callbacks[matchStateEvent]) != 0
		renderEnabled = renderEnabled || len(mod.callbacks[renderStatsEvent]) != 0
	}
	var render <-chan renderStats
	stopped := gameDone
	if renderEnabled {
		input, err := os.Open(gameLog)
		if err != nil {
			session.logger.Printf("Error al abrir la telemetría de Lunaria: %v", err)
		} else {
			pending := make(chan renderStats)
			render = pending
			go func() {
				defer close(pending)
				defer input.Close()
				lines := bufio.NewScanner(gameLogReader{file: input, done: gameDone})
				lines.Buffer(make([]byte, 4096), 1024*1024)
				for lines.Scan() {
					if stats, ok := parseRenderStats(lines.Text()); ok {
						pending <- stats
					}
				}
				if err := lines.Err(); err != nil {
					session.logger.Printf("Error al leer la telemetría: %v", err)
				}
			}()
		}
	}
	var ticks <-chan time.Time
	if matchEnabled && matchLog != nil {
		ticker := time.NewTicker(time.Second)
		defer ticker.Stop()
		ticks = ticker.C
	}
	for render != nil || ticks != nil {
		select {
		case <-stopped:
			stopped, ticks = nil, nil
		case stats, ok := <-render:
			if !ok {
				render = nil
				continue
			}
			session.dispatch(renderStatsEvent, map[string]lua.LValue{
				"fps":     lua.LNumber(float64(stats.samples) * 1e9 / float64(stats.totalNs)),
				"p95Ms":   lua.LNumber(float64(stats.p95Ns) / 1e6),
				"maxMs":   lua.LNumber(float64(stats.maxNs) / 1e6),
				"samples": lua.LNumber(stats.samples),
			})
		case now := <-ticks:
			matchLog.update(now)
			match := matchLog.match
			fields := map[string]lua.LValue{
				"state": lua.LString(match.state), "mode": lua.LString(match.mode),
			}
			if match.ends.After(now) {
				fields["estimatedEndTimestamp"] = lua.LNumber(match.ends.Unix())
			}
			session.dispatch(matchStateEvent, fields)
		}
	}
}

func (session *modSession) loadLuaMod(path string, requestedFPS int) (*luaMod, int, error) {
	state := lua.NewState(lua.Options{SkipOpenLibs: true})
	mod := &luaMod{name: filepath.Base(path), state: state, callbacks: make(map[string][]*lua.LFunction)}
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
		session.logger.Printf("[%s] %s", mod.name, strings.Join(values, "\t"))
		return 0
	}))
	registering := true
	frameRate := 0
	api := state.NewTable()
	state.SetField(api, "requestedFPS", lua.LNumber(requestedFPS))
	state.SetField(api, "setFrameRateLimit", state.NewFunction(func(l *lua.LState) int {
		limit := l.CheckNumber(1)
		if !registering || limit < 30 || limit > 180 || limit != lua.LNumber(int(limit)) {
			l.ArgError(1, "select an integer from 30 to 180 when the mod loads")
		}
		frameRate = int(limit)
		return 0
	}))
	state.SetField(api, "discordPresence", state.NewFunction(func(l *lua.LState) int {
		id := l.CheckString(1)
		_, err := strconv.ParseUint(id, 10, 64)
		if err != nil || len(id) < 17 || len(id) > 20 {
			l.ArgError(1, "expected a Discord Application ID")
		}
		activity := discordActivity{applicationID: id, Details: l.CheckString(2), State: l.OptString(3, "")}
		if len(activity.Details) < 2 || len(activity.Details) > 128 {
			l.ArgError(2, "expected 2 to 128 bytes")
		}
		if activity.State != "" && (len(activity.State) < 2 || len(activity.State) > 128) {
			l.ArgError(3, "expected 2 to 128 bytes")
		}
		if end := l.OptInt64(4, 0); end > 0 {
			activity.Timestamps.End = end
		}
		if !registering && session.publishPresence != nil {
			session.publishPresence(activity)
		}
		return 0
	}))
	state.SetField(api, "on", state.NewFunction(func(l *lua.LState) int {
		if !registering {
			l.RaiseError("register callbacks when the mod loads")
		}
		name := l.CheckString(1)
		if name != renderStatsEvent && name != matchStateEvent {
			l.ArgError(1, "unsupported event: "+name)
		}
		mod.callbacks[name] = append(mod.callbacks[name], l.CheckFunction(2))
		return 0
	}))
	state.SetGlobal("sideswipe", api)
	ctx, cancel := context.WithTimeout(context.Background(), luaCallTimeout)
	defer cancel()
	state.SetContext(ctx)
	if err := state.DoFile(path); err != nil {
		state.Close()
		return nil, 0, err
	}
	state.RemoveContext()
	registering = false
	return mod, frameRate, nil
}

func (session *modSession) dispatch(name string, fields map[string]lua.LValue) {
	for _, mod := range session.mods {
		mod.dispatch(name, fields, session.logger)
	}
}

func (mod *luaMod) dispatch(name string, fields map[string]lua.LValue, logger *log.Logger) {
	state := mod.state
	callbacks := mod.callbacks[name]
	active := callbacks[:0]
	for _, callback := range callbacks {
		event := state.NewTable()
		for key, value := range fields {
			state.SetField(event, key, value)
		}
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
	clear(callbacks[len(active):])
	mod.callbacks[name] = active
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
