## Epic sign-in

Press **Sign in with Epic Games** and complete the sign-in in the new tab. If Windows asks for permission to open `lunaria-epic-return.exe`, accept once. Leave the game open. Each retry needs its own tab.

The launcher sets `LUNARIA_EPIC_BROWSER` and `LUNARIA_EPIC_RETURN`. The integration uses the protocol declared by the APK, registers it temporarily in the Windows profile and delivers the response to `EOSAuthHandlerActivity`. It does not replace existing associations. The association is removed when the response is received, on a normal close, or when the ten-minute deadline expires while the game is running. Do not share the URL or the browser codes.

In the test on December 19, 2026, the browser returned control to the game. The log showed `LoggedIn` and the loading of `Map_MainMenu`. The player confirmed the sign-in.

Building with `scripts/build-lunaria.sh` produces two executables in `.cache/lunaria`. Packaging with `./build.ps1` takes them from there. Local tests are run with `./tests/test-launcher.ps1` and `./tests/test-runtime.ps1`; the ASTC test with `scripts/test-astc.sh`.
