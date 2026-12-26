# Offline maps

Run `./Run-Training.ps1` to open `floating-goals.rlssmap`, or pass a file with
`./Run-Training.ps1 -Map path/to/map.rlssmap`. The launcher uses an isolated
runtime data directory and disables guest networking.

Version 1 files select an existing game arena and game mode. Version 2 files,
created by the [Map Maker](../map-maker/README.md), describe a custom field,
raised goals, ball and car spawns, and rectangular platforms. The runtime uses
the game's physics and scoring and draws the custom layout over a stadium
backdrop. For example:

```powershell
./Run-Training.ps1 -Map ./map-maker/examples/highline.rlssmap
```

Version 2 requires the current built runtime and the supported Sideswipe build.
