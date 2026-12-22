# Lunaria RLSS

An experimental fork of [Lunaria](https://github.com/yui0/lunaria), adapted to run Rocket League Sideswipe on Windows. The current state and limitations are recorded in [DIAGNOSTICO.md](DIAGNOSTICO.md).

The `lunaria-source` directory contains Lunaria based on commit `44d9a86`, including local modifications and the source of its `luna-ui` dependency. Lunaria's license and third-party notices are retained in that directory. The `astc-encoder` directory contains Arm's ASTC Encoder at commit `506714d329c53eeb0904fa1cfb41910e184f4a99`, with its own license.

## Portable Windows build

Run `./Build-Portable.ps1` from PowerShell. It uses Go with CGO, the workspace's
MSYS2 UCRT64 build tools, Rust 1.85+ with Cargo and the
`x86_64-pc-windows-gnu` target, the ASTC static library, and the Windows Lunaria
redistributable files under `lunaria/`. The output is
`dist/RLSSDesk.exe` for Windows x64. The build packages an explicit list of
runtime files, excluding the game's APK and local game data. The first build
downloads and verifies the pinned SDL3 release if it is absent from `.deps/`.

Run `./tests/test-launcher.ps1` and `./tests/test-runtime.ps1` from PowerShell.
Add `-TestEpicReturn` to the runtime test to register a temporary, randomly
named Windows URL scheme and test delivery, cleanup and acknowledgement timeout.
The test uses a synthetic URL and requires no Epic account. On Windows,
`LUNARIA_TEST_GLES=1 ./test-astc.sh` also runs the Rust indexed blending
and texture buffer probes against the EGL and GLES DLLs on PATH.

Set the base version in `METADATA.json`. The build reads the current Git branch
and short commit ID and stamps `{version}-{branchName}-{commitId}` into the
launcher. A detached HEAD uses `detached` in place of the branch name.

Open `RLSSDesk.exe` and select your Rocket League Sideswipe ARM64 APK. Set the
FPS, resolution, performance profile and controller in the Fyne window, then
click **Play**. English is the default. Choose **English** or **Español** under
**Language** to update the launcher immediately. The saved choice applies to
Sideswipe and Discord activity the next time you start the game.
Closing RLSSDesk ends Lunaria. RLSSDesk creates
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

Connect your controller over USB, its wireless receiver, or Bluetooth in
Windows Settings, then click **Detect controllers** in RLSSDesk and select it.
The Windows portable build uses [SDL3 gamepad profiles](https://wiki.libsdl.org/SDL3/CategoryGamepad)
and Windows input APIs for Xbox, PlayStation, Switch and other supported
controllers. Unmapped controllers with a compatible dual-stick HID layout
use a generic profile.
For the Krom Kexal, hold **X + HOME** for three seconds to try its Bluetooth
Standard mode, then select **Krom Kexal** in Windows. Krom lists its USB cable
and included 2.4 GHz receiver as the supported PC connections. See the
[Krom Kexal manual](https://api.kromgaming.com/uploads/product/downloads/krom_kexal_quickguide-cgg1di0t2j.pdf#page=3).

If a controller uses a different layout, set `SDL_GAMECONTROLLERCONFIG` to an
SDL mapping before starting RLSSDesk. The connected controller's GUID and its
first input delivered to Android are recorded under `[gamepad]` in
`RLSSDesk-data/logs/latest.log`.

Open **Configure buttons…** under **Controller** to remap the controller used by
Sideswipe. The Xbox controller image shows which button each field controls.
Each field names the in-game output and accepts one or more physical
sources separated by commas. For example, set **B** to `Y, RT` to let either
physical input press B. Empty fields keep their original behavior. The menu
saves one mapping and applies it to the selected or automatically detected
controller the next time you click **Play**. Lunaria remaps the input
internally, so ViGEmBus is unnecessary.

Use **WASD** or the **arrow keys** to move, **Space** to jump, **J** to boost,
and **K** to boost and jump together. Keyboard controls and the controller
share the game's native controller input. You can steer with the controller's
stick while using the keyboard for boost and jump.

Open **Configure keyboard…** to change any of the seven keyboard actions.
Enter names such as `Space`, `LeftShift`, or `Up`. Separate alternative keys
with commas. Empty fields use any default keys still available. Assigning a
key to a new action removes it from its default action. If you explicitly
assign a key to two actions, the menu marks the conflict in red. **Save**
applies the bindings the next time you start the game. **Reset** restores the
defaults when you save.

## Lua mods

RLSSDesk loads `.lua` files from `mods/` beside `RLSSDesk.exe` when you click
**Play**. The portable build installs [the render statistics example](mods/stats.lua)
in `dist/mods/`. On upgrade it moves `fps.lua` to `stats.lua` if that name is
available. Move or rename a script so it no longer ends in `.lua` to disable it
for the next run.

Register callbacks during script load with `sideswipe.on("render.stats", fn)`.
Each update contains `fps`, `p95Ms`, `maxMs` and `samples`, derived from a batch
of Lunaria frame presentation intervals. Lua `print()` and script errors go to
the session's `RLSSDesk-data/lunaria-*.mods.log`. Each script has its own Lua
5.1 environment with the base, string, table and math functions. A callback
that errors or times out is disabled for that session.

**FPS target** defaults to 60 and accepts 30–180. The launcher applies it
to Sideswipe and Lunaria's virtual display when you click **Play**. On the
direct rendering path, targets above 60 can render independently of the
monitor's refresh rate. The statistics mod reports measured frame rates, which
depend on the scene, resolution and hardware. Use the 640 × 360 render size to reduce
the work per frame. To keep the game at that resolution in a larger window,
set **Render size** to 640 × 360 and **Window size** to 1080p. An explicit
window size keeps the render resolution fixed as you resize the window with
ANGLE's fixed-size window surface support. **Match render size** keeps the
original resize behavior. A new game profile uses the game's own defaults until it
creates its graphics preferences. The launcher applies the selected target to
those preferences the next time you open the game.

**Aspect ratio** controls the game window when you drag its edges. **Resizable
(Any aspect ratio)** lets width and height change freely. Choose **5:4**,
**4:3**, **3:2**, **16:10**, **16:9**, or **21:9** to keep that proportion
while resizing. The launcher saves your selection when you click **Play**.

## Graphics

**Graphics** defaults to **Automatic**. Lunaria tries available hardware
acceleration and falls back to Microsoft WARP when it cannot initialize a GPU.
Choose a listed adapter to select that GPU for Sideswipe, or **CPU only (WARP)**
to force software rendering. The selection is saved and applies the next time
you click **Play**. If a saved GPU is absent when the launcher opens, the menu
shows **Automatic**.

For CPU rendering, start at 640 × 360 with a 30 FPS target. The session log
shows the active renderer. The render statistics mod records frame times.
The launcher window itself still requires a working OpenGL driver.

Every Sideswipe session writes `RLSSDesk-data/logs/latest.log`. Blocks below
15 FPS include frame interval and presentation timings. If Lunaria exits after
a fatal error, RLSSDesk saves `RLSSDesk-data/crash.log` and opens a report
dialog with device details and recent diagnostic lines. Use **Copy report** to
share it.

## Discord Rich Presence

RLSSDesk publishes activity automatically to the desktop Discord client while
Sideswipe runs. The launcher retries if Discord starts later and clears its
activity when the game closes. Connection results are recorded in
`RLSSDesk-data/lunaria-*.discord.log`.

The launcher reads Sideswipe's local engine log for the menu, training,
loading and match states. On the supported APK build, Lunaria hooks Unreal's
`UUserWidget::Construct` and `UUserWidget::Destruct` events for the garage,
item shop and Rocket Pass. A hook on the game's outgoing Epic presence call
supplies the online mode, score, remaining time and overtime. Discord
resynchronizes the countdown with each clock sample. Other APK builds use the general menu
and the player's own presence updates from the local game log.

The launcher skips `unlock_fps.lua` and `discord_presence.lua` from older
installations. The portable build removes unchanged copies of those examples
and preserves edited files on disk.
