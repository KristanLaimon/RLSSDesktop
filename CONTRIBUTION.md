# Building RLSSDesk on Windows

RLSSDesk has a Go launcher, a modified Lunaria runtime in `src/`, and an ASTC
decoder. The portable build brings all three together for Windows x64. Start
at the repository root in PowerShell; the paths below are relative to it.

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
- A Windows x86-64 Lunaria runtime at
  `requirements/lunaria-optional-build/`, or another runtime passed to the
  build with `-Runtime`. This directory is local and ignored by Git; obtain
  the official Lunaria release or build it with Lunaria's own distribution
  pipeline. See `requirements/README.md`.
- Internet access for Go modules, unless they are already cached.

### Set up MSYS2

Install [MSYS2](https://www.msys2.org/) in the default location (or set
`MSYS2_ROOT` to its directory) and update it using its installation
instructions. In the MSYS2 UCRT64 shell, install the build tools and libraries
used by the project (also documented in `requirements/README.md`):

```sh
pacman -S --needed make ca-certificates \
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

### Why do I need both `src/` and `requirements/lunaria-optional-build/`?

`src/` contains the modified source. The build writes `lunaria.exe` and
`lunaria-epic-return.exe` to `.cache/lunaria/`. The build does not create every file needed to run
the game: `build.ps1` also copies graphics and crypto DLLs,
`runtime/openh264.dll`, `runtime/framework-res/`, `syslib-arm64/` libraries and
licenses from the separate Lunaria runtime in `requirements/lunaria-optional-build/` (or the
path passed with `-Runtime`). Keep a compatible Windows runtime there with its
original directory layout. The script reports missing files while assembling
the package. A source tree alone is not enough for the current portable build.

## Build the portable launcher

```powershell
./build.ps1
```

The script builds SDL3 from the `src/dependencies/sdl3/` submodule into
`.cache/sdl3/` (no download), builds ASTC from the
`src/dependencies/astc-encoder/` submodule into `.cache/astc-encoder/`, and
builds Lunaria via `scripts/build-lunaria.sh` into `.cache/lunaria/`, then
builds the Go launcher with CGO. It checks that Lunaria imports SDL3 before
packaging. The result is `dist/RLSSDesk.exe`, with the example mod in
`dist/mods/`.

To use a runtime in another location:

```powershell
./build.ps1 -Runtime 'C:\path\to\lunaria-runtime'
```

By default `build.ps1` reuses the cached Lunaria, SDL3 and ASTC outputs in
`.cache/` and only builds missing dependencies. Pass `--build-lunaria`,
`--build-sdl3` or `--build-astc-encoder` to force rebuilding a dependency. The
package embeds a version from `src/version.json`, the Git branch and the
current commit. The game APK and local game data are not included; select an
ARM64 Sideswipe APK when running the launcher.

`.cache/` holds the Lunaria, SDL3 and ASTC build outputs plus the Go build
and module caches. These can be recreated, though the next build may need
downloads.

## Local runtime and checks

`./Run-Sideswipe.ps1` runs the local runtime under `requirements/lunaria-optional-build/` and
expects `RL_Sideswipe.apk` at the repository root; it is separate from the
portable launcher workflow. Put the newly built `lunaria.exe`,
`lunaria-epic-return.exe` from `.cache/lunaria/` and required support files into that runtime
directory yourself when updating it.

Run the local checks from PowerShell:

```powershell
./tests/test-launcher.ps1
./tests/test-runtime.ps1
```

Both use the system MSYS2 UCRT64 tools. The runtime tests use the SDL3 build
in `.cache/sdl3/`. The ASTC tests can be run with
`scripts/test-astc.sh` inside MSYS2 UCRT64. See [README.md](README.md) for
launcher usage and [docs/README.md](docs/README.md) for current runtime
limitations.
