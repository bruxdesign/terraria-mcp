"""Phase 7 check for liquids, run against the live game through the MCP server.

1. Liquid with nothing holding it in is refused (it would spill), with nothing changed.
2. A stone basin is built and filled with water.
3. Opening the basin's wall, or draining part of the pool, is refused (water would flow).
4. Lava next to the water is refused (they'd mix); lava near the player is refused.
5. Undo empties the pool; undo again removes the basin. Nothing is left behind.

Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_phase7.py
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

BASIN = [
    "S______S",
    "S______S",
    "S______S",
    "SSSSSSSS",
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


async def water_tiles(session, x, y, w, h) -> int:
    r, err = await tool(session, "read_area", {"x": x, "y": y, "width": w, "height": h, "mode": "grid", "layers": ["liquids"]})
    if err:
        raise RuntimeError(err)
    rows = ((r or {}).get("liquids") or {}).get("rows", [])
    return sum(len(row) - row.count(".") for row in rows)


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))

    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            names = {t.name for t in (await session.list_tools()).tools}
            check("place_liquid listed", "place_liquid" in names, str(names))

            ctx, _ = await tool(session, "get_context")
            p = ctx["player"]
            body = p["body"]
            ground = p["ground_y_below"] or p["feet_y"] + 1
            by = ground - len(BASIN)
            # Find open air to the right: no walls and nothing but plants, so the test never
            # builds over the player's own things (undo would restore them, but still).
            bx = body["right"] + 4
            for _ in range(15):
                site, err = await tool(session, "read_area", {"x": bx - 2, "y": by - 1, "width": 12, "height": len(BASIN) + 1})
                if err is None and not site["walls"] and not site["protected_objects"] and site["empty_tiles"] >= site["total_tiles"] - 12:
                    break
                bx += 12
            else:
                check("found open ground for the basin", False, "nothing clear within 180 tiles to the right")
                return 1
            inner = {"x": bx + 1, "y": by, "width": 6, "height": 3}
            print(f"\nBasin at x {bx}-{bx + 7}, y {by}-{by + 3}; inside x {bx + 1}-{bx + 6}, y {by}-{by + 2}")
            before = await water_tiles(session, bx - 2, by - 2, 12, 8)
            check("no liquid at the test site to start with", before == 0, f"found {before}")

            # ---------- 1. spill ----------
            print("\n1. Liquid with nothing holding it in")
            _, err = await tool(session, "place_liquid", {**inner, "liquid": "water"})
            check("refused: it would spill", err is not None and "spill" in err, err or "accepted!")

            # ---------- 2. basin + water ----------
            print("\n2. Basin and water")
            b, err = await tool(session, "place_blueprint", {"x": bx, "y": by, "legend": {"S": {"block": "Stone Block"}}, "tiles": BASIN})
            check("basin built", err is None and b["failed"] == 0, err or json.dumps(b))
            if err:
                return 1
            w, err = await tool(session, "place_liquid", {**inner, "liquid": "water"})
            check("water placed in all 18 tiles", err is None and w["changed"] == 18, err or json.dumps(w))
            await asyncio.sleep(1.5)  # let the liquid simulation run a little
            n = await water_tiles(session, bx, by, 8, 4)
            print(f"      water tiles after settling: {n}")
            check("water stays in the basin", n >= 17, f"found {n}")

            pic = await session.call_tool("render_area", {"x": bx - 3, "y": by - 3, "width": 14, "height": 9, "scale": 8})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "phase7-pool.png").write_bytes(base64.b64decode(image.data))

            # ---------- 3. opening and draining ----------
            print("\n3. Opening the wall, draining part of the pool")
            _, err = await tool(session, "set_tiles", {"changes": [{"x": bx, "y": by + 1, "remove": True}]})
            check("removing the basin wall is refused", err is not None and "flow out" in err, err or "accepted!")
            _, err = await tool(session, "set_tiles", {"changes": [{"x": bx + 7, "y": by + 2, "block": "Stone Block", "slope": "top-left"}]})
            check("sloping the basin wall is refused", err is not None and "flow out" in err, err or "accepted!")
            _, err = await tool(session, "clear_area", {"x": bx + 1, "y": by, "width": 3, "height": 3, "blocks": False, "liquids": True})
            check("draining half the pool is refused", err is not None and "flow in" in err, err or "accepted!")

            # ---------- 4. lava ----------
            print("\n4. Lava")
            _, err = await tool(session, "place_liquid", {"x": bx + 1, "y": by, "width": 1, "height": 3, "liquid": "lava"})
            check("lava next to water is refused", err is not None and "touch" in err, err or "accepted!")
            _, err = await tool(session, "place_liquid", {"x": body["right"] + 1, "y": body["top"], "width": 1, "height": 1, "liquid": "lava"})
            check("lava next to the player is refused", err is not None and "within 3 tiles of the player" in err, err or "accepted!")

            # ---------- 5. undo ----------
            print("\n5. Undo")
            u, err = await tool(session, "undo_last")
            check("undo removes the water", err is None and "place_liquid" in u["undone"], err or json.dumps(u))
            await asyncio.sleep(0.5)
            n = await water_tiles(session, bx - 2, by - 2, 12, 8)
            check("no water left anywhere around", n == 0, f"found {n}")
            u, err = await tool(session, "undo_last")
            check("undo removes the basin", err is None and "place_blueprint" in u["undone"], err or json.dumps(u))

            await tool(session, "say", {"text": f"Phase 7 liquid test: {passed} passed, {failed} failed."})

    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
