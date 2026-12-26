# RLSSDesk Map Maker

From this directory, run `bun run start` and open <http://127.0.0.1:3000>.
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

Version 2 files describe custom geometry for the browser test. The current
Sideswipe runtime only loads version 1 descriptors for built-in arenas; it
cannot yet load these custom shapes or goal positions. The browser simulation
uses its own physics and is not a verification of Sideswipe gameplay.
