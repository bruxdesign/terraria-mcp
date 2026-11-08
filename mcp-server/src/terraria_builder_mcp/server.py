"""The Terraria Builder MCP server: turns Claude's tool calls into commands for the mod."""

from __future__ import annotations

import base64
import json
from typing import Literal

from mcp.server.fastmcp import FastMCP, Image
from pydantic import BaseModel, Field

from .mod_client import call

INSTRUCTIONS = """\
These tools read (and later build in) the player's Terraria world while the game is running.

Coordinates are world tile coordinates: x grows to the right, y grows DOWNWARD (a smaller y is
higher up). One tile is 16 pixels. The player's body is about 2 tiles wide and 3 tall.

Good habits:
- Start with get_context to find the player and the world's layout.
- Use read_area in summary mode first (cheap, covers big areas), then grid mode only on the
  small part you need in detail.
- Use render_area to see what an area actually looks like.
- Chests, signs, item frames, mannequins and similar "protected objects" hold items or text.
  Never plan to build over them.

Building (set_tiles, clear_area, place_walls):
- Each call is one build: it either passes all safety checks and runs, or changes nothing and
  says what's in the way (protected objects, the blocks holding them up, the player's body,
  the world's edge, or more than 200 x 150 tiles).
- Every build saves an undo step first. undo_last reverses the latest one; the player can
  also type /mcp undo in game chat. The last 10 builds can be undone, newest first.
- Blocks are named like the game's internal names: Stone, Dirt, GrayBrick, RedBrick, WoodBlock,
  Platforms... Spaces and case don't matter. An unknown name returns close matches.
- After building, check your work with read_area or render_area.
"""

mcp = FastMCP("terraria-builder", instructions=INSTRUCTIONS)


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
    layers: list[Literal["tiles", "walls", "liquids"]] | None = None,
):
    """Read a rectangle of the world. (x, y) is the top-left tile.

    mode="summary" (up to 400 x 300 tiles): the ground height for each column, the most
    common blocks, walls and liquids, protected objects (chests, signs, item frames...), town
    NPCs, and the player if they're inside. Cheap; use it first.

    mode="grid" (up to 200 x 150 tiles, and at most 30,000 cells across all layers): one text
    grid per requested layer, one character per tile, with a legend. '.' is empty. layers
    defaults to ["tiles"]. Use it on small areas where you need exact detail.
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
    is outlined in magenta. Use it to see how terrain or a finished build looks.
    """
    args: dict = {"x": x, "y": y, "width": width, "height": height}
    if scale is not None:
        args["scale"] = scale
    result = call("render_area", args)
    png = base64.b64decode(result.pop("png_base64"))
    return [Image(data=png, format="png"), json.dumps(result, indent=1)]


class TileChange(BaseModel):
    """One block to place or remove."""

    x: int
    y: int
    block: str | None = Field(
        default=None, description='Block name or ID to place, e.g. "GrayBrick" or "38". Replaces whatever is there.'
    )
    remove: bool = Field(default=False, description="Remove the block here instead of placing one.")


@mcp.tool()
def set_tiles(changes: list[TileChange]):
    """Place or remove individual blocks (and platforms). One call is one build with one undo step.

    Each change is {"x", "y", "block": "<name or ID>"} to place, or {"x", "y", "remove": true}.
    Placing over an existing block replaces it. Removed blocks don't drop items. The whole call
    is refused, with nothing changed, if any tile is part of or holds up a protected object, or
    a solid block would go inside the player. Up to 40,000 changes within 200 x 150 tiles.
    """
    payload = [c.model_dump(exclude_none=True, exclude_defaults=False) for c in changes]
    for c in payload:
        if not c.get("remove"):
            c.pop("remove", None)
    return call("set_tiles", {"changes": payload})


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
def place_walls(x: int, y: int, width: int, height: int, wall: str):
    """Fill a rectangle (up to 200 x 150) with a background wall, replacing any wall there.

    (x, y) is the top-left tile. wall is a wall name or ID, e.g. "Wood", "GrayBrick", "Stone".
    Rooms need a wall behind them to count as NPC housing. One undo step.
    """
    return call("place_walls", {"x": x, "y": y, "width": width, "height": height, "wall": wall})


@mcp.tool()
def undo_last():
    """Undo the most recent build (set_tiles, clear_area or place_walls) exactly.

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
