# Lunaria RLSS

An experimental fork of [Lunaria](https://github.com/yui0/lunaria), adapted to run Rocket League Sideswipe on Windows. The current state and limitations are recorded in [DIAGNOSTICO.md](DIAGNOSTICO.md).

The `lunaria-source` directory contains Lunaria based on commit `44d9a86`, including local modifications and the source of its `luna-ui` dependency. Lunaria's license and third-party notices are retained in that directory. The `astc-encoder` directory contains Arm's ASTC Encoder at commit `506714d329c53eeb0904fa1cfb41910e184f4a99`, with its own license.

## Portable Windows build

Run `./Build-Portable.ps1` from PowerShell. It uses Go with CGO, the workspace's
MSYS2 UCRT64 build tools, the ASTC static library, and the Windows Lunaria
redistributable files under `lunaria/`. The output is
`dist/RLSSDesk.exe` for Windows x64. The build packages an explicit list of
runtime files, excluding the game's APK and local game data.

Open `RLSSDesk.exe` and select your Rocket League Sideswipe ARM64 APK. Set the
FPS, resolution, performance profile and controller in the Fyne window, then
click **Jugar**. Closing RLSSDesk ends Lunaria. RLSSDesk creates
`RLSSDesk-data` beside the executable, regardless of where it is launched from:

- `runtime/` holds the bundled Lunaria runtime, unpacked once per version.
- `game/` holds game profiles, settings, and the extracted APK cache under
  `cache/packages/`.
- `preferences.json` holds launcher settings, including controller mappings.
- `lunaria-*.log` contains the logs from each game launch.

Move the executable and `RLSSDesk-data` together. Keep the APK beside the EXE
or in one of its subfolders so its saved path moves with the installation.
Lunaria may rebuild the extracted APK cache when the APK path changes.

To bring over data from an older release, close RLSSDesk and copy the `game`
folder from `%LOCALAPPDATA%\RLSSDesk` and `preferences.json` from
`%USERPROFILE%\AppData\Roaming\fyne\rlssdesk` into `RLSSDesk-data`. Copy any
old `lunaria-*.log` files there if you want to keep them with the installation.

Open **Configurar botones…** under **Mando** to remap the controller used by
Sideswipe. The Xbox controller image shows which button each field controls.
Each field names the in-game output and accepts one or more physical
sources separated by commas. For example, set **B** to `Y, RT` to let either
physical input press B. Empty fields keep their original behavior. The menu
saves one mapping and applies it to the selected or automatically detected
controller the next time you click **Jugar**. Lunaria remaps GLFW input
internally, so ViGEmBus is unnecessary.

## Lua mods

RLSSDesk loads `.lua` files from `mods/` beside `RLSSDesk.exe` when you click
**Jugar**. The portable build installs [the FPS example](mods/fps.lua) in
`dist/mods/` and preserves any `fps.lua` already there. A launcher built at the
repository root loads the same example from the root `mods/` folder. Move or
rename a script so it no longer ends in `.lua` to disable it for the next run.

Register callbacks during script load with `sideswipe.on("render.stats", fn)`.
Each update contains `fps`, `p95Ms`, `maxMs` and `samples`, derived from a batch
of Lunaria frame presentation intervals. Lua `print()` and script errors go to
the session's `RLSSDesk-data/lunaria-*.mods.log`. Each script has its own Lua
5.1 environment with the base, string, table and math functions. A callback
that errors or times out is disabled for that session.

**Objetivo de FPS** defaults to 60 and accepts 30–180. The launcher applies it
to Sideswipe and Lunaria's virtual display when you click **Jugar**. On the
direct rendering path, targets above 60 can render independently of the
monitor's refresh rate. The FPS mod reports measured frame rates, which depend
on the scene, resolution and hardware. Use the 640 × 360 render size to reduce
the work per frame. A new game profile uses the game's own defaults until it
creates its graphics preferences. The launcher applies the selected target to
those preferences the next time you open the game.

The portable build also installs `unlock_fps.lua` and `discord_presence.lua`,
preserving scripts already installed.

- `unlock_fps.lua` uses the launcher selection. Edit the script to supply a
  fixed target instead.
- `discord_presence.lua` uses the desktop Discord client. Change
  `application_id` at the top of the script to use a different Discord app.
  The mod reads the local game log to show the menu, training, or a match and
  the mode the log identifies. It shows an estimated countdown for online
  Soccar from the end of the map intro. The estimate uses the standard two
  minutes and does not pause for goals or account for overtime. When the
  estimate expires or the duration is unknown, it shows the match without a
  countdown. See the [Discord Rich Presence documentation](https://docs.discord.com/developers/discord-social-sdk/development-guides/setting-rich-presence).
