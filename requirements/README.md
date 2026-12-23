# Requirements

This directory holds local build requirements that are not committed to Git.

## Lunaria runtime

`build.ps1` and `Run-Sideswipe.ps1` consume a Lunaria Windows x86_64 runtime
from `requirements/lunaria/lunaria-2026-12-12-windows-x86_64/`.

Obtain it from the official Lunaria project:

- Download a Windows x86_64 release from https://github.com/yui0/lunaria and
  extract it under `requirements/lunaria/`.
- Or build the distribution from the Lunaria source tree using its own
  `make dist` pipeline.

The runtime must include the host graphics/crypto DLLs, `runtime/openh264.dll`,
`runtime/framework-res/`, `syslib-arm64/`, and the accompanying licenses used
by `build.ps1` when assembling `cmd/sideswipe/payload/runtime.zip`.

The build script does not generate this directory; it only compiles
`lunaria.exe` and `lunaria-epic-return.exe` from `src/` into that packaging
step. You can pass another location with `build.ps1 -Runtime <path>`.
