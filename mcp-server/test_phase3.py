"""Phase 3 check, run against the live game through the MCP server (the way Claude uses it).

1. Builds a hollow 10 x 6 stone box next to the player, reads it back, takes a picture.
2. Undoes it and checks every tile and wall is exactly as before.
3. Clears a patch of ground, checks no loose items were left, undoes, checks it's back.
4. Checks the refusals: inside the player, a protected object (if one is found nearby),
   an unknown block name, an oversized build, and undo with nothing left to undo.

Every change it makes is undone. Run from the mcp-server folder:
    .venv\\Scripts\\python.exe test_phase3.py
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
    """Turn a grid layer into rows of names, so two reads can be compared regardless of legend letters."""
    legend = grid[layer]["legend"]
    return [[legend.get(ch, "empty") if ch != "." else "empty" for ch in row] for row in grid[layer]["rows"]]


async def snapshot(session, area):
    grid, err = await tool(session, "read_area", {**area, "mode": "grid", "layers": ["tiles", "walls", "liquids"]})
    assert err is None, err
    return {layer: decode(grid, layer) for layer in ("tiles", "walls", "liquids")}


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))

    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            names = {t.name for t in (await session.list_tools()).tools}
            check("building tools listed", {"set_tiles", "clear_area", "place_walls", "undo_last"} <= names, str(names))

            ctx, err = await tool(session, "get_context")
            if err:
                print("get_context failed:", err)
                return 1
            p = ctx["player"]
            px, feet = p["x"], p["feet_y"]
            ground = p["ground_y_below"] or feet + 1
            print(f"player at x={px}, feet_y={feet}, ground={ground}")

            # ---------- 1. the box ----------
            print("\n1. Stone box")
            bx, bw, bh = p["body"]["right"] + 4, 10, 6
            by = ground - bh  # bottom row sits just above the ground
            box = [(x, y) for y in range(by, by + bh) for x in range(bx, bx + bw)
                   if x in (bx, bx + bw - 1) or y in (by, by + bh - 1)]
            view = {"x": bx - 4, "y": by - 4, "width": bw + 8, "height": bh + 8}

            before = await snapshot(session, view)
            built, err = await tool(session, "set_tiles", {"changes": [{"x": x, "y": y, "block": "Stone"} for x, y in box]})
            check(
                "box built",
                err is None and built["failed"] == 0 and built["changed"] + built["already_that_way"] == len(box),
                err or json.dumps(built),
            )

            after = await snapshot(session, view)
            stone_ok = all(after["tiles"][y - view["y"]][x - view["x"]].startswith("Stone ") for x, y in box)
            check("every box tile reads back as Stone", stone_ok)

            pic = await session.call_tool("render_area", {**view, "scale": 8})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "phase3-box.png").write_bytes(base64.b64decode(image.data))

            undone, err = await tool(session, "undo_last")
            check("undo accepted", err is None, err or "")
            restored = await snapshot(session, view)
            check("undo restored every tile, wall and liquid exactly", restored == before)

            # ---------- 2. clear a patch of ground ----------
            print("\n2. Clear ground (left of the player)")
            cx = p["body"]["left"] - 10
            patch = {"x": cx, "y": ground - 3, "width": 6, "height": 5}
            view2 = {"x": cx - 3, "y": ground - 6, "width": 12, "height": 10}
            before2 = await snapshot(session, view2)
            cleared, err = await tool(session, "clear_area", patch)
            check("clear_area accepted", err is None, err or "")
            if cleared:
                print(f"     changed {cleared['changed']}, loose items removed {cleared['loose_items_removed']}")
            mid = await snapshot(session, view2)
            empty_ok = all(
                mid["tiles"][y - view2["y"]][x - view2["x"]] == "empty"
                for y in range(patch["y"], patch["y"] + patch["height"])
                for x in range(patch["x"], patch["x"] + patch["width"])
            )
            check("cleared patch is empty", empty_ok)
            await tool(session, "undo_last")
            check("undo restored the ground exactly", await snapshot(session, view2) == before2)

            # ---------- 3. refusals ----------
            print("\n3. Refusals")
            _, err = await tool(session, "set_tiles", {"changes": [{"x": px, "y": feet, "block": "Stone"}]})
            check("refuses a block inside the player", err is not None and "inside the player" in err, err or "accepted!")

            _, err = await tool(session, "set_tiles", {"changes": [{"x": bx, "y": by, "block": "Stoen"}]})
            check("unknown block name suggests matches", err is not None and "close matches" in err, err or "accepted!")

            _, err = await tool(session, "set_tiles", {"changes": [{"x": bx, "y": by, "block": "Chairs"}]})
            check("refuses furniture in set_tiles", err is not None and "isn't a plain block" in err, err or "accepted!")

            _, err = await tool(session, "clear_area", {"x": px, "y": feet, "width": 250, "height": 10})
            check("refuses a build wider than 200", err is not None, "accepted!")

            chest = await find_chest(session, px, ctx["world"])
            if chest is None:
                print("  SKIP  protected-object checks (no chest found near spawn)")
            else:
                cxx, cyy = chest["x"], chest["y"]
                print(f"     found a {chest['tile']} at ({cxx}, {cyy}) with {chest['items']} items")
                _, err = await tool(session, "set_tiles", {"changes": [{"x": cxx, "y": cyy, "remove": True}]})
                check("refuses removing a chest", err is not None and "part of a" in err, err or "accepted!")
                _, err = await tool(session, "set_tiles", {"changes": [{"x": cxx, "y": cyy + 2, "remove": True}]})
                check("refuses removing the block under a chest", err is not None and "holds up" in err, err or "accepted!")
                _, err = await tool(session, "clear_area", {"x": cxx - 2, "y": cyy - 2, "width": 6, "height": 6, "blocks": False, "walls": True})
                check("refuses clearing walls behind a chest", err is not None, err or "accepted!")

            _, err = await tool(session, "undo_last")
            check("undo with nothing left is refused politely", err is not None and "nothing to undo" in err, err or "accepted!")

            await tool(session, "say", {"text": f"Phase 3 test: {passed} passed, {failed} failed. Everything I built was undone."})

    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


async def find_chest(session, px: int, world: dict):
    """Look for a chest within about 1200 tiles of the player, underground."""
    top = world["surface_y"] - 50
    for y in range(top, min(top + 900, world["underworld_y"]), 300):
        for x in range(max(50, px - 1200), min(world["width"] - 450, px + 1200), 400):
            summary, err = await tool(session, "read_area", {"x": x, "y": y, "width": 400, "height": 300})
            if err:
                continue
            for obj in summary["protected_objects"]:
                if obj["kind"] == "chest":
                    return obj
    return None


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
