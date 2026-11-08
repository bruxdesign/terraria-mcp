"""Phase 4 check, run against the live game through the MCP server (the way Claude uses it).

1. lookup_items finds blocks, platforms (with the right style) and furniture (with size).
2. place_blueprint builds a small wooden house with a sloped red-brick roof next to the player;
   tiles, slopes, walls and empty interior are read back and checked; a picture is saved.
3. The roof is painted Deep Red with set_tiles (paint only), checked, then that paint is undone.
4. Blueprint mistakes are refused with clear messages.

The house is LEFT STANDING so its roof can be checked by eye; /mcp undo removes it.
Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_phase4.py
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
    "#": {"block": "Wood"},
    "=": {"block": "Wood Platform"},
    "r": {"block": "Red Brick"},
    "/": {"block": "Red Brick", "slope": "bottom-right"},
    "\\": {"block": "Red Brick", "slope": "bottom-left"},
    "w": {"wall": "Wood Wall"},
}
TILES = [
    "..../\\....",
    ".../rr\\...",
    "../rrrr\\..",
    "./rrrrrr\\.",
    "/rrrrrrrr\\",
    "#________#",
    "_________#",
    "_________#",
    "_________#",
    "#========#",
]
WALLS = [
    "..........",
    "..........",
    "..........",
    "..........",
    "..........",
    ".wwwwwwww.",
    ".wwwwwwww.",
    ".wwwwwwww.",
    ".wwwwwwww.",
    "..........",
]

passed = 0
failed = 0


def check(name: str, ok: bool, detail: str = "") -> None:
    global passed, failed
    if ok:
        passed += 1
        print(f"  PASS  {name}")
    else:
        failed += 1
        print(f"  FAIL  {name}  {detail}")


def text_of(result) -> str:
    return "\n".join(c.text for c in result.content if getattr(c, "type", "") == "text")


async def tool(session, name, args=None):
    r = await session.call_tool(name, args or {})
    body = text_of(r)
    if r.isError:
        return None, body
    try:
        return json.loads(body), None
    except json.JSONDecodeError:
        return body, None


def decode(grid: dict, layer: str) -> list[list[str]]:
    legend = grid[layer]["legend"]
    return [["empty" if ch == "." else legend.get(ch, "?") for ch in row] for row in grid[layer]["rows"]]


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))

    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            names = {t.name for t in (await session.list_tools()).tools}
            check("new tools listed", {"place_blueprint", "lookup_items", "paint_area"} <= names, str(names))

            # ---------- 1. lookup ----------
            print("\n1. lookup_items")
            r, err = await tool(session, "lookup_items", {"query": "wood platform", "kind": "block"})
            top = r["matches"][0] if r and r["matches"] else {}
            check("Wood Platform is a platform, style 0", top.get("name") == "Wood Platform" and top.get("kind") == "platform" and top.get("style") == 0, json.dumps(top))

            r, err = await tool(session, "lookup_items", {"query": "ebonwood platform"})
            top = r["matches"][0] if r and r["matches"] else {}
            check("Ebonwood Platform has its own style", top.get("kind") == "platform" and (top.get("style") or 0) > 0, json.dumps(top))

            r, err = await tool(session, "lookup_items", {"query": "dynasty chair", "kind": "furniture"})
            top = r["matches"][0] if r and r["matches"] else {}
            check("Dynasty Chair is furniture with a size", top.get("kind") == "furniture" and "x" in str(top.get("size")), json.dumps(top))

            r, err = await tool(session, "lookup_items", {"query": "gray brick wall", "kind": "wall"})
            top = r["matches"][0] if r and r["matches"] else {}
            check("Gray Brick Wall is a wall", top.get("kind") == "wall", json.dumps(top))

            ctx, err = await tool(session, "get_context")
            p = ctx["player"]
            _, err = await tool(session, "set_tiles", {"changes": [{"x": p["x"] + 30, "y": p["feet_y"] - 20, "block": "Stoen"}]})
            check("typo 'Stoen' suggests Stone", err is not None and "Stone" in err and "close matches" in err, err or "accepted!")

            # ---------- 2. the house ----------
            print("\n2. Blueprint house")
            ground = p["ground_y_below"] or p["feet_y"] + 1
            hx = p["body"]["right"] + 4
            hy = ground - len(TILES) + 1  # bottom row of the house replaces the top row of ground
            house, err = await tool(session, "place_blueprint", {"x": hx, "y": hy, "legend": LEGEND, "tiles": TILES, "walls": WALLS})
            check("blueprint accepted", err is None and house["failed"] == 0, err or json.dumps(house))
            if err:
                print("\nCan't continue without the house.")
                return 1
            print(f"     house at x {hx}-{hx + 9}, y {hy}-{hy + 9}: changed {house['changed']}, undo_id {house['undo_id']}")

            grid, err = await tool(session, "read_area", {"x": hx, "y": hy, "width": 10, "height": 10, "mode": "grid",
                                                          "layers": ["tiles", "slopes", "walls", "paint"]})
            tiles, slopes, walls = decode(grid, "tiles"), decode(grid, "slopes"), decode(grid, "walls")

            want_tile = {"#": "WoodBlock", "=": "Platforms", "r": "RedBrick", "/": "RedBrick", "\\": "RedBrick", "_": "empty"}
            want_slope = {"/": "bottom-right", "\\": "bottom-left"}
            tile_bad, slope_bad = [], []
            for row, line in enumerate(TILES):
                for col, ch in enumerate(line):
                    if ch == ".":
                        continue
                    got = tiles[row][col]
                    if not got.startswith(want_tile[ch]):
                        tile_bad.append(f"({col},{row}) want {want_tile[ch]} got {got}")
                    got_slope = slopes[row][col]
                    expect = want_slope.get(ch, "empty")
                    if not got_slope.startswith(expect):
                        slope_bad.append(f"({col},{row}) want {expect} got {got_slope}")
            check("every block and empty interior tile is right", not tile_bad, "; ".join(tile_bad[:5]))
            check("roof slopes are right (◢ on the left, ◣ on the right)", not slope_bad, "; ".join(slope_bad[:5]))

            wall_bad = [f"({c},{r})" for r, line in enumerate(WALLS) for c, ch in enumerate(line)
                        if ch == "w" and not walls[r][c].startswith("Wood")]
            check("all 32 interior walls are Wood", not wall_bad, ", ".join(wall_bad[:5]))

            pic = await session.call_tool("render_area", {"x": hx - 6, "y": hy - 4, "width": 22, "height": 16, "scale": 8})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "phase4-house.png").write_bytes(base64.b64decode(image.data))

            # ---------- 3. paint the roof, then undo just the paint ----------
            print("\n3. Paint")
            roof = [(hx + c, hy + r) for r in range(5) for c, ch in enumerate(TILES[r]) if ch in "r/\\"]
            painted, err = await tool(session, "set_tiles", {"changes": [{"x": x, "y": y, "paint": "Deep Red"} for x, y in roof]})
            check("roof painted Deep Red", err is None and painted["changed"] == len(roof), err or json.dumps(painted))
            g2, _ = await tool(session, "read_area", {"x": hx, "y": hy, "width": 10, "height": 5, "mode": "grid", "layers": ["paint", "slopes"]})
            paint_ok = all(decode(g2, "paint")[y - hy][x - hx].startswith("Deep Red") for x, y in roof)
            check("paint reads back on every roof tile", paint_ok)
            check("painting kept the slopes", decode(g2, "slopes")[0][4].startswith("bottom-right"))

            await tool(session, "undo_last")
            g3, _ = await tool(session, "read_area", {"x": hx, "y": hy, "width": 10, "height": 5, "mode": "grid", "layers": ["paint", "tiles"]})
            check("undo removed only the paint (roof still there, unpainted)",
                  all(ch == "." for row in g3["paint"]["rows"] for ch in row)
                  and decode(g3, "tiles")[4][0].startswith("RedBrick"))

            # ---------- 4. blueprint mistakes ----------
            print("\n4. Blueprint mistakes are refused")
            spot = {"x": hx, "y": hy - 20}
            _, err = await tool(session, "place_blueprint", {**spot, "legend": LEGEND, "tiles": ["#X#"]})
            check("unknown character", err is not None and "isn't in the legend" in err, err or "accepted!")
            _, err = await tool(session, "place_blueprint", {**spot, "legend": LEGEND, "tiles": ["#w#"]})
            check("wall character in the tiles layer", err is not None and "walls layer" in err, err or "accepted!")
            _, err = await tool(session, "place_blueprint", {**spot, "legend": {"=": {"block": "Wood Platform", "slope": "top-left"}}, "tiles": ["="]})
            check("ceiling slope on a platform", err is not None and "platforms can only" in err, err or "accepted!")
            _, err = await tool(session, "place_blueprint", {**spot, "legend": {"#": {"block": "Wood", "wall": "Wood Wall"}}, "tiles": ["#"]})
            check("legend entry with both block and wall", err is not None and "exactly one" in err, err or "accepted!")

            await tool(session, "say", {"text": f"Phase 4 test: {passed} passed, {failed} failed. "
                                                 "The test house is to your right; the roof should look like /\\. /mcp undo removes it."})

    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
