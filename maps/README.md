# Offline maps

Run `./Run-Training.ps1` to open `floating-goals.rlssmap`, or pass a file with
`./Run-Training.ps1 -Map path/to/map.rlssmap`. The launcher uses an isolated
runtime data directory and disables guest networking.

Version 1 map files contain `arena` and `gameMode` Unreal asset paths from the
installed game. They select existing content; custom geometry and goal
positions are not supported yet.

The separate [Map Maker](../map-maker/README.md) can edit version 2 custom
layouts and test them in a browser simulation. Version 2 files cannot yet be
loaded by `Run-Training.ps1` or the game runtime.
