"""The Terraria Builder MCP server: turns Claude's tool calls into commands for the mod."""

from __future__ import annotations

import base64
import json
from typing import Literal

from mcp.server.fastmcp import FastMCP, Image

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


@mcp.tool()
def say(text: str):
    """Post a message in the game's chat, shown as "[Claude] <text>". Up to 500 characters."""
    call("say", {"text": text})
    return "Posted in game chat."


def main() -> None:
    mcp.run()


if __name__ == "__main__":
    main()
