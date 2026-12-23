# Requirements

This directory holds local build requirements that are not committed to Git.

## MSYS2 UCRT64 toolchain

Install MSYS2 normally (default `C:\msys64`; override with the `MSYS2_ROOT`
environment variable if installed elsewhere). The PowerShell scripts use that
system installation, not a `msys64/` directory inside the repository.

Run inside the MSYS2 UCRT64 shell:

```sh
pacman -S --needed make ca-certificates \
  mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-cmake \
  mingw-w64-ucrt-x86_64-ninja mingw-w64-ucrt-x86_64-pkgconf \
  mingw-w64-ucrt-x86_64-glfw mingw-w64-ucrt-x86_64-angleproject \
  mingw-w64-ucrt-x86_64-openssl mingw-w64-ucrt-x86_64-zlib \
  mingw-w64-ucrt-x86_64-libsystre mingw-w64-ucrt-x86_64-libtre \
  mingw-w64-ucrt-x86_64-python mingw-w64-ucrt-x86_64-boost \
  mingw-w64-ucrt-x86_64-vulkan-headers \
  mingw-w64-ucrt-x86_64-ca-certificates
```

## Lunaria runtime

`build.ps1` and `Run-Sideswipe.ps1` consume a Lunaria Windows x86_64 runtime
from `requirements/lunaria-optional-build/` (the runtime files sit directly
inside that directory).

Obtain it from the official Lunaria project:

- Download a Windows x86_64 release from https://github.com/yui0/lunaria and
  extract it under `requirements/lunaria-optional-build/`.
- Or build the distribution from the Lunaria source tree using its own
  `make dist` pipeline.

The runtime must include the host graphics/crypto DLLs, `runtime/openh264.dll`,
`runtime/framework-res/`, `syslib-arm64/`, and the accompanying licenses used
by `build.ps1` when assembling `cmd/sideswipe/payload/runtime.zip`.

The build script does not generate this directory; it packages `lunaria.exe`
and `lunaria-epic-return.exe` built into `.cache/lunaria/` in that packaging
step. You can pass another location with `build.ps1 -Runtime <path>`.
