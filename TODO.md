# Rust migration

Rewrite Lunaria itself in Rust, including the emulator, JIT, guest libraries, helpers, probes and native tests. Target zero C/C++ source, including vendored implementations. The external RLSSDesk launcher is the only Go exception. Track every unavoidable native platform or library dependency. Temporary C ABI declarations and mixed builds are migration steps. Use the Windows x64 portable build with the ARM64 Sideswipe APK as the first compatibility and performance baseline.

The checkpoint for Lunaria `76c8801` leaves 747 tracked `.c` and `.cpp` files across `lunaria-source`, `astc-encoder` and `gnurx-compat`. This count includes vendored sources and native test fixtures. The final audit also covers other C/C++ extensions and build inputs.

## Progress

Starting inventory from RLSSDESK `4aafa9e` and the nested Lunaria checkout `c1018e0`. Neither checkout contains tracked Rust source or a Cargo manifest at this baseline.

- [x] Inventory the runtime, launcher, native dependencies, and test/build paths.
- **First Rust ports** landed in RLSSDesk `b49ce93` and Lunaria `0dddba9`. The release still uses C/C++ for most of Lunaria and Dynarmic.
- **Remaining native source** at `56c29e5` includes 1,197 Dynarmic files, 148 other Lunaria source files, 25 Luna UI files, 12 Lunaria test files, 71 ASTC files and five toolchain/shim headers. This root-tree count covers tracked `.c`, `.cc`, `.cpp`, `.h` and `.hpp` files, including generated data. The nested checkout overlaps the root.
- **Keeping in Go:** [cmd/sideswipe](cmd/sideswipe) and [assets/assets.go](assets/assets.go), including the Fyne UI, preferences, process lifecycle, payload extraction, controller configuration, crash reports, Discord activity, and launcher-side Lua mods. Preserve the runtime's arguments, environment variables, logs, exit behavior, and portable data layout as the runtime moves to Rust.

## Baseline and first port

- [ ] Record the current release build's time to first frame and menu for both cold and cached APK launches. In a repeatable training run, capture average FPS, p95/p99 frame times, longest stalls, CPU time, and peak working set. Keep the APK, machine, GPU/backend, resolution, FPS cap, and input sequence fixed between comparisons. Reuse the setup in [DIAGNOSTICO.md](DIAGNOSTICO.md) and the presentation samples behind [stats.lua](mods/stats.lua). Capture raw frame intervals for percentiles across a whole run.
- [x] [Windows x64 Cargo release build](lunaria-source/Cargo.toml) in `b49ce93` / `0dddba9`. Rust 1.99.1 targeting `x86_64-pc-windows-gnu` with MSYS2 UCRT64 linked the GUI helper and the runtime's Rust object. The helper imports Windows and UCRT APIs. The runtime's direct DLL import list matches the previous build. The old source remains at `098cee9` / `c1018e0`.
- [x] [Windows Epic browser-return helper](lunaria-source/src/luna_epic_return.rs) in `b49ce93` / `0dddba9`. `tests/test-runtime.ps1 -TestEpicReturn` passed URI validation, temporary registration, ShellExecute delivery to the UCRT64 test receiver, removal and the ten-second acknowledgement timeout. Real account sign-in remains under browser integration.

For whole-run timings, set `LUNARIA_TRACE_FRAMES=1` and capture runtime stderr. Pipe a single run's log to `cargo run --release --manifest-path lunaria-source/Cargo.toml --example frame_times`. The [analyzer](lunaria-source/examples/frame_times.rs) uses raw swap intervals in nanoseconds and nearest-rank percentiles. It rejects failed swaps. The 101-interval fixture produced 19.61 FPS, p95 96 ms, p99 100 ms and a 101 ms maximum. These are synthetic test values.

### First swap observations

One cold package install and one cached run per executable, no input, fixed 1024 × 576, ANGLE D3D11 on RTX 3050, default frame cap. The same portable files and ARM64 APK (SHA-256 `89FE5B1067284E3B72BDDCD210B9381AE705E8402BA005A06B20959A28DD31CB`) were used with separate data roots. The cached runs logged a cache hit. Times measure process launch to detection of `[egl] swap#0` in stderr at 50 ms polling intervals. CPU and peak working set were sampled five seconds later.

| Runtime | Cache | First swap (s) | CPU (s) | Peak working set (bytes) |
| --- | --- | ---: | ---: | ---: |
| Pre-port local release | Cold | 50.421 | 53.30 | 1,730,453,504 |
| Pre-port local release | Cached | 47.831 | 51.56 | 1,103,433,728 |
| `b49ce93` | Cold | 27.524 | 31.05 | 1,534,353,408 |
| `b49ce93` | Cached | 24.508 | 28.56 | 1,530,187,776 |

The first swap contained clears and zero draws. These samples predate the Rust receiver, cover only startup, and cannot establish a speedup, time to menu or training performance. The preserved pre-port binary had SHA-256 `418A95856828B41F7003AFA180E9B72DF97F227C0C6F7DB07801BE1C08EC739C`.

### AAudio, Windows epoll and binary128 startup smoke test

The local portable payload supplied the baseline executable and the runtime files for both builds. Each build used a fresh data root for its cold run and reused it for its cached run. Both cached launches logged a package cache hit. The APK, 1024 × 576 resolution, ANGLE D3D11 renderer, RTX 3050, and sampling method matched the first swap observations above.

| Runtime | Cache | First swap (s) | CPU (s) | Peak working set (bytes) |
| --- | --- | ---: | ---: | ---: |
| Previously packaged runtime | Cold | 33.971 | 36.36 | 1,559,478,272 |
| Previously packaged runtime | Cached | 29.555 | 33.20 | 1,217,323,008 |
| Lunaria `ea5ebae` | Cold | 30.941 | 34.48 | 1,651,376,128 |
| Lunaria `ea5ebae` | Cached | 27.097 | 31.20 | 1,552,494,592 |

The baseline executable had SHA-256 `AA6444B80562F20379F6E7C97A6C35BDD4146F081CEFA70DDCDADD6CCC2F6140`. Each row is a single startup sample. The first swaps contained clears and zero draws. Time to menu and gameplay performance remain unmeasured.

The next Windows x64 build (Lunaria `1a0e365`) reached its first swap in 34.475 s cold and 32.011 s cached with the same APK, runtime files, 1024 × 576 output and ANGLE D3D11 renderer. The cached run logged a package cache hit. CPU time five seconds after first swap was 37.75 s cold and 36.28 s cached. Peak working set was 1,510,354,944 and 1,398,362,112 bytes respectively. These are single startup samples from a later session.

## Lunaria runtime

Paths in this section are relative to [lunaria-source/src](lunaria-source/src). Some modules share `arm_exec.cpp`; track those by behavior so each can be verified independently.

### Guest execution and loading

- [x] [Guest resource limit defaults](lunaria-source/src/luna_rlimit.rs) in `b49ce93` / `0dddba9`. The C++ ABI test passed for stack, file descriptors, address space on A32/A64 and the fallback limit.
- [x] [AArch64 binary128 string conversion](lunaria-source/src/binary128.rs) in Lunaria `ea5ebae`. The Windows C ABI comparison matched the previous parser's bits and end offsets for 50,000 narrow and 1,000 wide inputs. Rust tests cover ties-to-even, subnormals, overflow, and special values.
- [x] [ARM execution lock](lunaria-source/src/arm_lock.rs) and [ARM32/ARM64 initial stack](lunaria-source/src/guest_stack.rs) in Lunaria `1a0e365`. The port removes `arm.c`. Rust tests cover FIFO handoff, recursive unlock and relock, both stack widths, and failure atomicity. The Windows C ABI fixtures passed 120,000 recursive acquisitions on eight host threads with statistics enabled and matched the previous stack builder in 51,846 cases.

- [ ] **CPU execution and JIT integration** — `arm_exec.cpp`, `arm.h`, `binary128.h`. Port CPU state and callbacks, memory mapping and fastmem, translated-code caching, floating-point and atomic behavior, and existing A32/A64 execution paths. Track the Dynarmic replacement separately below.
- [ ] **Guest kernel services and scheduling** — `arm_exec.cpp`, `svc_ids.h`, `luna_host.c`, `luna_rlimit.h`. Port syscall dispatch, thread/futex scheduling, timing and wakeups, process and signal semantics, file descriptors, polling, resource limits, entropy, and socket behavior. Compare guest ABI tests and frame pacing.
- [ ] **APK and native loader** — `apk.c`, `loader.c`, `linker64.*`, `linker/`, `jvm/packages.c`. Preserve package cache reuse, ELF32/ELF64 loading, relocations, symbol lookup, and the native library search order.
- [ ] **Guest ABI libraries and shims** — `lib/guest.c`, `lib/libc*`, `lib/pthread.c`, `lib/stub.c`, `lib/inc/`. Preserve Android/NDK calling conventions, exported symbols, data layouts, varargs, and guest-visible behavior for libc, threading, logging, Android, graphics, math, compression, and media. Include rebuilding the project's ARM64 `liblunaria_guest.so` from Rust and testing it with the bundled platform libraries.

### Android and Java compatibility

- [x] [Windows Epic registration and pipe receiver](lunaria-source/src/luna_epic_windows.rs) and [shared validation](lunaria-source/src/luna_epic_browser.rs) in `56c29e5` / `574352a`. The original C return test and its [Rust replacement](lunaria-source/examples/epic_return_test.rs) both passed against the Rust receiver. The launcher helper and receiver use windows-sys. The portable payload includes the Microsoft MIT license. Window sizing, guest limits and browser validation now have Rust tests in their respective modules.

- [ ] **Dalvik/DEX and JNI/JVM** — `dvm/dex.c`, `dvm/dvm.c`, `dvm/dvm_runtime.c`, `dvm/dvm_jni.c`, `jvm/`. Port interpretation, class loading, reflection, JNI calls and references, and native method dispatch. Verify threading, exception propagation, array writeback, and direct buffers.
- [ ] **Java and Android framework services** — the remaining `dvm/` modules and implementation headers. Cover app lifecycle and UI, account and package APIs, Parcel, collections, streams and NIO, text and XML, SQLite, and HTTP/networking. Preserve package verification, TLS/certificate handling, and cryptographic behavior through established libraries.
- [x] [File pattern matching](lunaria-source/src/luna_fnmatch.rs) and [Android BCP 47 language tags](lunaria-source/src/luna_language_tag.rs) in Lunaria `550d468`. Windows C ABI comparisons against the prior implementations matched 400,480 glob results and 200,000 language-tag results, including error byte offsets. The pathname matcher rejects malformed UTF-8 patterns that previously could stall the pathname scan. The C Unicode tables still supply case folding and character classes. The portable build now includes the musl license for the matcher.

  The Windows x64 executable retained both public C symbols. The Windows test suite and Clippy passed, and a cold Sideswipe launch reached its first swap. This smoke test ran alongside a development build and supplies a startup check only.
- [ ] **Localization and file matching** — `luna_unicode.*`, `unicode/`, `dvm/calendar.c`, `dvm/charset.c`, `dvm/regex.c`, and the locale/calendar tables in `dvm/`. Preserve generated data, locale/time zone behavior, charset streaming, and matching semantics.
- [x] [Windows epoll watch list and readiness](lunaria-source/src/lunaria_windows_poll.rs) in Lunaria `ea5ebae`. The host fixture covers edge triggering, one-shot rearming, duplicated descriptions, bounded result buffers, and Winsock loopback. The C descriptor table still handles descriptor lookup, waits, and wakeups.
- [x] [Windows socket-option translation](lunaria-source/src/luna_windows_socket_options.rs) and [Android Java pathname handling](lunaria-source/src/luna_java_path.rs) in Lunaria `1a0e365`. The Windows fixture passed UDP reuse and multicast checks against Winsock through the Rust mapping. Java path normalization and resolution matched the previous C routines in 40,000 comparisons, including raw pathname bytes.
- [ ] **Host system and files** — `lunaria_os.h`, `lunaria_file.*`, `lunaria_windows.c`, `lunaria_linux.c`, `lunaria_mac.c`, and Windows poll/socket headers. Start with Windows and track Linux/macOS parity. Cover file identity, long paths, rename retries, mapping, sockets, timing, and host event handling.
- [x] [System CA bundle and certificate cache](lunaria-source/src/luna_certs.rs) in Lunaria `76c8801`. Removed `luna_certs.c`. OpenSSL supplies the existing certificate parsing and subject hashes through the C adapter. Windows comparison runs processed 117 certificates twice, producing 468 matching cache files, and covered suffix collisions.
- [ ] **Browser, IPC, and platform integrations** — migrate the Android browser caller, remaining `luna_epic_browser.h` declarations, `luna_process_ipc*`, `webview_cdp*`, `luna_google.h`, `lunaria_vpn*`, and `dvm/dvm_vpn_windows.h`. Verify browser sign-in and return, the WebView and IPC paths, certificate loading, and platform service behavior.

### Graphics, input, and media

- [x] [Window aspect parsing and fitting](lunaria-source/src/luna_window_fit.rs) in `b49ce93` / `0dddba9`. The C ABI test passed for centered fitting, invalid dimensions, malformed ratios and large products.
- [x] [Presentation pacing and frame metrics](lunaria-source/src/luna_present.rs) and [Windows high-resolution timers](lunaria-source/src/luna_windows_timer.rs) in Lunaria `86234a6`. The Rust port owns advertised refresh parsing, direct pacing, swap interval batches and the Windows relative timer used by presentation and guest sleeps. The C ABI fixture matched the prior calculation for 30,000 swaps and 600 batches. Both the Windows high-resolution wait and its standard fallback ran successfully. `LUNARIA_TRACE_PRESENT=1` splits presentation time into the phases described in [DIAGNOSTICO.md](DIAGNOSTICO.md).

  The Windows x64 runtime and analyzer passed an APK startup check with 315 direct presents at 768 × 576 on the RTX 3050 with ANGLE D3D11. The stage p95 values were 0.170 ms for preparation, 0.001 ms for pacing, 0.118 ms inside EGL and 0.001 ms to reacquire the execution lock. These samples include startup and scene loading. Sustained training FPS remains unverified.

- [ ] **Windowing and presentation** — `luna_compositor.c`, `luna_boot.*`, `luna_overlay.c`, `luna_window_fit.h`, `luna-ui/`, and presentation logic in `arm_exec.cpp`. Preserve direct and composited output, GPU selection and WARP, resize/aspect behavior, FPS targets, and render statistics. Replace the C Luna UI/CSS/window code used by the runtime and account for its platform adapters, demos, and bundled image/font code.
- [ ] **Graphics command paths** — `luna_vulkan*`, `lib/gl_batch.h`, `lib/inc/gl.c`, and the EGL/GLES paths in `arm_exec.cpp`. Cover command dispatch, batching, shader/program caching, buffer and texture uploads, and ordering across guest render threads. Compare frame output and presentation costs.
- [x] [Host ASTC decode integration](lunaria-source/src/luna_astc.rs) in Lunaria `76c8801`. Removed `luna_astc.cpp`. Rust owns block validation, per-thread contexts, layered decoding and CPU-based selection. Windows tests passed with the portable and SSE4.1 decoders. ANGLE D3D11 readback verified the upload and restoration of PBO and unpack state.

  The full Windows x64 build passed. A cold Sideswipe launch reached its first swap and logged selection of the SSE4.1 decoder. This check covers startup.
- [ ] **ASTC decode and upload** — `luna_astc.h`, `luna_astc_upload.h`, and [astc-encoder](astc-encoder). Replace the vendored codec itself with Rust and preserve the baseline CPU fallback and capability-selected SSE4.1 behavior or equivalent. Compare decoded output, upload correctness, and decode time. Remove the vendored encoder, CLI, and tools from the project once their required uses and tests have replacements.
- [ ] **Android drawing and image decoding** — `dvm/dvm_graphics.h`, `dvm/dvm_path.c`, `luna_poly_ops.h`, related graphics/view headers, and `simplewebp.h`. Verify raster output, paths, text, image decoding, and render jobs.
- [ ] **Input** — `luna_input.c`, `luna_ime.c`, `luna_qfkey.*`, `luna_gamepad.h`, `luna_sdl_gamepad.h`, and guest input paths in `arm_exec.cpp`. Verify SDL3 and Windows controller fallback, remapping, combined keyboard/controller actions, touch/motion, and input latency.
- [x] [AAudio stream core](lunaria-source/src/luna_aaudio.rs) in Lunaria `ea5ebae`. The host fixture passed callback timing and restart, PCM conversion, resampling, queue preview and consumption across the C++ ABI. Guest dispatch and host sink integration remain in the audio and media work below.
- [ ] **Audio and media** — `aaudio_stream.h`, `alsa.h`, `luna_media_codec.h`, `dvm/dvm_media.*`, `dvm/dvm_videoview.h`, `lib/stb_vorbis.*`, `lib/inc/opensles.c`, `lib/inc/mediandk.c`, and audio code in `arm_exec.cpp`. Preserve playback clocks, buffering, codec/extractor behavior, Vorbis decode, and the Windows audio backend. Measure underruns and A/V sync.
- [ ] **Sideswipe-specific runtime behavior** — cover the profile, presentation timing, and game-state events emitted by the runtime across the ports above. Verify a full session from startup and sign-in through training, an online match, and clean exit. Confirm that render-statistics mods and Discord activity still receive their runtime data.

## Native dependencies and portable build

### Windows inventory at `b49ce93`

The subsequent Rust static library in `56c29e5` / `574352a` adds Windows synchronization, bcryptprimitives and userenv imports. The portable runtime still uses the native libraries below.

The Windows x64 UCRT64 build with Lunaria `ea5ebae` retained both binary128 exports. Compared with the previously packaged runtime used in the startup smoke test, its only new direct DLL imports were the Windows system libraries `api-ms-win-core-synch-l1-2-0.dll`, `bcryptprimitives.dll`, and `userenv.dll`. The full Windows runtime suite passed, including temporary Epic protocol registration, delivery, cleanup and acknowledgement timeout. Linux and macOS builds remain to be verified.

Lunaria `1a0e365` retained the ARM lock, initial stack and Java pathname exports on Windows x64. Its direct DLL import set matched the preceding Rust build. The Windows runtime suite and Clippy passed.

The original and mixed runtimes have the same direct DLL names according to UCRT64 `objdump -p`. Both import SDL3, GLFW, EGL, GLESv2, DXGI, OpenSSL 4 (SSL and crypto), libz-1, libsystre, libstdc++, libgcc and libwinpthread in addition to Windows system APIs. The packaged GLESv2 also imports zlib1. The regex dependency chain runs from libsystre through libtre and libintl to libiconv. OpenH264 and the SSE4.1 ASTC DLL are loaded dynamically by [media](lunaria-source/src/dvm/dvm_media.c) and [ASTC](lunaria-source/src/luna_astc.rs). Keep these in the payload during migration.

The four ELF64 AArch64 files under `syslib-arm64` and the framework resource table matched the local `lunaria-2026-12-12-windows-x86_64.zip` by SHA-256. The [Makefile](lunaria-source/Makefile) describes SDK build-tools Bionic libc/libm and NDK-linked zlib and guest shims. The [framework installer](lunaria-source/scripts/install-framework.py) uses Android SDK Platform 31. The exact SDK/NDK used to produce the downloaded binaries has not been independently established.

| Portable file | SHA-256 |
| --- | --- |
| libc-pure.so | `DBA9E91341C1AC3213F939E8EA796C2EF08E8CEB8C46A2C33919902B7BDF66F6` |
| libm.so | `06058AF55FC85804D8A5F9B7B38EF726E22953E0A79B3B59CBCFAD490872DA85` |
| libz.so | `C2A3EAED6502A167CCBA845DF48C39B87636458D1DF44B7F8928E459C03BEFB0` |
| liblunaria_guest.so | `7F9E2F8F176E69BCA56D2BBE8466A24194654F9CEE99A0F3D7F066EB88636E1B` |
| runtime/framework-res/resources.arsc | `F996230D8C379BD6660704A50CDE5626D57BC18B5F3A278316CFD721B52D8FDA` |

### Remaining work

- [ ] **Dynarmic** — replace [the vendored C++ JIT](lunaria-source/dynarmic) with a Rust implementation after measuring guest execution and JIT compilation separately. Cover A32/A64 decoding, IR and optimization, register allocation, code emission and caching, and the existing host backends. Verify the Windows x86-64 path first. Retire the vendored assembler/disassembler and helper dependencies with it, including fmt, mcl, Xbyak, Zydis/Zycore, the other host backends' dependencies, and the native tests.
- [ ] **Window, graphics, and controller dependencies** — audit SDL3, GLFW, and ANGLE (`libEGL.dll` and `libGLESv2.dll`), plus the Makefile's Linux/macOS dependencies. Track which uses can move to Rust while preserving renderer and controller support. Record platform APIs used through FFI and verify any third-party library still required by the Go launcher.
- [ ] **System, codec, and compression dependencies** — audit OpenH264, zlib, OpenSSL, regex/charset libraries, and MinGW runtime DLLs against actual binary imports. Replace or remove runtime-owned native dependencies where compatibility allows and record any remaining external requirement. Include [toolchain-include/elf.h](toolchain-include/elf.h), the local `gnurx-compat/` tooling, and platform-specific shim headers in the build audit.
- [ ] **Android payload** — inventory bundled ARM64 `libc-pure.so`, `libm.so`, and `libz.so`, plus framework resources. Record their provenance and compatibility requirements before deciding whether to replace any guest binaries. Keep the APK supplied by the user and verify existing data and cached installations across migration.
- [ ] **Build and packaging** — switch the native targets in [build-lunaria.sh](build-lunaria.sh), [the Lunaria Makefile](lunaria-source/Makefile), and [Build-Portable.ps1](Build-Portable.ps1) as Rust targets land. Check [Install-SideswipeRuntime.ps1](Install-SideswipeRuntime.ps1), [Run-Sideswipe.ps1](Run-Sideswipe.ps1), and [Lunaria's packaging scripts](lunaria-source/scripts) too. Keep the embedded runtime layout and Git version stamping. Check Windows imports and the portable payload on a clean machine, and retain licenses for shipped code and assets.

## Tests and cleanup

- [ ] Port or replace [Lunaria's native tests](lunaria-source/test) and the native parts of the Makefile test matrix. Keep coverage for guest ABI, JIT/Dalvik/JNI, ASTC decode/upload, audio clocks, input, window sizing, files, polling, sockets, browser return, and long-running sessions. Check that [test-runtime.ps1](tests/test-runtime.ps1) exercises the Rust code as each port lands.
- [x] [Winsock UDP option test](lunaria-source/src/luna_windows_socket_options.rs) in Lunaria `76c8801`. Removed `sideswipe_socket_options_test.cpp`. Cargo verifies the guest mapping against a live Winsock socket, including reuse, multicast loopback and TTL.
- [x] [Rust launcher probe](tests/launcher_probe.rs) in `b49ce93`. [test-launcher.ps1](tests/test-launcher.ps1) and `go test ./cmd/sideswipe/... ./assets` passed, including the APK argument, working directory, environment and exit code 37.
- [x] [Rust GLES probes](tests/gles_probe.rs) in `b49ce93`, wired into [test-astc.sh](test-astc.sh). On ANGLE D3D11 with RTX 3050 both versions reported GL_INVALID_OPERATION for core indexed blending, EXT/OES RGBA (127, 0, 128, 255) and a verified texture-buffer readback. Retired timecheck.c because [the timezone suite](lunaria-source/test/sideswipe_timezone_test.c) covers UTC/local conversions, Tokyo offsets and DST transitions.
- [ ] Update remaining source generators, export tooling and native fixtures as their replacements land.
- [ ] Re-run the baseline after each performance-sensitive cutover. Record the before/after results with the commits, using the same settings for both builds. Check gameplay and frame-time regressions alongside throughput.
- [ ] Before closing the migration, rescan both Git trees for C/C++ sources, implementation headers, and generators. Check build inputs and native imports for the shipped runtime, guest libraries, and helper. Record any external libraries or platform interfaces the portable build still requires.
