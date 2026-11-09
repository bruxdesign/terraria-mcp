"""Wiring W1 check against the live game: lay wire and actuators, read them back, remove some,
undo, and the refusals. Leaves a small test rig standing for an in-game check:

    switch A (red wire) -> a torch: flipping it turns the torch off and on
    switch B (blue wire) -> three actuated bricks: flipping it makes them vanish and come back

Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_wiring_w1.py
(/mcp undo removes the rig afterwards; it's one build.)
"""

from __future__ import annotations

import asyncio
import json
import sys
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

HERE = Path(__file__).parent

# 14 wide, 6 tall. Floor in row 5; the brick "gate" is column 7, rows 2-4.
LEGEND = {"#": {"block": "Stone Slab"}, "G": {"block": "Gray Brick"}, "w": {"wall": "Gray Brick Wall"},
          "S": {"object": "Switch"}, "T": {"object": "Torch"}}
TILES = [
    "..............",
    "..............",
    ".......G......",
    ".......G......",
    ".......G......",
    "##############",
]
WALLS = [".............."] + ["wwwwwwwwwwwwww"] * 4 + [".............."]
OBJECTS = [
    "..............",
    "..............",
    "...........T..",
    "..S.S.........",   # switch A at column 2, switch B at column 4
    "..............",
    "..............",
]
WIRES = [
    "..............",
    "..rrrrrrrrrr..",   # red runs above the gate (an actuator on any wire colour would switch)
    "..r....b...r..",   # red down to the torch; blue on the gate's top brick
    "..r.bbbb......",   # red onto switch A; blue from switch B to the gate
    ".......b......",
    "..............",
]
ACTUATORS = [
    "..............",
    "..............",
    ".......a......",
    ".......a......",
    ".......a......",
    "..............",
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


async def main() -> int:
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            ctx, _ = await tool(session, "get_context")
            p = ctx["player"]
            # Ground height per column around the player; the rig's floor sits on the highest point
            # of a nearly flat 14-column stretch with nothing built, growing or stored above it.
            area, _ = await tool(session, "read_area", {"x": p["x"] - 200, "y": p["feet_y"] - 50, "width": 400, "height": 90})
            ground = {}
            for seg in area["ground"]:
                for gx in range(seg["from_x"], seg["to_x"] + 1):
                    ground[gx] = seg["ground_y"]
            for dx in sorted(range(-190, 180), key=abs):
                x = p["x"] + dx
                if x <= p["x"] + 3 and x + 14 >= p["x"] - 3:
                    continue
                gys = [ground.get(x + c) for c in range(14)]
                if None in gys or max(gys) - min(gys) > 1:
                    continue
                top = min(gys) - 6
                site, err = await tool(session, "read_area", {"x": x - 1, "y": top - 1, "width": 16, "height": 7})
                if err is None and not site["walls"] and not site["protected_objects"] and not site["town_npcs"] \
                        and site["empty_tiles"] >= site["total_tiles"] - 6:
                    break
            else:
                check("found open ground", False, "nothing flat and clear within 190 tiles")
                return 1
            print(f"\nTest rig at x {x}-{x + 13}, y {top}-{top + 5} (player at x {p['x']})")

            print("\n1. Blueprint with wires and actuators")
            r, err = await tool(session, "place_blueprint", {"x": x, "y": top, "legend": LEGEND, "tiles": TILES, "walls": WALLS,
                                                             "objects": OBJECTS, "wires": WIRES, "actuators": ACTUATORS})
            check("rig built", err is None and r["failed"] == 0, err or json.dumps(r))
            if err:
                return 1
            g, err = await tool(session, "read_area", {"x": x, "y": top, "width": 14, "height": 6, "mode": "grid", "layers": ["wires", "actuators"]})
            check("wires read back exactly as laid", err is None and g["wires"]["rows"] == WIRES, err or "\n" + "\n".join(g["wires"]["rows"]))
            check("actuators read back exactly as placed", err is None and g["actuators"]["rows"] == ACTUATORS, err or "\n" + "\n".join(g["actuators"]["rows"]))

            print("\n2. set_wires: remove, add, undo")
            gap = {"wires": [{"color": "red", "path": [{"x": x + 9, "y": top + 1}, {"x": x + 10, "y": top + 1}], "remove": True}]}
            r, err = await tool(session, "set_wires", gap)
            check("two red tiles removed", err is None and r["changed"] == 2, err or json.dumps(r))
            g, _ = await tool(session, "read_area", {"x": x, "y": top + 1, "width": 14, "height": 1, "mode": "grid", "layers": ["wires"]})
            check("gap shows in the wires layer", g["wires"]["rows"][0] == "..rrrrrrr..r..", g["wires"]["rows"][0])
            r, err = await tool(session, "set_wires", {"wires": [{"color": ["green", "yellow"], "path": [{"x": x, "y": top + 4}, {"x": x, "y": top + 2}, {"x": x + 1, "y": top + 2}]}]})
            check("green+yellow run with a corner laid", err is None and r["changed"] == 4, err or json.dumps(r))
            g, _ = await tool(session, "read_area", {"x": x, "y": top + 2, "width": 3, "height": 3, "mode": "grid", "layers": ["wires"]})
            check("mixed colours read back as '6'", g["wires"]["rows"] == ["66r", "6.r", "6.."], str(g["wires"]["rows"]))
            for _ in range(2):
                await tool(session, "undo_last")
            g, _ = await tool(session, "read_area", {"x": x, "y": top, "width": 14, "height": 6, "mode": "grid", "layers": ["wires"]})
            check("two undos restore the wiring exactly", g["wires"]["rows"] == WIRES, "\n" + "\n".join(g["wires"]["rows"]))

            print("\n3. Refusals and checks")
            r, err = await tool(session, "set_wires", {"actuators": [{"x": x + 5, "y": top}]})
            check("actuator on empty space fails with a reason", r is not None and r["failed"] == 1 and "no block" in str(r["failures"]), err or json.dumps(r))
            _, err = await tool(session, "set_wires", {"wires": [{"color": "red", "path": [{"x": x, "y": top}, {"x": x + 2, "y": top + 1}]}]})
            check("a diagonal step is refused, suggesting a corner", err is not None and "corner point" in err, err or "accepted!")
            _, err = await tool(session, "set_wires", {"wires": [{"color": "purple", "path": [{"x": x, "y": top}]}]})
            # Refused by the server's schema (red/blue/green/yellow only) before it reaches the mod;
            # the mod refuses it too if called directly.
            check("an unknown colour is refused", err is not None and ("unknown wire colour" in err or "'red', 'blue', 'green' or 'yellow'" in err), err or "accepted!")
            _, err = await tool(session, "place_blueprint", {"x": x, "y": top, "legend": {}, "wires": ["..q"]})
            check("an unknown wires character is refused", err is not None and "isn't a wire character" in err, err or "accepted!")

            print(f"\nThe rig stays for an in-game check, at x {x}-{x + 13}, y {top}-{top + 5}:")
            print("  switch A (left) toggles the torch on the right; switch B toggles the three-brick gate.")
    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
