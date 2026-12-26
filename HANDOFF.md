# Offline custom maps: handoff

RLSSDesk can open project-defined `.rlssmap` version 2 files in an offline Sideswipe training session. Highline has raised scoring goals, one ball, a car, and a floating platform. Custom geometry is drawn as a magenta outline over the built-in stadium; the game supplies physics and scoring. The user confirmed the normal launcher opened the custom layout and that a goal scored.

- Map maker: `cd map-maker; bun run start`; save a map or use `map-maker/examples/highline.rlssmap`.
- Game: `./Run-Training.ps1 -Map ./map-maker/examples/highline.rlssmap` from the root. The local runtime needs to be built and the user's APK present. The launcher enforces offline mode and rejects runtimes without version 2 support.
- Main implementation: `Run-Training.ps1`, `map-maker/map.ts`, `src/src/luna_rlssmap.h`, and `src/src/arm_exec.cpp`. Runtime hooks are tied to the fingerprinted game build. For build, investigation, and verification details, use `.agents/skills/rlss-engine/SKILL.md`.
- Verification completed: `tests/test-training.ps1`, `tests/test-runtime.ps1`, `bun test` in `map-maker`, and a visible in-game Highline test. Root and `src` are separate Git repositories; `map-maker` is part of root. Existing untracked `.gitkeep` files in the two dependency submodules were left alone.
