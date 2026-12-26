---
name: rlss-engine
description: Inspect, debug, and modify the RLSSDesk Sideswipe runtime, offline training maps, game physics, and rendering using the local game build.
---

# RLSS engine

## First orient yourself

- Work from the RLSSDesk root. `src` is also a Git repository; `map-maker` belongs to the root repository. Check both statuses and preserve unrelated changes. The root tracks the runtime files as well.
- The local `RL_Sideswipe.apk` is the user's game. Lunaria runs its ARM64 Unreal Engine code with Dynarmic; the integration hooks runtime execution, not the APK. Use the user's local game files and isolated offline profiles for experiments.
- Read `maps/README.md`, `map-maker/README.md`, and the relevant code before changing behavior. The editor's browser simulation and the actual game are separate physics implementations.
- For modifications to this game's map hooks or binary inspection, read [runtime details](references/runtime.md). Addresses and object layouts there are observations for one verified build, not a stable API.

## Maps and entry points

- `.rlssmap` is a project-defined JSON format, not an official Sideswipe format. Version 1 selects built-in arena and game-mode asset paths; version 2 describes a field, two goals, one ball, one car spawn, and up to 20 rectangular platforms. `map-maker/map.ts` defines and validates the editor schema; `map-maker/examples/highline.rlssmap` is a distinct example. Coordinates are 2D, with y increasing downward.
- `Run-Training.ps1` validates and serializes version 2 data into `LUNARIA_RLSSMAP_DATA`, checks the runtime's `--rlssmap-capabilities`, sets offline mode, and uses an isolated data root. `src/src/luna_rlssmap.h` validates again and converts editor points to game coordinates. Update all three validation boundaries and their tests together when changing the schema.
- `src/src/arm_exec.cpp` installs build-fingerprinted hooks for arena boundaries, platform collision, goal sensors, ball radius, spawn points, and HUD drawing. It uses native game physics and scoring. The bright outline is projected HUD geometry over a built-in stadium backdrop, not imported 3D meshes. Goal mesh hiding and ball visual scaling are separate from physics.
- Start the editor with `bun run start` inside `map-maker`; it prints its localhost URL. Test a map in the real game from the root: `./Run-Training.ps1 -Map ./map-maker/examples/highline.rlssmap`. The browser test is useful but does not prove game collision or scoring.

## Build and verify

- On this Windows setup, use UCRT64 MSYS2: set `MSYSTEM=UCRT64`, prepend `C:\msys64\usr\bin;C:\msys64\ucrt64\bin` to `PATH`, then run `C:/msys64/usr/bin/bash.exe ./scripts/build-lunaria.sh --build-lunaria`. The build produces `.cache/lunaria/lunaria.exe`; the training launcher uses `.cache/dev-runtime/lunaria-sideswipe.exe`, alongside its DLLs. Update that executable after a successful build when testing locally.
- The large `arm_exec.cpp` compilation can take minutes and substantial memory. If changing it during a build, rebuild afterward; do not assume the finished object contains later edits. When necessary, remove only `.cache/lunaria/build/arm_exec-sdl.o` to force that recompilation.
- Run `powershell -NoProfile -ExecutionPolicy Bypass -File tests/test-training.ps1`, `tests/test-runtime.ps1`, and `bun test` in `map-maker` as applicable. For game changes, also run the actual offline game, exercise the changed behavior, and inspect gameplay state; parser tests and the browser simulation do not establish in-game correctness.
- If the user needs to see the game, launch the interactive process on their desktop. In this environment sandboxed launches produced a window the user could not see; an explicitly authorized unsandboxed visible `Start-Process` worked. Do not assume a window handle or captured screenshot proves the user can see it.
