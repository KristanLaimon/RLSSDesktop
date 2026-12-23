## Performance on Windows

The launcher requests the high-performance GPU on hybrid machines. Windows and the driver choose the adapter. On this machine, Lunaria activity was verified on the RTX 3050. The CPU translates ARM64 code to x86-64 and the GPU renders graphics through ANGLE.

Lunaria reuses the package installation in `cache/packages`. Each process keeps its own translated-code cache in RAM. Dynarmic now expands memory in 1 MiB blocks. In two isolated launches, the accumulated compilation time observed before the first frame dropped from 24.1 s to 6.6 s for about 370,000 translations. This figure excludes the rest of the load.

The launcher enables `LUNARIA_TIMER_1MS=1`. Thread waiting now supports interruptions when an earlier deadline arrives. In the sign-in menu the average wake-up delay dropped from about 5.6 ms to 0.3 ms. On Windows, packaging also uses the `libwinpthread-1.dll` from the UCRT64 compiler. With the previous library a 1 ms wait could take about 15.6 ms. With UCRT64 and the game set to 60 FPS, the first 1450 frames measured in Training after loading averaged 16.95 ms per frame, about 59 FPS.

To measure the frame pacing, you can enable `LUNARIA_TRACE_SWAP=1`. Each line shows the mean, the 95th percentile and the maximum of up to 50 intervals between consecutive presentations. The average FPS corresponds to 1000 divided by the mean in milliseconds.

When the ARM64 render thread has work, it now wakes the graphics loop immediately. After loading the arena, a 3300-frame test gave 59.5 FPS on average. The mean of the per-batch 95th percentiles dropped from about 22 ms to 19.7 ms. Longer frames and stutters on scene changes can still occur.

### Reproducing the stutters reported with the RX 580

Compare the two executables with the RX 580 active, in the same training arena and with the same resolution, performance profile and controller. Start with the FPS target the tester used. Take a sample after loading the arena and repeat the same sequence of driving, jumping and boosting. If stutters appear, repeat the test at 60 FPS to measure how much regularity changes when the load is reduced.

With the `stats.lua` mod active, the `RLSSDesk-data/lunaria-*.mods.log` log includes FPS, 95th percentile and maximum for each batch. Keep the log of each run and note whether any press arrived late or was lost. The main `lunaria-*.log` log identifies the ANGLE renderer and warns if the input queue filled up.
