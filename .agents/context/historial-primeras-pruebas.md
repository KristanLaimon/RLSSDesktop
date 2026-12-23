## Early testing history

The instructions and errors below come from earlier builds.

The local APK is `com.Psyonix.RL2D`, version 1.12.5 (504379), ARM64 and Unreal Engine 4; it includes `assets/main.obb.png`. It was tested with the Windows Lunaria distribution 2026-12-12 and ANGLE D3D11 on NVIDIA.

The normal run kept consuming CPU after loading `liblunaria_guest.so`, without loading `libUE4.so`. Disabling that library advanced to `GameActivity` and UE4 native initialization, but the process ended with an invalid access (`0xC0000005`). The game screen, authentication, controls and performance were never verified.

To reproduce the second test from PowerShell:

```powershell
Set-Location requirements/lunaria/lunaria-2026-12-12-windows-x86_64
$env:LUNARIA_GUEST_LIBC = '0'
./lunaria.exe ../../../RL_Sideswipe.apk
```

The trace also shows attempts to create directories under `base.apk`, and Firebase TLS verification failures. These are observed problems; they have not been shown to cause the invalid access. The path mapping needs to be investigated and a trace of the native crash obtained; do not disable TLS verification as a solution.

`Run-Sideswipe.ps1` prepares the test options, the local certificate and the paths of the current executable. `tests/test-launcher.ps1` checked it with a local simulated executable: paths, environment, restoration of the environment and directory, exit code, and rejection of a missing certificate. The test did not run the APK and does not guarantee the game is playable. The network test was resumed after receiving authorization for the game services.

Details of the local runs are in `sideswipe-run.log` and `sideswipe-no-guest-libc.log`. Lunaria is cross-platform, but this test was performed on Windows only.
