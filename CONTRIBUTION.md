# Building RLSSDesk on Windows

RLSSDesk has a Go launcher, a modified Lunaria runtime, and an ASTC decoder.
The portable build brings all three together for Windows x64. Start at the
repository root in PowerShell; the paths below are relative to it.

## What you need

- Git and Go 1.26 or newer on `PATH` (see `go.mod` for the current Go version).
- MSYS2 installed at `msys64/` in the repository root, with the UCRT64
  toolchain. The scripts use this exact path, even if you have MSYS2 installed
  elsewhere.
- The checked-out `lunaria-source/` and `astc-encoder/` source trees, including
  their dependencies, plus `toolchain-include/`.
- A Windows x86-64 Lunaria runtime at
  `lunaria/lunaria-2026-12-12-windows-x86_64/`, or another runtime passed to
  the build with `-Runtime`. This directory is local and ignored by Git.
- Internet access for Go modules and the first SDL3 download, unless they are
  already cached.

### Set up MSYS2

Install [MSYS2](https://www.msys2.org/) at `<repository>\msys64` and update it
using its installation instructions. In the MSYS2 UCRT64 shell, install the
build tools and libraries used by the current workspace:

```sh
pacman -S --needed make ca-certificates \
  mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-cmake \
  mingw-w64-ucrt-x86_64-ninja mingw-w64-ucrt-x86_64-pkgconf \
  mingw-w64-ucrt-x86_64-glfw mingw-w64-ucrt-x86_64-angleproject \
  mingw-w64-ucrt-x86_64-openssl mingw-w64-ucrt-x86_64-zlib \
  mingw-w64-ucrt-x86_64-libsystre mingw-w64-ucrt-x86_64-libtre
```

Use UCRT64 consistently: the build links its compiler and libraries, and the
portable package includes DLLs and certificates from `msys64/ucrt64/`. The
local `Run-Sideswipe.ps1` also requires that directory and its certificate
bundle. `gnurx-compat/` is an extracted local package; the current build script
does not reference it.

### Why do I need both Lunaria directories?

`lunaria-source/` contains the modified source and produces
`lunaria.exe` and `lunaria-epic-return.exe`. The build does not create every
file needed to run the game: `Build-Portable.ps1` also copies graphics and
crypto DLLs, `runtime/openh264.dll`, `runtime/framework-res/`,
`syslib-arm64/` libraries and licenses from the separate `lunaria/` runtime.
Keep a compatible Windows runtime there, with its original directory layout.
The script reports missing files while assembling the package. A source tree
alone is not enough for the current portable build.

## Build the portable launcher

```powershell
./Build-Portable.ps1
```

The script downloads SDL3 3.4.22 into `.deps/` if needed and checks the
archive's SHA-256, builds ASTC and Lunaria, then builds the Go launcher with
CGO. It checks that Lunaria imports SDL3 before packaging. The result is
`dist/RLSSDesk.exe`, with the example mod in `dist/mods/`.

To use a runtime in another location:

```powershell
./Build-Portable.ps1 -Runtime 'C:\path\to\lunaria-runtime'
```

`-SkipLunariaBuild` reuses existing Lunaria and ASTC build outputs; use it only
when those outputs are already up to date. The package embeds a version from
`METADATA.json`, the Git branch and the current commit. The game APK and local
game data are not included; select an ARM64 Sideswipe APK when running the
launcher.

`.deps/` also holds Go build and module caches. These can be recreated, though
the next build may need downloads. `cache/` is for local saved tools and
archives; the build does not use it automatically.

## Local runtime and checks

After building, `./Install-SideswipeRuntime.ps1` copies the new Lunaria
executables and supporting files into the default `lunaria/` runtime. Close the
game first. `./Run-Sideswipe.ps1` runs that local runtime and expects
`RL_Sideswipe.apk` at the repository root; it is separate from the portable
launcher workflow.

Run the local checks from PowerShell:

```powershell
./tests/test-launcher.ps1
./tests/test-runtime.ps1
```

Both use the workspace's UCRT64 tools. The runtime tests also use the SDL3
files in `.deps/` where applicable. See [README.md](README.md) for launcher
usage and [DIAGNOSTICO.md](DIAGNOSTICO.md) for current runtime limitations.
