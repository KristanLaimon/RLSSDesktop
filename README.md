# Lunaria RLSS

An experimental fork of [Lunaria](https://github.com/yui0/lunaria), adapted to run Rocket League Sideswipe on Windows. The current state and limitations are recorded in [DIAGNOSTICO.md](DIAGNOSTICO.md).

The `lunaria-source` directory contains Lunaria based on commit `44d9a86`, including local modifications and the source of its `luna-ui` dependency. Lunaria's license and third-party notices are retained in that directory. The `astc-encoder` directory contains Arm's ASTC Encoder at commit `506714d329c53eeb0904fa1cfb41910e184f4a99`, with its own license.

The game APK, prebuilt binaries, local toolchain, runtime data, and build outputs are not included. The existing build and test scripts describe the local Windows/MSYS2 setup; they may require additional dependencies and configuration on another machine.
