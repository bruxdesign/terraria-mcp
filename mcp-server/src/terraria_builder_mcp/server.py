"""The Terraria Builder MCP server: turns Claude's tool calls into commands for the mod."""

from __future__ import annotations

import base64
import json
from typing import Literal

from mcp.server.fastmcp import FastMCP, Image
from pydantic import BaseModel, Field

from .mod_client import call
from .wiring_examples import examples_text

INSTRUCTIONS = """\
These tools read and build in the player's Terraria world while the game is running.

Coordinates are world tile coordinates: x grows to the right, y grows DOWNWARD (a smaller y is
higher up). One tile is 16 pixels. The player's body is about 2 tiles wide and 3 tall.

Looking around:
- Start with get_context to find the player and the world's layout.
- Use read_area in summary mode first (cheap, covers big areas), then grid mode only on the
  small part you need in detail.
- Use render_area to see what an area actually looks like.
- Chests, signs, item frames, mannequins and similar "protected objects" hold items or text.
  Never plan to build over them.

Building:
- For whole structures use place_blueprint: one call, one undo step, readable text grids.
  Use set_tiles for small fixes, paint_area to repaint, clear_area to make room.
- Name blocks and walls by their in-game item names ("Gray Brick", "Red Brick", "Wood",
  "Wood Platform", "Ebonwood Platform", "Wood Wall", "Stone Slab"). Case and spaces don't matter.
  lookup_items searches names; an unknown name also returns close matches.
- Slopes are named by the corner that stays solid: bottom-right (◢), bottom-left (◣),
  top-right (◥), top-left (◤), or half. A pitched roof (shaped like an upside-down V) uses bottom-right (◢) on every
  outer tile of its LEFT side and bottom-left (◣) on every outer tile of its RIGHT side, so
  each side is one smooth slant; the peak can be a full block or a half block. render_area
  draws slopes in their real shape (at scale 3 and up): check a roof with it after building.
- Wiring (doors on switches, lights, traps, logic, timers, sensors): call wiring_guide first;
  it explains how signals and logic gates behave and has worked examples. Build circuits with a
  blueprint's wires layer, then test every input with trigger and undo the tests.
- Ropes and chains (Rope, Chain, Vine Rope, Silk Rope, Web Rope) are climbable: place them like
  blocks (set_tiles, or a blueprint's tiles layer), one tile per segment in a vertical line,
  e.g. to reach a raised or floating build. They can't be sloped.
- Paint: Red, Deep Red, White, Black, Gray, Brown, Blue, Sky Blue, Green, Yellow, Orange,
  Purple, Pink, Teal, Cyan, Lime, Violet, Shadow, Negative, and Deep versions; "none" removes it.
- Each call either passes all safety checks and runs, or changes nothing and says what's in the
  way (protected objects and the blocks holding them up, the player's body, the world's edge,
  more than 200 x 150 tiles).
- Every build saves an undo step first. undo_last reverses the latest one, newest first (the last
  50 builds are kept). In game chat, /mcp undo takes back everything from the player's last /mcp
  request at once. One /mcp request may change at most 60,000 tiles in total.
- Liquids: place_liquid fills a basin with water, lava or honey. Build the basin first: every
  liquid tile needs full blocks (not slopes, half blocks or platforms) or more of the same
  liquid on its left, right and below, so nothing can flow away. Building tools likewise refuse
  to open a block that holds liquid back, or to drain part of a pool. Undo can't bring back
  liquid that has flowed off, which is why the rules are strict.
- Furniture (doors, tables, chairs, beds, torches, lanterns...) is placed by item name with
  place_furniture or a blueprint's objects layer, positioned by its BOTTOM-LEFT tile. Each piece
  has rules (a floor under it, a wall behind it, a block above a door); lookup_items shows its
  size and needs. Chests, signs and other storage/display items aren't placed by the builder.
- NPC housing needs: an enclosed room (at least 60 tiles counting its walls, floor and ceiling),
  a background wall behind every inside tile, a door, a table, a chair and a light. A door needs a
  3-tall gap with a block above and below. check_housing says whether a room is valid and why not.
- After building, check your work: read_area with layers ["tiles", "walls", "slopes", "paint"],
  render_area to see it, and check_housing for rooms meant for NPCs.

Items:
- give_items hands the player items (coins, weapons, materials...), but only when the player
  asks, and only if they've switched it on in Mod Configuration. Find exact names with
  lookup_items kind="item". Gifts can't be undone.
"""

mcp = FastMCP("terraria-builder", instructions=INSTRUCTIONS)

Slope = Literal["full", "half", "bottom-right", "bottom-left", "top-right", "top-left"]


# ---------- looking ----------


@mcp.tool()
def get_context():
    """Where the player is and what's around them.

    Returns the player's tile position (x, feet_y, body box), facing direction, the ground
    below their feet, depth layer (space, surface, underground, cavern, underworld), biomes,
    time of day, whether the game is paused, and the world's size, layer heights and spawn point.
    """
    return call("get_context")


@mcp.tool()
def read_area(
    x: int,
    y: int,
    width: int,
    height: int,
    mode: Literal["summary", "grid"] = "summary",
    layers: list[Literal["tiles", "walls", "liquids", "slopes", "paint", "wall_paint", "wires", "actuators"]] | None = None,
):
    """Read a rectangle of the world. (x, y) is the top-left tile.

    mode="summary" (up to 400 x 300 tiles): the ground height for each column, the most
    common blocks, walls and liquids, protected objects (chests, signs, item frames...), town
    NPCs, and the player if they're inside. Cheap; use it first.

    mode="grid" (up to 200 x 150 tiles, and at most 30,000 cells across all layers): one text
    grid per requested layer, one character per tile, with a legend. '.' is empty (for slopes:
    no block or a full block; for paint: unpainted). layers defaults to ["tiles"]. The wires
    layer uses fixed characters, the same as a blueprint's wires layer (r red, b blue, g green,
    y yellow, digits for mixes; see its "key"); the actuators layer shows a (actuator) and
    A (actuator whose block is switched off right now).
    """
    args: dict = {"x": x, "y": y, "width": width, "height": height, "mode": mode}
    if layers:
        args["layers"] = list(layers)
    return call("read_area", args)


@mcp.tool()
def render_area(x: int, y: int, width: int, height: int, scale: int | None = None, wires: bool = False):
    """A picture of a rectangle of the world (up to 600 x 400 tiles), in the game's map colours.

    (x, y) is the top-left tile. scale is pixels per tile (1-8); leave it out to pick
    automatically. Faint grid lines mark every x and y that's a multiple of 10, and the player
    is outlined in magenta. Map colours show paint; at scale 3 and up, sloped and half blocks are
    drawn in their real shape. wires=True (scale 3 and up; 6-8 is clearest) also draws wire as
    thin red/blue/green/yellow lines joining tile centres, and actuators as small orange squares,
    to check a circuit's routing.
    """
    args: dict = {"x": x, "y": y, "width": width, "height": height}
    if scale is not None:
        args["scale"] = scale
    if wires:
        args["wires"] = True
    result = call("render_area", args)
    png = base64.b64decode(result.pop("png_base64"))
    return [Image(data=png, format="png"), json.dumps(result, indent=1)]


@mcp.tool()
def lookup_items(
    query: str,
    kind: Literal["any", "block", "wall", "furniture", "wiring", "item"] = "any",
    limit: int = 20,
):
    """Search placeable items by in-game name, e.g. "brick", "dynasty", "glass wall", "logic gate".

    kind="item" searches every item instead (weapons, tools, coins...), for give_items.

    Each match says what it places: a block, platform, rope, wall, furniture or wiring
    component (with its size in tiles and what it needs). Wiring components (switches, levers,
    pressure plates, timers, logic gates and lamps, junction boxes, pixel boxes, traps,
    teleporters...) also say what they do in a circuit; they're placed like furniture. Use the
    name as "block" or "wall" in the building tools. Up to 50 results.
    """
    return call("lookup_items", {"query": query, "kind": kind, "limit": limit})


# ---------- building ----------


WireColor = Literal["red", "blue", "green", "yellow"]


class LegendEntry(BaseModel):
    """What one blueprint character places. Give exactly one of block, wall, object or wires."""

    block: str | None = Field(default=None, description='Block or platform item name, e.g. "Gray Brick", "Wood Platform".')
    wires: list[WireColor] | None = Field(default=None, description="For the wires layer only: the wire colours this character lays (the built-in characters r, b, g, y, digits and * need no legend entry).")
    wall: str | None = Field(default=None, description='Wall item name, e.g. "Wood Wall".')
    object: str | None = Field(default=None, description='Furniture item name, e.g. "Wooden Door", "Wooden Table", "Torch".')
    paint: str | None = Field(default=None, description='Paint name for a block or wall, e.g. "Red", "Deep Blue", "White".')
    slope: Slope | None = Field(default=None, description="Block shape; blocks only. Default full.")
    facing: Literal["left", "right"] | None = Field(default=None, description="Which way furniture faces. Default right.")


@mcp.tool()
def place_blueprint(
    x: int,
    y: int,
    legend: dict[str, LegendEntry],
    tiles: list[str] | None = None,
    walls: list[str] | None = None,
    objects: list[str] | None = None,
    wires: list[str] | None = None,
    actuators: list[str] | None = None,
):
    """Build a whole structure from text grids in one call (one undo step). (x, y) is the top-left tile.

    Wiring layers (optional, laid last): in wires, each character is the wire on that tile:
    r red, b blue, g green, y yellow, 1 red+blue, 2 red+green, 3 red+yellow, 4 blue+green,
    5 blue+yellow, 6 green+yellow, 7 red+blue+green, 8 red+blue+yellow, 9 red+green+yellow,
    0 blue+green+yellow, * all four, or a legend character with {"wires": [...]}; '_' removes
    all wire there. Wire can run through empty tiles, blocks, walls and furniture; a switch,
    lever, pressure plate or timer sends a signal down every wire touching it, and everything on
    that colour activates. In actuators, any character puts an actuator on that tile's block
    ('_' removes one); an actuator switches its block on and off when signalled.

    tiles, walls and objects are lists of rows, top row first, one character per tile, all
    starting at (x, y). In every layer '.' (or a space) leaves the tile as it is; in tiles and
    walls '_' makes it empty. Every other character must be in the legend, mapped to
    {"block", "paint"?, "slope"?} (tiles layer), {"wall", "paint"?} (walls layer) or
    {"object", "facing"?} (objects layer). In the objects layer a character marks the piece's
    BOTTOM-LEFT tile; the rest of its footprint stays '.'.

    Example: a furnished house with a sloped roof that counts as NPC housing (12 wide, 11 tall).
      legend:  {"#": {"block": "Wood"}, "r": {"block": "Red Brick"},
                "L": {"block": "Red Brick", "slope": "bottom-right"},
                "R": {"block": "Red Brick", "slope": "bottom-left"},
                "w": {"wall": "Wood Wall"}, "D": {"object": "Wooden Door"},
                "C": {"object": "Wooden Chair", "facing": "right"},
                "A": {"object": "Wooden Table"}, "T": {"object": "Torch"}}
      tiles:   [".....LR.....", "....LrrR....", "...LrrrrR...", "..LrrrrrrR..", ".LrrrrrrrrR.",
                "LrrrrrrrrrrR", "#__________#", "___________#", "___________#", "___________#",
                "############"]
      walls:   six rows of "............", four of ".wwwwwwwwww.", one of "............"
      objects: seven rows of "............", then "........T...", "............", "D..CA......."
    The door's bottom tile is in the 3-tall gap in the left wall; chair and table stand on the
    floor; the torch hangs on the back wall.
    Order is handled for you: removals, blocks bottom-up, walls, furniture, then torches.
    Up to 200 x 150. Furniture that can't fit is reported in "failures" with what it needs.
    """
    args: dict = {
        "x": x,
        "y": y,
        "legend": {k: v.model_dump(exclude_none=True) for k, v in legend.items()},
    }
    if tiles is not None:
        args["tiles"] = tiles
    if walls is not None:
        args["walls"] = walls
    if objects is not None:
        args["objects"] = objects
    if wires is not None:
        args["wires"] = wires
    if actuators is not None:
        args["actuators"] = actuators
    return call("place_blueprint", args)


class Point(BaseModel):
    x: int
    y: int


class WireRun(BaseModel):
    """Wire along a path: straight horizontal or vertical runs from point to point."""

    color: WireColor | list[WireColor] = Field(description='One colour, or several laid together, e.g. ["red", "blue"].')
    path: list[Point] = Field(description="Corner points; each step from one point to the next must be horizontal or vertical. One point = one tile.")
    remove: bool = Field(default=False, description="Remove these colours along the path instead of laying them.")


class ActuatorChange(BaseModel):
    x: int
    y: int
    remove: bool = False


@mcp.tool()
def set_wires(wires: list[WireRun] | None = None, actuators: list[ActuatorChange] | None = None):
    """Lay or remove wire, and add or remove actuators, in one call (one undo step).

    Wire lives on tiles, so it can run through empty space, blocks, walls and furniture. Colours
    are separate circuits: a switch, lever, pressure plate or timer signals every wire touching
    it, and everything on that colour activates (doors toggle, lamps and torches toggle, traps
    fire, actuated blocks switch on and off). Put a Junction Box where two wires of the same
    colour must cross without joining. Actuators go on blocks; protected objects and the blocks
    holding them up are refused. Check the result with read_area's "wires" and "actuators" layers.
    """
    args: dict = {}
    if wires:
        args["wires"] = [w.model_dump() for w in wires]
    if actuators:
        args["actuators"] = [a.model_dump() for a in actuators]
    return call("set_wires", args)


WIRING_GUIDE = """\
How to build and test machines with wire. Everything here has been checked in the game.

SIGNALS
- Inputs send a pulse down every wire touching them: Switch (1x1, on a wall or next to a block),
  Lever (2x2), pressure plates (1x1, on a floor; step on them), timers (1/2, 1, 3, 5 Second Timer:
  once switched on they pulse at that interval until switched off), Logic Sensors (Day, Night,
  Player Above...: they pulse when their condition turns true or false).
- A pulse reaches every tile carrying that colour of wire that's joined to the input through
  touching tiles (up, down, left, right). Different colours are separate circuits and can share
  tiles freely. Two wires of the SAME colour that touch side by side join into one circuit, so
  give neighbouring signals different colours (red, blue, green, yellow) or keep a gap between them.
- Outputs react when a pulse reaches any tile of them: doors open/close, torches, lamps, candles
  and chandeliers switch on/off, actuated blocks switch solid/non-solid, logic gate lamps toggle.
  Careful: a wire running over a block with an actuator switches that block too, whatever its
  colour. Route other wires around actuated blocks.

LOGIC GATES
- Put the Logic Gate (AND, OR, NAND, NOR, XOR, XNOR) on the floor and stack Logic Gate Lamps
  directly on top of it, one above another (the lamps need the gate under them, so place the gate
  first; a blueprint does that for you). Use "Logic Gate Lamp (Off)" unless you want a lamp to
  start on; avoid the Faulty lamp (it makes the gate fire at random).
- Each lamp is one input: wire a signal onto that lamp's tile only, and each pulse toggles it.
- The gate's output is the wire on the gate's own tile: when its result (AND of the lamps, etc.)
  CHANGES, it sends one pulse down that wire. It doesn't pulse while the result stays the same.
  Never wire a gate's output back to its own lamps (it loops).
- What each gate means (lamps on out of all): AND all, NAND not all, OR any, NOR none,
  XOR EXACTLY ONE (not "an odd number": 3 lamps on is off), XNOR not exactly one.
  An XOR gate with a single lamp pulses on every toggle of that lamp.
- A gate changes at most once per trigger. If its lamps toggle again later in the same trigger
  (signals arriving through paths with different numbers of gates), it changes state without
  pulsing (a puff of smoke) and is out of step from then on. Feed each gate's lamps from the same
  depth: all from switches, or all from gates that are themselves fed by switches, and so on.
- Parity for free: a lamp tile (or a Gemspark block) can carry up to 4 wire colours, one signal
  each, and it toggles on every pulse, so it ends up as the XOR of those signals.

DISPLAYS
- Gemspark blocks (e.g. "Ruby Gemspark Block") switch on/off on each pulse. To place one already
  off, use its tile name, e.g. "RubyGemsparkOff". A 7-segment digit driven by 4 switches has been
  built and tested this way: each segment's blocks are wired to the switches it uses directly plus
  its own XOR gate over AND terms.

BUILDING IT
- Use place_blueprint with a wires layer (r red, b blue, g green, y yellow; digits for mixes):
  draw each wire as a path of characters from the input's tile to the output's tile, in the same
  rows and columns as the objects layer. Doors need a 3-tall gap with a block above and below.
- Then check: read_area with layers ["wires"] must match what you meant, character for character,
  and render_area with wires=true shows the routing.

TESTING IT (trigger)
- trigger(x, y) on each input in turn and compare its "changes" with what the machine should do.
  Each trigger is an undo step: when you're done testing, call undo_last once per trigger that
  changed something, so the machine is left in its starting state (or trigger the inputs back).
- trigger refuses circuits that reach traps, explosives, land mines, cannons, statues,
  teleporters, pumps, grates or sundials; tell the player to test those in game.

""" + examples_text()


@mcp.tool()
def wiring_guide():
    """How to build and test machines with wire, logic gates, sensors and actuators, with three
    worked examples that are known to work. Read it before building any circuit."""
    return WIRING_GUIDE


@mcp.tool()
def trigger(x: int, y: int):
    """Test a circuit: flip the switch or lever, step on the pressure plate, or start/stop the timer
    at (x, y), then report what changed (lamps, logic gate lamps and gates, doors, actuated
    blocks, torches...). One undo step; undo_last puts every changed tile back.

    The circuit is traced first (every wire colour from the input, and on through logic gates
    whose lamps it reaches). It's refused, with nothing changed, if it reaches traps, explosives,
    land mines, cannons, statues, teleporters, pumps, grates or sundials (their effects can't be
    undone or could hurt the player; the player can test those in game), if an actuated block
    would turn solid inside the player, or if the circuit is too big to save for undo.
    Use it after building a machine: trigger each input in turn and compare the reported changes
    with what the machine should do.
    """
    return call("trigger", {"x": x, "y": y})


class FurniturePlacement(BaseModel):
    """One piece of furniture, positioned by its bottom-left tile."""

    x: int
    y: int
    item: str = Field(description='Furniture item name, e.g. "Wooden Chair", "Dynasty Table", "Torch".')
    facing: Literal["left", "right"] | None = Field(default=None, description="Default right.")


@mcp.tool()
def place_furniture(items: list[FurniturePlacement]):
    """Place furniture by item name. (x, y) is each piece's BOTTOM-LEFT tile. One undo step.

    Grass and flowers in the way are cleared. Pieces that can't go where asked are listed in
    "failures" with what they need (e.g. "solid blocks under all 3 of its bottom tiles, a
    background wall behind it"); the rest are placed. Chests, signs, item frames and other
    storage/display items aren't placed by the builder. Up to 500 pieces.
    """
    return call("place_furniture", {"items": [i.model_dump(exclude_none=True) for i in items]})


@mcp.tool()
def check_housing(x: int, y: int):
    """Is the room containing tile (x, y) valid NPC housing? (x, y) must be open space inside it.

    Returns valid (the game's own verdict), what's present (door, table, chair, light), whether
    the room is enclosed, how big it is, and a list of problems in plain words: gaps, tiles with
    no background wall, missing furniture, or the game's reason for rejecting the room's size.
    """
    return call("check_housing", {"x": x, "y": y})


class TileChange(BaseModel):
    """One tile to change. Give block to place, remove to remove, or only paint/slope to change the block that's there."""

    x: int
    y: int
    block: str | None = Field(default=None, description='Block name to place, e.g. "Gray Brick". Replaces whatever is there.')
    remove: bool = Field(default=False, description="Remove the block here.")
    paint: str | None = Field(default=None, description='Paint name, e.g. "Red". "none" removes paint.')
    slope: Slope | None = Field(default=None, description="Block shape.")


@mcp.tool()
def set_tiles(changes: list[TileChange]):
    """Change individual blocks. One call is one build with one undo step.

    {"x", "y", "block": "Red Brick", "paint"?: ..., "slope"?: ...} places (replacing what's there);
    {"x", "y", "remove": true} removes; {"x", "y", "paint": ...} and/or "slope" changes the
    existing block. Removed blocks don't drop items. Refused, with nothing changed, if any tile is
    part of or holds up a protected object, or a solid block would go inside the player.
    Up to 40,000 changes within 200 x 150 tiles.
    """
    payload = []
    for c in changes:
        d = c.model_dump(exclude_none=True)
        if not d.get("remove"):
            d.pop("remove", None)
        payload.append(d)
    return call("set_tiles", {"changes": payload})


@mcp.tool()
def paint_area(
    x: int,
    y: int,
    width: int,
    height: int,
    paint: str,
    blocks: bool = True,
    walls: bool = False,
):
    """Paint every existing block (and/or wall) in a rectangle, up to 200 x 150. "none" removes paint.

    Use set_tiles with only "paint" for irregular shapes like a roof. One undo step.
    """
    return call(
        "paint_area",
        {"x": x, "y": y, "width": width, "height": height, "paint": paint, "blocks": blocks, "walls": walls},
    )


@mcp.tool()
def clear_area(
    x: int,
    y: int,
    width: int,
    height: int,
    blocks: bool = True,
    walls: bool = False,
    liquids: bool = False,
):
    """Empty a rectangle (up to 200 x 150): remove blocks, and optionally walls and liquids.

    (x, y) is the top-left tile. Nothing drops as items. Refused, with nothing changed, if the
    rectangle touches a protected object or the blocks holding one up. One undo step.
    """
    return call(
        "clear_area",
        {"x": x, "y": y, "width": width, "height": height, "blocks": blocks, "walls": walls, "liquids": liquids},
    )


@mcp.tool()
def place_liquid(
    x: int,
    y: int,
    width: int,
    height: int,
    liquid: Literal["water", "lava", "honey"] = "water",
):
    """Fill every open tile of a rectangle (up to 200 x 150) with water, lava or honey.

    (x, y) is the top-left tile; solid blocks inside the rectangle are left as they are. Build
    the basin first (e.g. dig with clear_area): every liquid tile needs a full block, or more of
    the same liquid, on its left, right and below. Otherwise it's refused, with nothing changed,
    and the reply says where it would spill. Different liquids may not touch, and lava stays 3
    tiles from the player. One undo step.
    """
    return call("place_liquid", {"x": x, "y": y, "width": width, "height": height, "liquid": liquid})


@mcp.tool()
def place_walls(x: int, y: int, width: int, height: int, wall: str, paint: str | None = None):
    """Fill a rectangle (up to 200 x 150) with a background wall, replacing any wall there.

    (x, y) is the top-left tile. wall is an item name like "Wood Wall" or "Gray Brick Wall".
    Rooms need a wall behind them to count as NPC housing. One undo step.
    """
    args: dict = {"x": x, "y": y, "width": width, "height": height, "wall": wall}
    if paint is not None:
        args["paint"] = paint
    return call("place_walls", args)


@mcp.tool()
def undo_last():
    """Undo the most recent build exactly (any building tool counts as one build).

    Refused if the player is standing where blocks would come back, or if a chest or other
    protected object was added or removed in that area since the build. On a multiplayer
    server, also refused if anyone changed blocks, walls, paint or wiring in that area since
    the build, because undoing would wipe their changes out too.
    """
    return call("undo_last")


class Gift(BaseModel):
    """One kind of item to give."""

    item: str | int = Field(description='Item name ("Platinum Coin", "Copper Shortsword") or item ID.')
    amount: int = Field(default=1, ge=1, le=9999, description="How many, 1 to 9999.")


@mcp.tool()
def give_items(items: list[Gift]):
    """Give the player items, coins included (a cheat the player switches on in Mod Configuration).

    Only when the player asks for items. Up to 10 kinds per call, 9999 of each, and at most 50
    inventory slots' worth (items that don't stack take a slot each). Coins: Copper, Silver,
    Gold and Platinum Coin (100 of each make one of the next). Use lookup_items with
    kind="item" to find exact names. The items appear at the player and are picked up; if the
    inventory is full, they land at the player's feet. Refused while the player hasn't switched
    it on. Gifts can't be undone, so say so if it matters.
    """
    return call("give_items", {"items": [g.model_dump() for g in items]})


@mcp.tool()
def say(text: str):
    """Post a message in the game's chat, shown as "[Claude] <text>". Up to 500 characters."""
    call("say", {"text": text})
    return "Posted in game chat."


def main() -> None:
    mcp.run()


if __name__ == "__main__":
    main()
