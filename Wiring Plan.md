# Wiring and Logic Plan

Nov 8, 2026 · @bruxdesign · draft 1

## Progress

- **W1: done (Nov 8), branch `builder/wiring-w1`.** `mcp-server\test_wiring_w1.py` passes 12/12 against the game:
  - a rig with two switches, a torch and a three-brick actuated gate builds from one blueprint with `wires` and `actuators` layers
  - both layers read back exactly as laid
  - `set_wires` removes a segment and lays a green+yellow run around a corner (it reads back as `6`), and two undos restore the wiring exactly
  - an actuator on empty space, a diagonal step, an unknown colour and an unknown wire character are all refused with a reason

  The code: new edit kinds `AddWire` / `RemoveWire` / `AddActuator` / `RemoveActuator`. Wire is allowed on protected tiles; actuators follow the block rules. `Building/Wires.cs` holds the colour masks and fixed characters shared by blueprints and `read_area`. There's a `set_wires` tool (15 MCP tools), `wires` and `actuators` layers in `place_blueprint`, and the same layers in `read_area`. `render_area`'s description was also corrected (it does draw slopes).

  **Not yet confirmed in game:** flipping the rig's switches. You couldn't find the rig (it was 86 tiles east and 29 up from you). The first circuit test in W2/W3 covers it.
- **W2: done (Nov 8), branch `builder/wiring-w2`.**
  - **Wire overlay.** `render_area` takes `wires: true` (scale 3+, clearest at 6–8). It draws each colour as a thin line joining tile centres, offset per colour so parallel wires stay apart; a lone wired tile gets a dot; actuators are small orange squares. Checked on the W1 rig: the red run over the gate to the torch, the blue run from switch B into the gate, and the three actuators all show exactly as laid. The plain picture is unchanged.
  - **"wiring" kind in `lookup_items`.** It covers switches, levers, pressure plates, timers, logic sensors, gates and lamps, junction boxes, pixel boxes, wire bulbs, traps, explosives, teleporters, statues and pumps, each with a "does" note. The notes warn where undo can't help (explosives, pumps, spawning statues, traps). Wiring components also show up in furniture searches, since they're placed like furniture.
  - The Pixel Box note doesn't claim its exact signal rule, because it isn't confirmed; W3 should test it.
  - The W2 plan's test ("Claude describes a hand-built circuit") was replaced by checking the overlay against the known W1 rig.
- **W3: done (Nov 8), branch `builder/wiring-w3`.** `mcp-server\test_wiring_w3.py` passes 22/22 against the game, and all three test circuits work in game, as you checked:
  - a red pressure plate opens and closes a door
  - an AND lock: switch 1 lights lamp 1 and switch 2 lights lamp 2, both on an AND gate; door 2 opens only when both are on, and closes when either goes off
  - a "player above" sensor switches a torch as you walk over it

  This also confirms W1's wiring carries signals in game.
  - **Placement.** Switch, lever, timer, pressure plate, junction box, pixel box, wire bulb, Day and Player Above sensors, and an AND gate with an Off and an On lamp stacked on it all place through `place_furniture` with no changes needed.
  - **Logic sensors are allowed** (they were protected before). After placing a sensor, the builder runs the game's own placement hook (`TELogicSensor.Hook_AfterPlacement`), so it gets its tile entity. After any undo, `Sensors.Reconcile` removes entities whose sensor tile is gone and recreates them for sensor tiles that came back; the undo reply reports it. Removal is done straight from the game's lists, because `TELogicSensor.Kill` sends a signal down the wire for some sensor types that are on. Checked: the entity is made on build, gone when the sensor is removed, recreated when that removal is undone, and gone when the build is undone.
  - **A `tile_entities` listener command** (a test helper, not an MCP tool) lists tile entities in an area.
  - **Site finding.** The land near spawn is too rugged for a wide rig: across 41 columns the ground varies by 20–40 tiles, and the flatter spots are wooded. The board was narrowed to 22 columns with a Stone Slab foundation, and still landed 353 tiles east of spawn. Bigger machines will need the same foundation approach, or a site picked by the player.
- **W4: done (Nov 8), branch `builder/wiring-w4`.** `mcp-server\test_wiring_w4.py` passes 11/11 against the game. A rig floating in clear air was tested entirely by Claude:
  - a switch toggles a torch
  - the AND lock: switch 1 lights lamp 1 with the door still shut; switch 2 lights lamp 2, the gate turns on and the door opens; switch 1 again closes it
  - a 1-second timer starts
  - a switch whose circuit reaches a **dart trap through an XOR gate** is refused with nothing changed
  - a door can't be "triggered"
  - after undoing, the AND lock is back to both lamps off

  What's in it:
  - `trigger(x, y)` (16 MCP tools) for switches, levers, pressure plates, projectile pads, timers and detonators.
  - **The trace** (`Building/Trigger.cs`) follows every wire colour tile to tile. A logic gate lamp it reaches adds that gate's own wires, because the gate signals them when its result changes.
  - **Refusals:** traps, explosives, land mines, geysers, cannons, snowball launchers, statues, teleporters, pumps, grates, sundials and moondials. Also an actuated block that would turn solid inside the player, and circuits bigger than 200 x 150.
  - **Running it:** a snapshot of the circuit's area, then `Wiring.HitSwitch`, and 150 ms later a tile-by-tile comparison, grouped by object (lamps on/off, gates on/off, doors opened/closed, actuated blocks, torches). It's one undo step.
  - **Also fixed:** dart traps and other single-tile objects with no placement template now place (with `WorldGen.PlaceTile`, as ropes do), and a gate's on/off is read from frameX.
  - The first run caught a missing AND gate in the test rig itself (my mistake) and the trap gap.
- **W5: done (Nov 8), branch `builder/wiring-w5`.**
  - **The guide.** A `wiring_guide` tool (17 MCP tools) holds the wiring manual, so it's read only when needed instead of riding along with every request in the instructions. It covers signals, colour separation, the actuator caveat, stacking gates and how they fire, the blueprint wires layer, and testing with `trigger` then undoing the tests. Its three worked examples (switch → torch, plate → door, AND lock) live as data in `wiring_examples.py`; `mcp-server\test_wiring_w5.py` builds exactly those and checks every listed trigger result: 17/17. The general instructions now say to read the guide before wiring.
  - **The in-game test passed.** You asked in game for "a small room with a door that only opens when two switches are both on, and test it" (118 s, 22 steps). Claude read the guide first, built the room and circuit in one blueprint (it fixed a two-character legend key the builder refused), then tested with `trigger`: one switch → lamp only; both → door opened; one off → door closed. It also added matching switches inside so you can't get locked in, tested those too, undid all four tests, and checked the wiring in a picture.
  - **Noticed, for follow-up:**
    - **Trees.** `clear_area` cut two small trees, and a tree that reaches beyond the cleared area can drop parts outside undo's reach. **Decided Nov 8: that's fine (trees regrow), so trees stay unprotected.**
    - **Report noise.** `trigger`'s report repeats door changes ("door: opened" ×2 plus "OpenDoor appeared" ×3); door grouping could be tidier.
- **Stretch goal: done (Nov 8), branch `builder/seven-segment`.** A 7-segment digit driven by 4 binary switches (A=8, B=4, C=2, D=1), built by `mcp-server\build_7seg.py` and tested with `trigger`: all 10 digits correct on the first build, the 18 test presses undone. You then flipped the switches in game yourself, and it works.
  - **Two game facts, proved from the game code first,** changed the design:
    - The XOR gate means *exactly one* lamp on, not an odd number.
    - A gate changes at most once per trigger. A second change makes a puff of smoke, flips the gate without pulsing, and leaves it out of step.
  - **The design.** Gemspark blocks toggle on every pulse, so a segment's blocks compute the XOR of every signal wired to them (up to 4 colours).
    - Each segment's blocks are wired to the switches it uses directly, plus its own XOR gate (one or two lamps, each lamp toggled by several AND outputs).
    - The gates: 5 AND gates (C·D, B·D, B·C, A·D, B·C·D) and 7 parity gates. Every gate's lamps are fed from a single depth.
    - The logic came from a search over XOR-of-AND forms, using digits 10–15 as don't-cares.
  - **The routing.** There are 16 wire networks in 4 colours.
    - Segments have gaps at the corners so wires can reach the middle segment.
    - Colours come from a graph-colouring search: networks sharing a segment or a gate differ.
    - Each colour is routed on its own, so same-colour networks never touch. The first design made two same-colour networks cross at the display, which is why each segment got its own parity gate.
  - **The build.** It's one blueprint (74 × 28, 2,859 changes, one undo step), floating in clear air.
  - **The wiring guide** now states each gate's real meaning, the once-per-trigger rule, parity through multi-colour tiles, and how to place Gemspark blocks already off.

## The goal

Let Claude build working machines: lighting controls, automatic doors, timed traps, teleporter networks, logic locks. Later, small computational interfaces such as counters and pixel displays. Today the builder can place the *parts* (gates, lamps, switches, levers, timers, pressure plates, junction boxes, traps, teleporters) as furniture. It can't lay the **wire** that connects them, can't place **actuators**, can't see either, and can't try a circuit.

## How Terraria wiring works (what the builder must respect)

- **Wire lives on tiles, not as tiles.** Every tile has four wire flags (`Tile.RedWire`, `BlueWire`, `GreenWire`, `YellowWire`) and an actuator flag (`HasActuator`, plus `IsActuated` for "switched off"). Wire can sit on empty tiles, blocks, walls and furniture. The game's own tools are `WorldGen.PlaceWire` / `PlaceActuator` / `KillWire`.
- **Undo already covers it.** Undo snapshots copy each tile's `TileWallWireStateData`, which includes all the wire and actuator bits. Restoring a snapshot puts wiring back exactly, so this needs no new undo machinery.
- **Signals.**
  - A switch, lever, pressure plate, timer or sensor sends a pulse down every wire colour touching it (`Wiring.HitSwitch` → `TripWire`). Everything connected on that colour activates: doors toggle, lamps toggle, traps fire, actuated blocks toggle solid/non-solid.
  - Colours are separate networks. A **junction box** passes signals straight across where two wires of the same colour cross.
- **Logic gates** sit at the bottom of a column of **logic gate lamps**. Each lamp is an input that toggles when it gets a signal. The gate looks at its lamps (AND, OR, NAND, NOR, XOR, XNOR) and, when its output changes, sends a pulse out of its own tile (`Wiring.PokeLogicGate`). Faulty lamps make the gate fire randomly.
- **Quirks Claude has to know:** one pulse travels the whole network in a single tick; gates react only when their *output changes*; a wire connected to a gate's own output can loop. These are the usual sources of "it should work but doesn't".
- **Displays:** a **Pixel Box** lights up when it receives a signal, and lamps and torches toggle. Rows of pixel boxes on separate wires make in-game screens, such as a 7-segment digit.
- **Logic sensors** (day/night, player above, liquid…) are tile entities. The builder currently refuses them, like chests, because undo doesn't recreate tile entities.

## Build steps

Each step ends with something to try in game, like the main build plan.

**W1. Lay wire and actuators.**
- New edit kinds in the edit engine: add/remove each wire colour, add/remove actuator. They use the game's own wire calls, inside the usual all-or-nothing build with one undo step.
- A new tool, `set_wires`: paths as lists of points or straight runs, per colour, plus actuators.
- New blueprint layers: `wires` (one character per colour combination, legend given, e.g. `r` red, `b` blue, `R` red+blue…) and `actuators`. A circuit then reads as text on top of the tiles and objects layers.
- **Safety:** wire can't break anything, so it's allowed on protected tiles too (wiring a chest is harmless). Actuators are refused on protected objects and on the blocks holding them up.

Test: a switch on a wall wired to a lamp; flip it in game.

**W2. See wire.**
- `read_area` gets `wires` and `actuators` layers in grid mode, using the same characters as the blueprint layer, so Claude can compare what it built with what it meant.
- `render_area` gets an optional `wires: true` overlay that draws each colour as a thin line across the tiles, plus actuators. Claude can check routing in a picture, as it now checks roof slopes.
- `lookup_items` gets a "wiring" kind for components, with a short note on what each does (input, output, gate, display).

Test: Claude describes a circuit you built by hand, correctly.

**W3. Components placed reliably.**
- Check in game that every component places correctly through `place_furniture` and the objects layer:
  - logic gates, and lamps stacked on top of them
  - switches and levers on walls or blocks
  - timers and pressure plates, including on platforms
  - junction box orientations
  - pixel boxes
- Fix anything that doesn't.
- Logic sensors: allow them by creating the tile entity on placement (`TELogicSensor.Place`) and removing or recreating it on undo, with a test that undo leaves no orphan tile entity.

Test: a door opened by a pressure plate, and an AND-gate lock (two switches; the door opens only when both are on).

**W4. Try a circuit (optional, see decisions).** A `trigger(x, y)` tool that flips a switch or lever, or steps a pressure plate, via `Wiring.HitSwitch`, and reports what changed (lamps on/off, doors, actuated blocks). Claude can then test its own machines instead of asking you every time. Safety:
- **What it may touch:** first it follows the wires from that switch and collects everything connected. It refuses if anything dangerous is on the network: traps, explosives, statues that spawn things, teleporters, pumps, the player's position.
- **Undo:** it snapshots the network's bounding box first (refused if that's bigger than a build may be), so one undo restores every lamp, door and actuated block.

Test: Claude builds a 2-bit binary counter (a switch, gates and lamps) and checks it counts 0→1→2→3→0 by triggering it four times.

**W5. Teach Claude.** Instructions and examples:
- wiring conventions: one colour per signal, junction boxes at crossings, actuators to make blocks appear and disappear
- the gate quirks above
- three worked circuits in the tool descriptions: switch → lamp, plate → door, AND lock

A test script builds them, checks them with `read_area` (and `trigger`, if W4 is in), and undoes them.

Stretch test: a single 7-segment digit from pixel boxes, counting 0–9 from a switch.

## Risks

- **Wiring semantics are subtle,** above all gate timing and output-change triggering. Claude will get mid-size circuits wrong at first. W2 (seeing wire) and W4 (trying a circuit) are what make that fixable without you testing every attempt.
- **Big circuits make big blueprints.** A computer-scale build needs several blueprints and many wire layers. Combined with the known "blueprint too big to send" problem, this points towards the compact-blueprint or template work from the latency notes.
- **Triggering affects the world,** so W4 is the riskiest step. The network check and the snapshot keep it undoable, and the refuse list keeps it from firing anything that leaves the build area (darts, explosions, spawned creatures, teleported players).
- **Tile entities and undo** (logic sensors) need their own handling and test, because a tile entity left behind without its tile can upset the game.
- **Single-player only,** like the rest of the builder.

## Decisions for you

- **W4 (`trigger`):** include it, so Claude can test its own machines, or leave triggering to you in game? I'd include it: without it, every complex circuit becomes a round-trip through you.
- **Logic sensors (part of W3):** now, or later? They're the only part that needs tile-entity work.
- **Ambition:** stop after the W3 tests (doors, locks, lighting), or carry on to the 7-segment digit stretch goal?
