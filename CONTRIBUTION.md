# Building RLSSDesk

> This is the minimum instructions, but I need to improve the developer docs of this project. Soon I'll rewrite this. - Atte: KL

RLSSDesk has a Go launcher, a modified Lunaria runtime in `src/`, and an ASTC
decoder. The portable build brings all three together for Windows x64. Start
at the repository root in PowerShell; the paths below are relative to it.

## Linux (Arch Linux)

Linux support is under development; a working game build and Epic sign-in are
not yet verified. Install the tools used for the native build with:

```sh
sudo pacman -S --needed glfw-wayland boost clang ninja vulkan-headers xdg-utils python
```

The runtime build also requires Git, Bun, Python, C and C++ build tools,
CMake, pkgconf, curl, unzip, bzip2, Wayland, OpenGL ES, EGL, ALSA, OpenSSL,
libbsd and libunwind. Initialize the dependencies with
`git submodule update --init --recursive`.
For Android guest libraries, place the Linux Android NDK under
`requirements/android-ndk/`; see [requirements/README.md](requirements/README.md).

The experimental development scripts are:

```sh
./build.sh                         # JOBS=2 ./build.sh to allow two build jobs
./test.sh
./Run-Sideswipe.sh                 # optional APK path as first argument
./Run-Training.sh                  # optional .rlssmap path as first argument
```

The default APK is `RL_Sideswipe.apk` in the repository root. Set `RLSS_APK`
to use another APK for training. Normal game data defaults to
`RLSSDesk-data/linux/`; set `LUNARIA_DATA_ROOT` to use another location.
Training uses isolated offline data under `.cache/linux/rlssmap-data/`. The
APK extraction cache defaults to `.cache/linux/apk-cache/` instead of using
RAM-backed temporary storage; override it with `LUNARIA_CACHE_DIR`. The first
build downloads Android and OpenH264 runtime assets and may take
considerable time and memory.

Epic sign-in opens the system's default browser and uses a temporary XDG
protocol handler to return to the game. If a handler is already registered,
or the desktop cannot safely register one, it falls back to the integrated
browser. The browser return still needs an end-to-end Linux sign-in test.

## Publishing a release

1. Move the relevant entries from **Unreleased** in [CHANGELOG.md](CHANGELOG.md) into a version heading such as `## [v0.16.0-beta]`.
2. Set the same version in `src/version.json` and commit the release changes.
3. Create and push a matching annotated tag to the official repository. Add `Release-Branch: <branch>` to the tag annotation so the launcher can show the source branch in its version. The launcher also shows the short commit hash.

GitHub Actions builds the portable Windows executable and publishes the tagged
changelog section with `RLSSDesk.exe`. Beta tags publish as normal GitHub
releases and are available through **Update** and **Versions manager**.

## What you need

- Git and Go 1.26 or newer on `PATH` (see `go.mod` for the current Go version).
- A recursive clone so the dependency submodules (`astc-encoder` and `sdl3`)
  are initialized: `git clone --recursive <repo>` (existing clones:
  `git submodule update --init --recursive`).
- MSYS2 installed normally on the system, with the UCRT64 toolchain (default
  `C:\msys64`; override the location with the `MSYS2_ROOT` environment
  variable).
- The `src/` source tree and `src/toolchain-include/`. The pinned `sdl3`
  submodule at `src/dependencies/sdl3/` (commit
  `4efb4a0d95e8187a77f2574d197e6843e483c5bf`, release-3.4.22) is built from
  source. The ASTC source is the pinned submodule at
  `src/dependencies/astc-encoder/` (commit
  `506714d329c53eeb0904fa1cfb41910e184f4a99`).
- An Android NDK under `requirements/android-ndk/` (the extracted
  `android-ndk-rXX/` folder or an `android-ndk-*.zip`; `build.ps1` extracts the
  zip and removes it afterwards), or another location passed with `-Ndk` or the
  `LUNARIA_ANDROID_NDK` environment variable. Only the NDK is needed — not an
  Android SDK. See `requirements/README.md`.
- Internet access for Go modules and the runtime downloads (OpenH264, Android
  framework resources, build-tools guest libs), unless they are already cached
  under `.cache/` or `src/runtime/` / `src/syslib-arm64/`.

### Set up MSYS2

Install [MSYS2](https://www.msys2.org/) in the default location (or set
`MSYS2_ROOT` to its directory) and update it using its installation
instructions. In the MSYS2 UCRT64 shell, install the build tools and libraries
used by the project (also documented in `requirements/README.md`):

```sh
pacman -S --needed make ca-certificates curl unzip bzip2 \
  mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-cmake \
  mingw-w64-ucrt-x86_64-ninja mingw-w64-ucrt-x86_64-pkgconf \
  mingw-w64-ucrt-x86_64-glfw mingw-w64-ucrt-x86_64-angleproject \
  mingw-w64-ucrt-x86_64-openssl mingw-w64-ucrt-x86_64-zlib \
  mingw-w64-ucrt-x86_64-libsystre mingw-w64-ucrt-x86_64-libtre \
  mingw-w64-ucrt-x86_64-python mingw-w64-ucrt-x86_64-boost \
  mingw-w64-ucrt-x86_64-vulkan-headers mingw-w64-ucrt-x86_64-ca-certificates
```

Use UCRT64 consistently: the build links its compiler and libraries, and the
portable package includes DLLs and certificates from the system MSYS2 UCRT64
installation. The local `Run-Sideswipe.ps1` also requires that directory and
its certificate bundle. `gnurx-compat/` is an extracted local package; the
current build script does not reference it.

### Why is an Android NDK needed?

`src/` contains the modified source. The build compiles `lunaria.exe` and
`lunaria-epic-return.exe` into `.cache/lunaria/`, and fetches/compiles the
runtime assets it ships with the game:

- `runtime/openh264.dll` (Cisco OpenH264 binary)
- `runtime/framework-res/` (Android SDK Platform 31 resources)
- `syslib-arm64/libm.so` and `libc-pure.so` (Google build-tools guest libs)
- `syslib-arm64/libz.so` and `liblunaria_guest.so` (compiled from `src/lib/guest.c`
  and the NDK sysroot `libz.a`)

The last two need an AArch64 Android compiler, which is what the NDK provides.
Everything else is downloaded automatically or copied from the MSYS2 UCRT64
installation (GLFW, ANGLE, OpenSSL and zlib DLLs). No Android SDK is required.

## Build the portable launcher

```powershell
./build.ps1
```

The script builds SDL3 from the `src/dependencies/sdl3/` submodule into
`.cache/sdl3/` (no download), builds ASTC from the
`src/dependencies/astc-encoder/` submodule into `.cache/astc-encoder/`, and
builds Lunaria via `scripts/build-lunaria.sh` into `.cache/lunaria/`. The same
script fetches/compiles the runtime assets into `src/runtime/` and
`src/syslib-arm64/` when they are missing, then `build.ps1` builds the Go
launcher with CGO. It checks that Lunaria imports SDL3 before packaging. The
result is `dist/RLSSDesk.exe`, with the example mod in `dist/mods/`, and a
fresh local runtime staged under `.cache/dev-runtime/`.

To use an NDK in another location:

```powershell
./build.ps1 -Ndk 'C:\path\to\android-ndk-r30'
```

By default `build.ps1` reuses the cached Lunaria, SDL3, ASTC and runtime
asset outputs in `.cache/`, `src/runtime/` and `src/syslib-arm64/` and only
builds missing dependencies. Pass `--build-lunaria`, `--build-sdl3` or
`--build-astc-encoder` to force rebuilding a dependency. The package embeds a
version from `src/version.json`, the Git branch and the current commit. The
game APK and local game data are not included; select an ARM64 Sideswipe APK
when running the launcher.

`.cache/` holds the Lunaria, SDL3, ASTC and runtime download caches, the
staged dev runtime, and the Go build and module caches. These can be recreated,
though the next build may need downloads.

## Local runtime and checks

`./Run-Sideswipe.ps1` runs the local runtime staged at `.cache/dev-runtime/`
(updated by `build.ps1`) and expects `RL_Sideswipe.apk` at the repository root;
it is separate from the portable launcher workflow.

Run the full test suite from PowerShell:

```powershell
./test.ps1
```

It runs the Go unit tests, the launcher and runtime tests, and the ASTC tests
(through MSYS2 UCRT64) in one pass and prints a per-phase summary. Pass
`-NoAstc` (or `--no-astc`) to skip the slower ASTC phase. The launcher and
runtime tests can still be run individually:

```powershell
./tests/test-launcher.ps1
./tests/test-runtime.ps1
```

Both use the system MSYS2 UCRT64 tools. The runtime tests use the SDL3 build
in `.cache/sdl3/`. The ASTC tests can be run standalone with
`scripts/test-astc.sh` inside MSYS2 UCRT64. See [README.md](README.md) for
launcher usage and [docs/README.md](docs/README.md) for current runtime
limitations.
