# Runtime and investigation notes

These observations were verified against the Sideswipe ARM64 `libUE4.so` build identified by GNU build ID `9d2c2dd75113b16f20a64149c0acd08937682eac`. Revalidate the build note, target instruction, structures, and behavior before using any offset on another build. Keep custom map hooks offline; do not silently fall back to a stock arena when a requested hook fails.

## Where to look

- `sideswipe_install_activity_hook` in `src/src/arm_exec.cpp` verifies the build note and original instructions and installs `a64_install_code_hook_at` handlers. A handler replacing an ARM64 instruction must reproduce its register/stack effects before advancing PC. Existing handlers demonstrate the pattern and nested guest callbacks via `SvcCallerStackGuard` and `call_guest_cb64`.
- The tested native entry offsets from the guest UE base are: Box2D component registration `0x64b4c7c`, `AddChain` `0x64b7d98`, primitive registration `0x56cac08`, AHUD draw `0x5893000`, and Box2D `AddToWorld` `0x64b4cd0`. UObject `ProcessEvent` is at `0x3e15670`. Read the installed code for instruction fingerprints and current behavior rather than copying offsets into new features blindly.
- Runtime hooks depend on `LUNARIA_RLSSDESK_PRESENCE=1`, `LUNARIA_RLSSMAP=1`, `LUNARIA_NET=0`, and valid `LUNARIA_RLSSMAP_DATA`. The launcher supplies these. Networking cannot be enabled through the runtime toggle while custom map data is active.

## What worked

- `SplineBody` receives two original arena chains. `AddChain` can replace their vertices; add separate closed platform chains through the same guest method with a nested-call guard so Box2D builds real fixtures. Match the platform's visual coordinates and its collision coordinates. Test car as well as ball interactions when changing collision categories.
- `Goal-Volume_Blue` and `Goal-Volume_Orange` own `PhysicsBody` polygon sensors. Set their world positions and compensate for the component's existing scale when defining polygon vertices. The game can score through these sensors; visual goal meshes are independently hidden.
- The ball's circle was reset after component registration. Changing the circle immediately before `AddToWorld` persisted into the actual Box2D fixture. Rescale the separate ball visual too; changing only the picture or only the early shape gives a misleading result. Spawn actors `BallPlayerStart` and `BluePlayerStartA2` supply the tested training ball and car positions.
- HUD `ReceiveDrawHUD` did not fire for the observed HUD. The native AHUD draw hook exposes a Canvas and player controller; `ProjectWorldLocationToScreen` plus Canvas `K2_DrawLine` draws map outlines aligned to world geometry. This is a debug-like 2D outline, not a new 3D arena.

## Investigation workflow

- Begin with the existing hooks, reflection helpers, logs, and map tests. Guest object names and classes can identify promising actors; bounded UE class/function traversal and guest-memory reads can then reveal properties and native entry points. In this build, `sideswipe_unreal_name` reads the name pool at UE base `+0x7b27ac0`; UObject class is at `+0x10`, name index `+0x1c`, outer `+0x28`; class superclass `+0x48`, function list `+0x50`, and function next `+0x30`. Validate every pointer and bound traversals; these are build-specific observations.
- Use existing `sideswipe_unreal_function` and `ProcessEvent` to call reflected functions. When uncertain about a native method, disassemble a small region from the local game and verify the real call path and starting instruction. Keep temporary probes and binaries in `.cache`, avoid committing the APK or extracted game assets, and remove experimental hard-coding before shipping.
- Confirm the live Box2D fixture and position after initialization: temporary registration data can be overwritten later. Compare the rendered overlay to the actual collider, then exercise scoring, resets, spawn, and collision. Preserve the test game or user profile and avoid interrupting an interactive session without warning.
