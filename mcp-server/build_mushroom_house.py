"""Builds a mushroom house next to the player: a rounded red cap with white spots on a cream stem
that's narrow under the cap, bulges out and flares at the foot, furnished as valid NPC housing.

It looks for flat, clear ground (no blocks, background walls, chests or NPCs in the way) within
about 200 tiles, places everything in one blueprint (one undo step: /mcp undo step, or undo_last),
checks the housing and saves a picture to smoke-output/mushroom-house.png.

Run from the mcp-server folder:  .venv\\Scripts\\python.exe build_mushroom_house.py
"""

from __future__ import annotations

import asyncio
import base64
import json
import sys
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

HERE = Path(__file__).parent
OUT = HERE / "smoke-output"

LEGEND = {
    "#": {"block": "Red Stucco"},
    "o": {"block": "Smooth Marble Block"},
    "L": {"block": "Red Stucco", "slope": "bottom-right"},
    "R": {"block": "Red Stucco", "slope": "bottom-left"},
    "h": {"block": "Red Stucco", "slope": "half"},
    "q": {"block": "Red Stucco", "slope": "top-right"},
    "p": {"block": "Red Stucco", "slope": "top-left"},
    "s": {"block": "Smooth Sandstone"},
    "l": {"block": "Smooth Sandstone", "slope": "bottom-right"},
    "r": {"block": "Smooth Sandstone", "slope": "bottom-left"},
    # Not "Mushroom Wall": the game doesn't count that wall for housing ("hole in wall is too big").
    "w": {"wall": "Smooth Sandstone Wall"},
    "D": {"object": "Mushroom Door"},
    "C": {"object": "Mushroom Chair", "facing": "right"},
    "A": {"object": "Mushroom Table"},
    "B": {"object": "Mushroom Bed"},
    "N": {"object": "Mushroom Lantern"},
    "T": {"object": "Torch"},
}

# 21 wide, 14 tall. Rows 0-6: the cap (rounded with half blocks where it steps two tiles, slopes
# where it steps one, and ◥ ◤ under the brim tips). Rows 7-12: the stem, a room with walls that
# bulge out; row 13: the floor, flaring at the foot. "_" clears, "." keeps what's there.
TILES = [
    ".......L#####R.......",
    ".....h###o#####h.....",
    "...h##o######o###h...",
    "..L#######o#######R..",
    ".L##o###########o##R.",
    "L#######o####o######R",
    "q###################p",
    # The game's room check floods diagonally too, so where the wall steps outward it's two
    # blocks thick (a sloped outer tile plus a full one inside); a one-block step would leak.
    "......s_______s......",
    ".....ls_______sr.....",
    "....ls_________ss....",
    "....s____________....",
    "....s____________....",
    "....s____________....",
    "...lsssssssssssssr...",
]
WALLS = ["." * 21] * 7 + [
    "......wwwwwwwww......",
    ".....wwwwwwwwwww.....",
    "....wwwwwwwwwwwww....",
    "....wwwwwwwwwwwww....",
    "....wwwwwwwwwwwww....",
    "....wwwwwwwwwwwww....",
    "." * 21,
]
OBJECTS = ["." * 21] * 8 + [
    "..........N..........",   # lantern hanging from the cap (bottom tile in row 8)
    "." * 21,
    ".....T...............",   # torch on the back wall
    "." * 21,
    "......CA...B....D....",   # chair, table, bed, door (bottom-left tiles)
    "." * 21,
]
W, H = 21, len(TILES)
assert all(len(r) == W for r in TILES + WALLS + OBJECTS) and len(WALLS) == len(OBJECTS) == H


def text_of(result) -> str:
    return "\n".join(c.text for c in result.content if getattr(c, "type", "") == "text")


async def call(session, name, args):
    r = await session.call_tool(name, args)
    body = text_of(r)
    return (None, body) if r.isError else (json.loads(body), None)


MAX_UNEVEN = 3        # ground may vary this much under the house; the floor sits on the highest point
FOUNDATION = {"block": "Stone Slab"}


async def find_site(session, px: int, feet: int):
    """(left x, top y, ground heights per column) for the blueprint, or None. The floor (last row)
    sits on the highest ground in the footprint; lower ground gets a foundation."""
    # Trees are never cut (a trunk falls beyond what undo saves), so search wide: 600 tiles each way.
    ground = {}
    for left in range(px - 600, px + 600, 400):
        area, err = await call(session, "read_area", {"x": left, "y": feet - 60, "width": 400, "height": 90})
        if err:
            continue
        for seg in area["ground"]:
            for x in range(seg["from_x"], seg["to_x"] + 1):
                ground[x] = seg["ground_y"]
    # Candidates: flattest first, then nearest the player; never closer than 4 tiles to the player.
    candidates = []
    for dx in range(-595, 575):
        x = px + dx
        if x <= px + 4 and x + W >= px - 4:
            continue
        gys = [ground.get(x + c) for c in range(1, W - 1)]
        if None in gys or max(gys) - min(gys) > MAX_UNEVEN:
            continue
        candidates.append((max(gys) - min(gys), abs(dx), x, min(gys)))
    for _, _, x, high in sorted(candidates):
        top = high - H
        box, err = await call(session, "read_area", {"x": x - 1, "y": top - 1, "width": W + 2, "height": H + 1})
        if err or box["walls"] or box["protected_objects"] or box["town_npcs"]:
            continue
        if box["total_tiles"] - box["empty_tiles"] > 4:   # a few grass plants are fine; trees and buildings aren't
            continue
        return x, top, {c: ground[x + c] for c in range(W)}
    return None


def with_foundation(top: int, ground: dict[int, int]):
    """TILES plus rows under the floor that fill down to the ground wherever it's lower."""
    floor_y = top + H - 1
    floor_cols = [c for c, ch in enumerate(TILES[-1]) if ch != "."]
    depth = max(ground[c] - floor_y - 1 for c in floor_cols)
    rows = []
    for d in range(depth):
        y = floor_y + 1 + d
        rows.append("".join("f" if c in floor_cols and y < ground[c] else "." for c in range(W)))
    return TILES + rows, ["." * W] * len(rows), ["." * W] * len(rows)


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            ctx, _ = await call(session, "get_context", {})
            p = ctx["player"]
            site = await find_site(session, p["x"], p["feet_y"])
            if site is None:
                print("No flat, clear site 21 wide within 200 tiles.")
                return 1
            x, top, ground = site
            tiles, extra_walls, extra_objects = with_foundation(top, ground)
            print(f"Site: x {x}-{x + W - 1}, y {top}-{top + H - 1} (player at x {p['x']}, {x - p['x']:+d} tiles); "
                  f"foundation rows: {len(tiles) - H}")

            legend = {**LEGEND, "f": FOUNDATION}
            r, err = await call(session, "place_blueprint", {"x": x, "y": top, "legend": legend, "tiles": tiles,
                                                             "walls": WALLS + extra_walls, "objects": OBJECTS + extra_objects})
            if err:
                print("Refused:", err)
                return 1
            print(f"Placed: {r['changed']} changed, {r['failed']} failed, undo id {r['undo_id']}")
            for f in r.get("failures") or []:
                print("   failed:", f)

            h, err = await call(session, "check_housing", {"x": x + 9, "y": top + 11})
            print("Housing:", (h or {}).get("verdict"), (h or {}).get("problems"), err or "")

            pic = await session.call_tool("render_area", {"x": x - 3, "y": top - 3, "width": W + 6, "height": H + 5, "scale": 8})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "mushroom-house.png").write_bytes(base64.b64decode(image.data))
                print("Picture: smoke-output/mushroom-house.png")
    return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
