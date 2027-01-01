# Requirements

This directory holds local build requirements that are not committed to Git.

## MSYS2 UCRT64 toolchain

Install MSYS2 normally (default `C:\msys64`; override with the `MSYS2_ROOT`
environment variable if installed elsewhere). The PowerShell scripts use that
system installation, not a `msys64/` directory inside the repository.

Run inside the MSYS2 UCRT64 shell:

```sh
pacman -S --needed make ca-certificates curl unzip bzip2 \
  mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-cmake \
  mingw-w64-ucrt-x86_64-ninja mingw-w64-ucrt-x86_64-pkgconf \
  mingw-w64-ucrt-x86_64-glfw mingw-w64-ucrt-x86_64-angleproject \
  mingw-w64-ucrt-x86_64-openssl mingw-w64-ucrt-x86_64-zlib \
  mingw-w64-ucrt-x86_64-libsystre mingw-w64-ucrt-x86_64-libtre \
  mingw-w64-ucrt-x86_64-python mingw-w64-ucrt-x86_64-boost \
  mingw-w64-ucrt-x86_64-vulkan-headers \
  mingw-w64-ucrt-x86_64-ca-certificates
```

`build.ps1` checks for the fetch tools (`curl`, `unzip`, `bunzip2`, `python3`)
and runs `pacman -S --needed --noconfirm` for any missing package when
`pacman` is available.

## Android NDK

The build fetches and compiles the Lunaria runtime assets from `src/`: it
downloads `runtime/openh264.dll` (Cisco OpenH264), `runtime/framework-res/`
(Android SDK Platform 31) and the guest AArch64 `libm`/`libc` (Google build-tools).
The remaining guest libraries (`syslib-arm64/libz.so` and
`syslib-arm64/liblunaria_guest.so`) are compiled with an Android NDK; no full
Android SDK installation is needed.

Place the NDK under `requirements/android-ndk/` in either form:

- the extracted `android-ndk-rXX/` directory (or its `toolchains/` tree), or
- the `android-ndk-rXX-windows.zip` archive. `build.ps1` extracts it with the
  Windows `tar` tool, verifies `clang.exe` and the sysroot `libz.a`, and then
  deletes the zip to save space.

For Linux x86_64, the runtime Makefile defaults to NDK r27c. Download and
extract the Linux archive under the same directory:

```sh
mkdir -p requirements/android-ndk
curl -fLO --output-dir requirements/android-ndk https://dl.google.com/android/repository/android-ndk-r27c-linux.zip
unzip -q requirements/android-ndk/android-ndk-r27c-linux.zip -d requirements/android-ndk
export LUNARIA_ANDROID_NDK="$PWD/requirements/android-ndk/android-ndk-r27c"
```

The Linux NDK contains `toolchains/llvm/prebuilt/linux-x86_64/bin/clang` and
the AArch64 Android sysroot. It is separate from the Windows NDK.

The current NDK LTS is r30:

- Downloads: https://developer.android.com/ndk/downloads
- Windows x86_64: https://dl.google.com/android/repository/android-ndk-r30-windows.zip

The NDK must include `toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe`,
`ld.lld.exe` and `sysroot/usr/lib/aarch64-linux-android/libz.a`.

To use an NDK from another location, pass `-Ndk <path>` to `build.ps1` or set
the `LUNARIA_ANDROID_NDK` environment variable.

The downloaded pieces are cached under `.cache/` (`msys-build/` and
`lunaria/platform-31_r01.zip`) and the generated runtime assets live in
`src/runtime/` and `src/syslib-arm64/`. Host DLLs (GLFW, ANGLE, OpenSSL, zlib)
are copied from the MSYS2 UCRT64 installation.
