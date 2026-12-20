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
click **Jugar**. Closing RLSSDesk ends Lunaria. The bundled runtime is unpacked
on first launch to `%LOCALAPPDATA%\RLSSDesk`. Game data and logs are kept there.
