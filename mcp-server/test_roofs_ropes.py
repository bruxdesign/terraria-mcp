"""Check the slope fix and ropes against the live game (Nov 8 builder fixes).

1. A small pitched roof: bottom-right (◢) on the left side, bottom-left (◣) on the right.
   read_area reports those names back, and render_area (which now draws slopes) is saved to
   smoke-output/roof.png so the shape can be checked by eye; compare with the game.
2. Ropes: a rope hung under a beam with set_tiles, and a chain from a blueprint's tiles layer.
   Rope as furniture and a sloped rope are refused with a clear reason.
3. Everything is undone.

Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_roofs_ropes.py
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

ROOF = [
    ".....LR.....",
    "....L##R....",
    "...L####R...",
    "..L######R..",
    ".L########R.",
    "L##########R",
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
    """A read_area grid layer as rows of names ('' for nothing)."""
    g = grid[layer]
    legend = {ch: name.split(" (")[0] for ch, name in g["legend"].items()}
    return [[legend.get(ch, "") for ch in row] for row in g["rows"]]


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            ctx, _ = await tool(session, "get_context")
            p = ctx["player"]
            ground = p["ground_y_below"] or p["feet_y"] + 1

            # Open air to the right, high enough to stay clear of the ground.
            top = ground - 20
            x = p["body"]["right"] + 4
            for _ in range(15):
                site, err = await tool(session, "read_area", {"x": x - 2, "y": top - 1, "width": 18, "height": 18})
                if err is None and not site["walls"] and not site["protected_objects"] and site["empty_tiles"] >= site["total_tiles"] - 4:
                    break
                x += 18
            else:
                check("found open air", False, "nothing clear within 270 tiles to the right")
                return 1
            print(f"\nTest site x {x}-{x + 11}, y {top}-{top + 15}")
            undo_base = 0

            # ---------- 1. roof ----------
            print("\n1. Roof slopes")
            legend = {"#": {"block": "Red Brick"}, "L": {"block": "Red Brick", "slope": "bottom-right"},
                      "R": {"block": "Red Brick", "slope": "bottom-left"}}
            r, err = await tool(session, "place_blueprint", {"x": x, "y": top, "legend": legend, "tiles": ROOF})
            check("roof built", err is None and r["failed"] == 0, err or json.dumps(r))
            if err:
                return 1
            undo_base += 1
            g, _ = await tool(session, "read_area", {"x": x, "y": top, "width": 12, "height": 6, "mode": "grid", "layers": ["slopes"]})
            slopes = decode(g, "slopes")
            left_ok = all(slopes[i][5 - i].startswith("bottom-right") for i in range(6))
            right_ok = all(slopes[i][6 + i].startswith("bottom-left") for i in range(6))
            check("left side reads back bottom-right ◢", left_ok, str(slopes))
            check("right side reads back bottom-left ◣", right_ok, str(slopes))
            pic = await session.call_tool("render_area", {"x": x - 2, "y": top - 2, "width": 16, "height": 10, "scale": 8})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "roof.png").write_bytes(base64.b64decode(image.data))
            check("roof picture saved (smoke-output/roof.png)", image is not None)

            # ---------- 2. ropes ----------
            print("\n2. Ropes")
            r, _ = await tool(session, "lookup_items", {"query": "rope"})
            rope = next((m for m in (r or {}).get("matches", []) if m["name"] == "Rope"), {})
            check("lookup: Rope is kind 'rope'", rope.get("kind") == "rope", json.dumps(rope))

            bx, by = x + 2, top + 8
            changes = [{"x": bx + i, "y": by, "block": "Wood"} for i in range(5)]
            changes += [{"x": bx + 1, "y": by + 1 + i, "block": "Rope"} for i in range(6)]
            r, err = await tool(session, "set_tiles", {"changes": changes})
            check("beam and 6 rope segments placed with set_tiles", err is None and r["failed"] == 0 and r["changed"] == 11, err or json.dumps(r))
            if err is None:
                undo_base += 1

            chain = ["#####", "...C.", "...C.", "...C.", "...C."]
            r, err = await tool(session, "place_blueprint", {"x": bx, "y": by, "legend": {"#": {"block": "Wood"}, "C": {"block": "Chain"}}, "tiles": chain})
            check("chain placed from a blueprint's tiles layer", err is None and r["failed"] == 0, err or json.dumps(r))
            if err is None:
                undo_base += 1

            g, _ = await tool(session, "read_area", {"x": bx, "y": by, "width": 5, "height": 7, "mode": "grid", "layers": ["tiles"]})
            tiles = decode(g, "tiles")
            check("rope column reads back as Rope", all(tiles[1 + i][1] == "Rope" for i in range(6)), str(tiles))
            check("chain column reads back as Chain", all(tiles[1 + i][3] == "Chain" for i in range(4)), str(tiles))

            _, err = await tool(session, "place_furniture", {"items": [{"x": bx + 4, "y": by + 3, "item": "Rope"}]})
            check("rope as furniture is refused, pointing to set_tiles", err is not None and "is a rope" in err, err or "accepted!")
            _, err = await tool(session, "set_tiles", {"changes": [{"x": bx + 4, "y": by + 3, "block": "Rope", "slope": "bottom-right"}]})
            check("sloped rope is refused", err is not None and "can't be sloped" in err, err or "accepted!")

            pic = await session.call_tool("render_area", {"x": x - 2, "y": top - 2, "width": 16, "height": 18, "scale": 8})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "roof-and-ropes.png").write_bytes(base64.b64decode(image.data))

            # ---------- 3. undo ----------
            print("\n3. Undo")
            for _ in range(undo_base):
                u, err = await tool(session, "undo_last")
                if err:
                    check("undo", False, err)
                    break
            site, _ = await tool(session, "read_area", {"x": x - 2, "y": top - 1, "width": 18, "height": 18})
            check("test site is empty again", site["empty_tiles"] >= site["total_tiles"] - 4, json.dumps(site.get("tiles")))

    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
