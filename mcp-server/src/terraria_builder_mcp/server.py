"""The Terraria Builder MCP server: turns Claude's tool calls into commands for the mod."""

from __future__ import annotations

import base64
import json
from typing import Literal

from mcp.server.fastmcp import FastMCP, Image
from pydantic import BaseModel, Field

from .mod_client import call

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
- Slopes are named by the corner that stays solid: bottom-right (◢, left side of a roof),
  bottom-left (◣, right side of a roof), top-right (◥), top-left (◤), or half.
- Paint: Red, Deep Red, White, Black, Gray, Brown, Blue, Sky Blue, Green, Yellow, Orange,
  Purple, Pink, Teal, Cyan, Lime, Violet, Shadow, Negative, and Deep versions; "none" removes it.
- Each call either passes all safety checks and runs, or changes nothing and says what's in the
  way (protected objects and the blocks holding them up, the player's body, the world's edge,
  more than 200 x 150 tiles).
- Every build saves an undo step first. undo_last reverses the latest one; the player can also
  type /mcp undo in game chat. The last 10 builds can be undone, newest first.
- Rooms where NPCs should live need a background wall behind every tile inside.
- After building, check your work: read_area with layers ["tiles", "walls", "slopes", "paint"],
  and render_area to see it.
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
    layers: list[Literal["tiles", "walls", "liquids", "slopes", "paint", "wall_paint"]] | None = None,
):
    """Read a rectangle of the world. (x, y) is the top-left tile.

    mode="summary" (up to 400 x 300 tiles): the ground height for each column, the most
    common blocks, walls and liquids, protected objects (chests, signs, item frames...), town
    NPCs, and the player if they're inside. Cheap; use it first.

    mode="grid" (up to 200 x 150 tiles, and at most 30,000 cells across all layers): one text
    grid per requested layer, one character per tile, with a legend. '.' is empty (for slopes:
    no block or a full block; for paint: unpainted). layers defaults to ["tiles"].
    """
    args: dict = {"x": x, "y": y, "width": width, "height": height, "mode": mode}
    if layers:
        args["layers"] = list(layers)
    return call("read_area", args)


@mcp.tool()
def render_area(x: int, y: int, width: int, height: int, scale: int | None = None):
    """A picture of a rectangle of the world (up to 600 x 400 tiles), in the game's map colours.

    (x, y) is the top-left tile. scale is pixels per tile (1-8); leave it out to pick
    automatically. Faint grid lines mark every x and y that's a multiple of 10, and the player
    is outlined in magenta. Map colours show paint but not slopes; check slopes with read_area.
    """
    args: dict = {"x": x, "y": y, "width": width, "height": height}
    if scale is not None:
        args["scale"] = scale
    result = call("render_area", args)
    png = base64.b64decode(result.pop("png_base64"))
    return [Image(data=png, format="png"), json.dumps(result, indent=1)]


@mcp.tool()
def lookup_items(
    query: str,
    kind: Literal["any", "block", "wall", "furniture"] = "any",
    limit: int = 20,
):
    """Search placeable items by in-game name, e.g. "brick", "dynasty", "glass wall".

    Each match says what it places: a block, platform, wall, or furniture (with its size in
    tiles). Use the name as "block" or "wall" in the building tools. Up to 50 results.
    """
    return call("lookup_items", {"query": query, "kind": kind, "limit": limit})


# ---------- building ----------


class LegendEntry(BaseModel):
    """What one blueprint character places. Give exactly one of block or wall."""

    block: str | None = Field(default=None, description='Block or platform item name, e.g. "Gray Brick", "Wood Platform".')
    wall: str | None = Field(default=None, description='Wall item name, e.g. "Wood Wall".')
    paint: str | None = Field(default=None, description='Paint name, e.g. "Red", "Deep Blue", "White".')
    slope: Slope | None = Field(default=None, description="Block shape; blocks only. Default full.")


@mcp.tool()
def place_blueprint(
    x: int,
    y: int,
    legend: dict[str, LegendEntry],
    tiles: list[str] | None = None,
    walls: list[str] | None = None,
):
    """Build a whole structure from text grids in one call (one undo step). (x, y) is the top-left tile.

    tiles and walls are lists of rows, top row first, one character per tile, both starting at
    (x, y). In every layer '.' (or a space) leaves the tile as it is and '_' makes it empty.
    Every other character must be in the legend: a single character mapped to
    {"block": ..., "paint"?, "slope"?} (tiles layer) or {"wall": ..., "paint"?} (walls layer).

    Example, a small house with a sloped red roof, platform floor and a door gap on the left:
      legend: {"#": {"block": "Wood"}, "=": {"block": "Wood Platform"}, "r": {"block": "Red Brick"},
               "/": {"block": "Red Brick", "slope": "bottom-right"},
               "\\\\": {"block": "Red Brick", "slope": "bottom-left"}, "w": {"wall": "Wood Wall"}}
      tiles: ["..../\\\\....", ".../rr\\\\...", "../rrrr\\\\..", "./rrrrrr\\\\.", "/rrrrrrrr\\\\",
              "#________#", "_________#", "_________#", "_________#", "#========#"]
      walls: ["..........", "..........", "..........", "..........", "..........",
              ".wwwwwwww.", ".wwwwwwww.", ".wwwwwwww.", ".wwwwwwww.", ".........."]
    The mod places removals first, then blocks from the bottom up, then walls. Up to 200 x 150.
    Furniture (doors, tables, chairs, torches) comes in a later phase.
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
    return call("place_blueprint", args)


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
    protected object was added or removed in that area since the build.
    """
    return call("undo_last")


@mcp.tool()
def say(text: str):
    """Post a message in the game's chat, shown as "[Claude] <text>". Up to 500 characters."""
    call("say", {"text": text})
    return "Posted in game chat."


def main() -> None:
    mcp.run()


if __name__ == "__main__":
    main()
