## Go launcher and controller

Build with `go build -o Sideswipe.exe ./cmd/sideswipe` and open `Sideswipe.exe` from the project root. The launcher opens its interface in the local browser and lets you search for controllers, select one, or use automatic detection. The controller graphic comes from WinControllerNativeMapper. Controls are delivered as Android controller events and Sideswipe decides which action each button corresponds to.

On Linux build with `go build -o Sideswipe ./cmd/sideswipe` and pass `-lunaria /path/to/executable` if the Linux runtime is outside `lunaria/linux-x86_64`. Use the APK from the root. The launcher can be built for both systems. The runtime and graphics libraries must match the host system.

The FPS target accepts values from 30 to 180, defaulting to 60. The launcher synchronizes Sideswipe's setting with the refresh rate that Lunaria announces on the virtual display, Choreographer and EGL. Above 60 FPS, direct EGL presentation uses a 180 FPS ceiling with Lunaria's clock and the scheduler uses 4 ms turns. In the tutorial arena, with a 120 target, an initial 640 × 360 size and the Parallel profile, a 2,500-frame sample averaged 112.7 FPS. The result exceeded 100 FPS in 48 of 50 batches. Pacing depends on the scene, the resolution and the machine's resources.

On Windows, **Resolution** sets the initial render resolution and **Window** lets you choose the initial window size. With an explicit window size, ANGLE keeps the render resolution when resizing or maximizing. The default option adjusts the render resolution to the interior area of the window.
