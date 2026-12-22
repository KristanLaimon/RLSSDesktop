# Rust migration

Move Lunaria and the project's C and C++ helpers to Rust. Keep the external RLSSDesk launcher in Go. Use the current Windows x64 portable build with the ARM64 Sideswipe APK as the first compatibility and performance baseline.

## Progress

Starting inventory from RLSSDESK `4aafa9e` and the nested Lunaria checkout `c1018e0`. Neither checkout contains tracked Rust source or a Cargo manifest at this baseline.

- [x] Inventory the runtime, launcher, native dependencies, and test/build paths.
- **Rewritten and verified:** None yet. When a module lands, check its box and record the replacement path, commit(s), and verification result beside it.
- **Keeping in Go:** [cmd/sideswipe](cmd/sideswipe) and [assets/assets.go](assets/assets.go), including the Fyne UI, preferences, process lifecycle, payload extraction, controller configuration, crash reports, Discord activity, and launcher-side Lua mods. Preserve the runtime's arguments, environment variables, logs, exit behavior, and portable data layout as the runtime moves to Rust.

## Baseline and first port

- [ ] Record the current release build's time to first frame and menu for both cold and cached APK launches. In a repeatable training run, capture average FPS, p95/p99 frame times, longest stalls, CPU time, and peak working set. Keep the APK, machine, GPU/backend, resolution, FPS cap, and input sequence fixed between comparisons. Reuse the setup in [DIAGNOSTICO.md](DIAGNOSTICO.md) and the presentation samples behind [stats.lua](mods/stats.lua). Capture raw frame intervals for percentiles across a whole run.
- [ ] Set up a Windows x64 Cargo release build and choose the target/toolchain by checking interoperability with the existing UCRT64 runtime. Keep the current build available for comparisons during migration.
- [ ] Port the Windows Epic browser-return helper (`luna_epic_return.c`) first to exercise the Rust-to-portable packaging path. Verify protocol registration, return to the running game, timeout, and cleanup with the existing return test. Track the main runtime's browser integration below.

## Lunaria runtime

Paths in this section are relative to [lunaria-source/src](lunaria-source/src). Some modules share `arm_exec.cpp`; track those by behavior so each can be verified independently.

### Guest execution and loading

- [ ] **CPU execution and JIT integration** — `arm_exec.cpp`, `arm.c`, `arm.h`, `binary128.*`. Port CPU state and callbacks, memory mapping and fastmem, translated-code caching, floating-point and atomic behavior, and existing A32/A64 execution paths. Track the Dynarmic replacement separately below.
- [ ] **Guest kernel services and scheduling** — `arm_exec.cpp`, `svc_ids.h`, `luna_host.c`, `luna_rlimit.h`. Port syscall dispatch, thread/futex scheduling, timing and wakeups, process and signal semantics, file descriptors, polling, resource limits, entropy, and socket behavior. Compare guest ABI tests and frame pacing.
- [ ] **APK and native loader** — `apk.c`, `loader.c`, `linker64.*`, `linker/`, `jvm/packages.c`. Preserve package cache reuse, ELF32/ELF64 loading, relocations, symbol lookup, and the native library search order.
- [ ] **Guest ABI libraries and shims** — `lib/guest.c`, `lib/libc*`, `lib/pthread.c`, `lib/stub.c`, `lib/inc/`. Preserve Android/NDK calling conventions, exported symbols, data layouts, varargs, and guest-visible behavior for libc, threading, logging, Android, graphics, math, compression, and media. Include rebuilding the project's ARM64 `liblunaria_guest.so` from Rust and testing it with the bundled platform libraries.

### Android and Java compatibility

- [ ] **Dalvik/DEX and JNI/JVM** — `dvm/dex.c`, `dvm/dvm.c`, `dvm/dvm_runtime.c`, `dvm/dvm_jni.c`, `jvm/`. Port interpretation, class loading, reflection, JNI calls and references, and native method dispatch. Verify threading, exception propagation, array writeback, and direct buffers.
- [ ] **Java and Android framework services** — the remaining `dvm/` modules and implementation headers. Cover app lifecycle and UI, account and package APIs, Parcel, collections, streams and NIO, text and XML, SQLite, and HTTP/networking. Preserve package verification, TLS/certificate handling, and cryptographic behavior through established libraries.
- [ ] **Localization and file matching** — `luna_unicode.*`, `unicode/`, `dvm/calendar.c`, `dvm/charset.c`, `dvm/regex.c`, `lib/musl/fnmatch.c`, and the locale/calendar tables in `dvm/`. Preserve generated data, locale/time zone behavior, charset streaming, and matching semantics.
- [ ] **Host system and files** — `lunaria_os.h`, `lunaria_file.*`, `lunaria_windows.c`, `lunaria_linux.c`, `lunaria_mac.c`, and Windows poll/socket headers. Start with Windows and track Linux/macOS parity. Cover file identity, long paths, rename retries, mapping, sockets, timing, and host event handling.
- [ ] **Browser, IPC, and platform integrations** — `luna_epic_windows.c`, `luna_epic_browser.h`, `luna_process_ipc*`, `webview_cdp*`, `luna_google.h`, `lunaria_vpn*`, `dvm/dvm_vpn_windows.h`, and `luna_certs.c`. Verify browser sign-in and return, the WebView and IPC paths, certificate loading, and platform service behavior.

### Graphics, input, and media

- [ ] **Windowing and presentation** — `luna_compositor.c`, `luna_boot.*`, `luna_overlay.c`, `luna_window_fit.h`, `luna-ui/`, and presentation logic in `arm_exec.cpp`. Preserve direct and composited output, GPU selection and WARP, resize/aspect behavior, FPS targets, and render statistics. Replace the C Luna UI/CSS/window code used by the runtime and account for its platform adapters, demos, and bundled image/font code.
- [ ] **Graphics command paths** — `luna_vulkan*`, `lib/gl_batch.h`, `lib/inc/gl.c`, and the EGL/GLES paths in `arm_exec.cpp`. Cover command dispatch, batching, shader/program caching, buffer and texture uploads, and ordering across guest render threads. Compare frame output and presentation costs.
- [ ] **ASTC decode and upload** — `luna_astc.*`, `luna_astc_upload.h`, and [astc-encoder](astc-encoder). Replace the runtime decoder with Rust and preserve the baseline CPU fallback and capability-selected SSE4.1 behavior or equivalent. Compare decoded output, upload correctness, and decode time. Remove the vendored encoder, CLI, and tools from the project once their required uses and tests have replacements.
- [ ] **Android drawing and image decoding** — `dvm/dvm_graphics.h`, `dvm/dvm_path.c`, `luna_poly_ops.h`, related graphics/view headers, and `simplewebp.h`. Verify raster output, paths, text, image decoding, and render jobs.
- [ ] **Input** — `luna_input.c`, `luna_ime.c`, `luna_qfkey.*`, `luna_gamepad.h`, `luna_sdl_gamepad.h`, and guest input paths in `arm_exec.cpp`. Verify SDL3 and Windows controller fallback, remapping, combined keyboard/controller actions, touch/motion, and input latency.
- [ ] **Audio and media** — `aaudio_stream.h`, `alsa.h`, `luna_media_codec.h`, `dvm/dvm_media.*`, `dvm/dvm_videoview.h`, `lib/stb_vorbis.*`, `lib/inc/opensles.c`, `lib/inc/mediandk.c`, and audio code in `arm_exec.cpp`. Preserve playback clocks, buffering, codec/extractor behavior, Vorbis decode, and the Windows audio backend. Measure underruns and A/V sync.
- [ ] **Sideswipe-specific runtime behavior** — cover the profile, presentation timing, and game-state events emitted by the runtime across the ports above. Verify a full session from startup and sign-in through training, an online match, and clean exit. Confirm that render-statistics mods and Discord activity still receive their runtime data.

## Native dependencies and portable build

- [ ] **Dynarmic** — replace [the vendored C++ JIT](lunaria-source/dynarmic) with a Rust implementation after measuring guest execution and JIT compilation separately. Cover A32/A64 decoding, IR and optimization, register allocation, code emission and caching, and the existing host backends. Verify the Windows x86-64 path first. Retire the vendored assembler/disassembler and helper dependencies with it, including fmt, mcl, Xbyak, Zydis/Zycore, the other host backends' dependencies, and the native tests.
- [ ] **Window, graphics, and controller dependencies** — audit SDL3, GLFW, and ANGLE (`libEGL.dll` and `libGLESv2.dll`), plus the Makefile's Linux/macOS dependencies. Track which uses can move to Rust while preserving renderer and controller support. Record platform APIs used through FFI and verify any third-party library still required by the Go launcher.
- [ ] **System, codec, and compression dependencies** — audit OpenH264, zlib, OpenSSL, regex/charset libraries, and MinGW runtime DLLs against actual binary imports. Replace or remove runtime-owned native dependencies where compatibility allows and record any remaining external requirement. Include [toolchain-include/elf.h](toolchain-include/elf.h), the local `gnurx-compat/` tooling, and platform-specific shim headers in the build audit.
- [ ] **Android payload** — inventory bundled ARM64 `libc-pure.so`, `libm.so`, and `libz.so`, plus framework resources. Record their provenance and compatibility requirements before deciding whether to replace any guest binaries. Keep the APK supplied by the user and verify existing data and cached installations across migration.
- [ ] **Build and packaging** — switch the native targets in [build-lunaria.sh](build-lunaria.sh), [the Lunaria Makefile](lunaria-source/Makefile), and [Build-Portable.ps1](Build-Portable.ps1) as Rust targets land. Check [Install-SideswipeRuntime.ps1](Install-SideswipeRuntime.ps1), [Run-Sideswipe.ps1](Run-Sideswipe.ps1), and [Lunaria's packaging scripts](lunaria-source/scripts) too. Keep the embedded runtime layout and Git version stamping. Check Windows imports and the portable payload on a clean machine, and retain licenses for shipped code and assets.

## Tests and cleanup

- [ ] Port or replace [Lunaria's native tests](lunaria-source/test) and the native parts of the Makefile test matrix. Keep coverage for guest ABI, JIT/Dalvik/JNI, ASTC decode/upload, audio clocks, input, window sizing, files, polling, sockets, browser return, and long-running sessions. Check that [test-runtime.ps1](tests/test-runtime.ps1) exercises the Rust code as each port lands.
- [ ] Port [launcher_probe.c](tests/launcher_probe.c) or replace it with a Rust fixture. Verify process arguments, environment, and exit propagation with [test-launcher.ps1](tests/test-launcher.ps1) and the Go launcher tests.
- [ ] Port or retire [blend-probe.cpp](blend-probe.cpp), [tbo-probe.cpp](tbo-probe.cpp), and [timecheck.c](timecheck.c). Update [test-astc.sh](test-astc.sh), source generators, export tooling, and fixtures tied to C/C++ files as their replacements land.
- [ ] Re-run the baseline after each performance-sensitive cutover. Record the before/after results with the commits, using the same settings for both builds. Check gameplay and frame-time regressions alongside throughput.
- [ ] Before closing the migration, rescan both Git trees for C/C++ sources, implementation headers, and generators. Check build inputs and native imports for the shipped runtime, guest libraries, and helper. Record any external libraries or platform interfaces the portable build still requires.
