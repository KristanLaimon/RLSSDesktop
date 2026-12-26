# RLSSDesk Map Maker

From this directory, run `bun run start` and open the localhost address printed by the server.
No packages need to be installed. Press Ctrl+C to stop the server.

The editor opens **Highline**, a custom flat arena with two goals at different
heights and a floating platform. Adjust the goals, drag the ball, car, or
platforms, and add or remove platforms. Focus the canvas and use arrow keys
to move the selected object without a mouse. Test mode runs a small browser
simulation: use A/D or the arrow keys to drive, Space to jump, and R to reset.
On a phone, test mode also provides touch controls.

Save creates a new `.rlssmap` in `map-maker/maps/` without overwriting other
files. Import reopens version 2 files. Run `bun test` for the map validation,
simulation, and local API tests.

To test a saved map in Sideswipe, run this from the project root:

```powershell
./Run-Training.ps1 -Map ./map-maker/maps/your-map.rlssmap
```

Use the filename returned by Save. You can also launch the included example
with `./Run-Training.ps1 -Map ./map-maker/examples/highline.rlssmap`.
The game runs offline with its own physics; the browser simulation is a quick
preview and can behave differently. The runtime draws the custom layout as a
bright outline over the stadium backdrop.
