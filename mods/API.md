# Sideswipe Mod API (Alpha, extremely basic modding api, just hook-events)

Lua mods live in the `mods/` folder next to the executable. Each `.lua` file
is loaded once at startup with its own Lua state and these standard libraries:
`base`, `string`, `table`, `math`.

`dofile`, `loadfile`, `require` and `module` are disabled. `print(...)` is
redirected to `latest.mods.log` (next to the game log), prefixed with the mod
file name.

## API surface

| Method | Returns | Description | Next |
|---|---|---|---|
| `sideswipe.requestedFPS` | `number` | FPS limit requested by the user. | Read-only value available during load and callbacks. |
| `sideswipe.on(event, fn)` | `nil` | Registers `fn(event)` for the named event. | Only valid while the mod file is loading; callbacks registered later raise an error. Registering an unknown event raises an argument error. |
| `print(...)` | `nil` | Writes tab-separated values to `latest.mods.log`. | Does not print to the launcher console. |

## Events

| Event | Fields | Description | Next |
|---|---|---|---|
| `render.stats` | `fps`, `p95Ms`, `maxMs`, `samples` (all `number`) | Render telemetry sampled from Lunaria's game log. `fps` is average FPS over the window, `p95Ms`/`maxMs` are frame times in milliseconds, `samples` is the number of frames in the interval. | Fired once per telemetry record (`[rlssdesk-render-v1]`). |
| `match.state` | `state`, `mode` (`string`); optional `endTimestamp`, `estimatedEndTimestamp` (`number`, Unix seconds) | Game state changes parsed from the match log. `state` is one of `starting`, `menu`, `garage`, `store`, `season_pass`, `loading`, `in_match`, `training`. `mode` is the playlist/mode label when known. The `*Timestamp` fields are present only when the match has a future end time. | Fired on every state transition and scoreboard update. |

Behavior:
- Each callback runs with a 250 ms timeout (load also has a 250 ms timeout).
- A callback that raises an error is logged as `Callback desactivado` and
  removed for that mod; the remaining mods keep running.
- Mods are isolated: one mod's state and callbacks do not affect another.
- Files named `unlock_fps.lua` and `discord_presence.lua` are skipped
  (retired examples).

## Lua examples

### `render.stats`

```lua
sideswipe.on("render.stats", function(event)
    print(string.format("%.1f FPS | P95 %.2f ms | max %.2f ms | %d intervalos",
        event.fps, event.p95Ms, event.maxMs, event.samples))
end)
```

### `match.state`

```lua
sideswipe.on("match.state", function(event)
    print(string.format("estado=%s modo=%s", event.state, event.mode))
    if event.endTimestamp then
        print("termina en " .. event.endTimestamp)
    end
end)
```

### Requested FPS limit

```lua
print("limite FPS solicitado: " .. sideswipe.requestedFPS)
```

### Multiple mods / callbacks

```lua
sideswipe.on("match.state", function(event)
    if event.state == "in_match" then
        print("en partida: " .. event.mode)
    end
end)

sideswipe.on("match.state", function(event)
    if event.state == "menu" then
        print("volvio al menu")
    end
end)
```
