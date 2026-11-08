"""Phase 5 check, run against the live game through the MCP server (the way Claude uses it).

1. lookup_items describes furniture: size, what it needs, and whether the builder places it.
2. An empty house shell is built; check_housing says it's not valid and names the missing furniture.
3. place_furniture adds a door, table, chair and torch; check_housing says it's valid.
4. Undo removes just the furniture (invalid again); a blueprint with an objects layer puts it back.
5. Refusals: a chest, furniture in mid-air (reported with what it needs), a block given as furniture.

The furnished house is LEFT STANDING so a town NPC can move in; /mcp undo steps back through it.
Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_phase5.py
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
    "r": {"block": "Red Brick"},
    "L": {"block": "Red Brick", "slope": "bottom-right"},
    "R": {"block": "Red Brick", "slope": "bottom-left"},
    "w": {"wall": "Wood Wall"},
    "D": {"object": "Wooden Door"},
    "C": {"object": "Wooden Chair", "facing": "right"},
    "A": {"object": "Wooden Table"},
    "T": {"object": "Torch"},
}
TILES = [
    ".....LR.....",
    "....LrrR....",
    "...LrrrrR...",
    "..LrrrrrrR..",
    ".LrrrrrrrrR.",
    "LrrrrrrrrrrR",
    "#__________#",
    "___________#",
    "___________#",
    "___________#",
    "############",
]
WALLS = ["............"] * 6 + [".wwwwwwwwww."] * 4 + ["............"]
OBJECTS = ["............"] * 7 + ["........T...", "............", "D..CA......."]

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


def furniture_at(hx: int, hy: int) -> list[dict]:
    """The OBJECTS layer as place_furniture items."""
    items = []
    for r, row in enumerate(OBJECTS):
        for c, ch in enumerate(row):
            if ch != ".":
                entry = {"x": hx + c, "y": hy + r, "item": LEGEND[ch]["object"]}
                if "facing" in LEGEND[ch]:
                    entry["facing"] = LEGEND[ch]["facing"]
                items.append(entry)
    return items


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))

    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            names = {t.name for t in (await session.list_tools()).tools}
            check("new tools listed", {"place_furniture", "check_housing"} <= names, str(names))

            # ---------- 1. lookup ----------
            print("\n1. Furniture lookup")
            r, _ = await tool(session, "lookup_items", {"query": "wooden table", "kind": "furniture"})
            top = r["matches"][0] if r and r["matches"] else {}
            check("Wooden Table: 3x2, needs listed", top.get("size") == "3x2" and "needs" in top, json.dumps(top))
            r, _ = await tool(session, "lookup_items", {"query": "wooden door", "kind": "furniture"})
            top = r["matches"][0] if r and r["matches"] else {}
            check("Wooden Door: 1x3, needs a block above", top.get("size") == "1x3" and "above" in str(top.get("needs")), json.dumps(top))
            r, _ = await tool(session, "lookup_items", {"query": "chest", "kind": "furniture"})
            chest = next((m for m in (r or {}).get("matches", []) if m["name"] == "Chest"), {})
            check("Chest is marked can_place=false", chest.get("can_place") is False, json.dumps(chest))

            # ---------- 2. empty shell ----------
            ctx, _ = await tool(session, "get_context")
            p = ctx["player"]
            ground = p["ground_y_below"] or p["feet_y"] + 1
            hx = p["body"]["right"] + 4
            hy = ground - len(TILES) + 1
            inside = (hx + 6, hy + 8)
            print(f"\n2. Empty shell at x {hx}-{hx + 11}, y {hy}-{hy + 10}")

            shell, err = await tool(session, "place_blueprint", {"x": hx, "y": hy, "legend": LEGEND, "tiles": TILES, "walls": WALLS})
            check("shell built", err is None and shell["failed"] == 0, err or json.dumps(shell))
            if err:
                return 1
            h, err = await tool(session, "check_housing", {"x": inside[0], "y": inside[1]})
            print("     ", json.dumps(h)[:300] if h else err)
            check("empty shell is NOT valid", h is not None and h["valid"] is False, err or "")
            check("...because the door gap leaves it open", h is not None and h["enclosed"] is False
                  and any("not enclosed" in s for s in h["problems"]), json.dumps(h))

            # ---------- 3. place_furniture ----------
            print("\n3. place_furniture")
            placed, err = await tool(session, "place_furniture", {"items": furniture_at(hx, hy)})
            check("door, chair, table, torch placed", err is None and placed["failed"] == 0 and placed["changed"] == 4,
                  err or json.dumps(placed))
            h, err = await tool(session, "check_housing", {"x": inside[0], "y": inside[1]})
            print("     ", json.dumps(h)[:300] if h else err)
            check("furnished house IS valid housing", h is not None and h["valid"] is True, json.dumps(h) if h else err)

            # ---------- 4. undo furniture, then blueprint objects layer ----------
            print("\n4. Undo, then the blueprint objects layer")
            await tool(session, "undo_last")
            h, _ = await tool(session, "check_housing", {"x": inside[0], "y": inside[1]})
            check("after undo: not valid again (door gone)", h is not None and h["valid"] is False and h["enclosed"] is False)

            again, err = await tool(session, "place_blueprint", {"x": hx, "y": hy, "legend": LEGEND, "objects": OBJECTS})
            check("objects-only blueprint placed all 4", err is None and again["changed"] == 4 and again["failed"] == 0,
                  err or json.dumps(again))
            h, _ = await tool(session, "check_housing", {"x": inside[0], "y": inside[1]})
            check("valid again", h is not None and h["valid"] is True, json.dumps(h))

            pic = await session.call_tool("render_area", {"x": hx - 4, "y": hy - 3, "width": 20, "height": 16, "scale": 8})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "phase5-house.png").write_bytes(base64.b64decode(image.data))

            # ---------- 5. refusals ----------
            print("\n5. Refusals")
            air = {"x": hx + 2, "y": hy - 15}
            _, err = await tool(session, "place_furniture", {"items": [{**air, "item": "Chest"}]})
            check("chest refused", err is not None and "hold items" in err, err or "accepted!")
            r, err = await tool(session, "place_furniture", {"items": [{**air, "item": "Wooden Chair"}]})
            reason = (r or {}).get("failures") or [{}]
            check("chair in mid-air fails with what it needs", r is not None and r["failed"] == 1
                  and "solid blocks" in str(reason[0].get("why")), err or json.dumps(r))
            _, err = await tool(session, "place_furniture", {"items": [{**air, "item": "Gray Brick"}]})
            check("a block given as furniture is refused", err is not None and "is a block" in err, err or "accepted!")
            _, err = await tool(session, "check_housing", {"x": hx, "y": hy + 10})
            check("check_housing inside a block is refused", err is not None and "inside a block" in err, err or "accepted!")

            await tool(session, "say", {"text": f"Phase 5 test: {passed} passed, {failed} failed. "
                                                 "The furnished house to your right is valid housing; a homeless NPC can move in."})

    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
