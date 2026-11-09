"""Wiring W3 check against the live game.

A. Every wiring component placed on a test strip, one call each (so a failure names the part),
   then undone: switch, lever, timer, pressure plate, junction box, pixel box, wire bulb, logic
   sensors, and a logic gate with two lamps stacked on it.
B. A logic sensor's tile entity: made on placement, gone when the sensor is removed, back when
   that removal is undone, gone again when the placement is undone.
C. A circuit board, LEFT STANDING for an in-game check (one build: /mcp undo removes it):
     1. pressure plate -> door          (step on the plate: the door opens; again: it closes)
     2. AND lock: switch 1 -> lamp 1, switch 2 -> lamp 2, both on an AND gate -> door 2
        (door 2 opens only when both switches are on)
     3. "player above" sensor -> torch   (walk over the sensor: the torch switches)

Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_wiring_w3.py
"""

from __future__ import annotations

import asyncio
import base64
import json
import sys
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

from terraria_builder_mcp.mod_client import call as mod_call   # for the tile_entities test helper

HERE = Path(__file__).parent
OUT = HERE / "smoke-output"

STRIP_W = 44
COMPONENTS = ["Switch", "Lever", "1 Second Timer", "Red Pressure Plate", "Junction Box", "Pixel Box",
              "Wire Bulb", "Logic Sensor (Day)", "Logic Sensor (Player Above)", "Logic Gate (AND)"]

# The circuit board: 22 wide, 7 tall, floor in row 6, pillars over the two doors.
BOARD_LEGEND = {
    "#": {"block": "Stone Slab"}, "P": {"block": "Gray Brick"}, "w": {"wall": "Gray Brick Wall"},
    "D": {"object": "Wooden Door"}, "p": {"object": "Red Pressure Plate"}, "S": {"object": "Switch"},
    "G": {"object": "Logic Gate (AND)"}, "L": {"object": "Logic Gate Lamp (Off)"},
    "s": {"object": "Logic Sensor (Player Above)"}, "T": {"object": "Torch"},
}
BW = 22   # board width (the land here is rugged, so it's kept narrow)
BOARD_TILES = ["....P........P........"] * 3 + ["." * BW] * 3 + ["#" * BW]
BOARD_WALLS = ["w" * BW] * 6 + ["." * BW]
BOARD_OBJECTS = [
    "." * BW,
    "." * BW,
    "........S.............",   # switch 2 (high on the wall)
    "..........L.........T.",   # lamp 2; torch
    ".......S..L...........",   # switch 1; lamp 1
    ".p..D.....G..D..s.....",   # plate, door 1, AND gate, door 2, sensor
    "." * BW,
]
BOARD_WIRES = [
    "." * BW,
    "." * BW,
    "........ggg...........",   # green: switch 2 -> over to lamp 2's column
    "..........g.....rrrrr.",   # green onto lamp 2; red: sensor up and over to the torch
    ".......bbbb.....r.....",   # blue: switch 1 -> lamp 1; red up from the sensor
    ".rrrr.....yyyy..r.....",   # red: plate -> door 1; yellow: gate -> door 2; red on the sensor
    "." * BW,
]
SENSOR_COL, GATE_COL = 16, 10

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


async def find_site(session, p, width, height, near=200, lift=0, uneven=4):
    """Left x and top y of a clear box `width` x `height` whose bottom row sits on the highest
    ground below it (lower ground just leaves a gap under the floor), or `lift` tiles above it."""
    ground = {}
    for left in range(p["x"] - near, p["x"] + near, 400):
        area, _ = await tool(session, "read_area", {"x": left, "y": p["feet_y"] - 60, "width": min(400, p["x"] + near - left), "height": 110})
        for seg in (area or {}).get("ground", []):
            for gx in range(seg["from_x"], seg["to_x"] + 1):
                ground[gx] = seg["ground_y"]
    for dx in sorted(range(-near + 10, near - width - 10), key=abs):
        x = p["x"] + dx
        if x <= p["x"] + 3 and x + width >= p["x"] - 3:
            continue
        gys = [ground.get(x + c) for c in range(width)]
        if None in gys or (lift == 0 and max(gys) - min(gys) > uneven):
            continue
        top = min(gys) - height - lift
        site, err = await tool(session, "read_area", {"x": x - 1, "y": top - 1, "width": width + 2, "height": height + 1})
        if err is None and not site["walls"] and not site["protected_objects"] and not site["town_npcs"] \
                and site["empty_tiles"] >= site["total_tiles"] - 6:
            return x, top, {c: gys[c] for c in range(width)}
    return None


def foundation(top: int, height: int, ground: dict[int, int], width: int) -> list[str]:
    """Rows under a floor (the last of `height` rows) that fill down to lower ground."""
    floor_y = top + height - 1
    depth = max(ground[c] - floor_y - 1 for c in range(width))
    return ["".join("#" if floor_y + 1 + d < ground[c] else "." for c in range(width)) for d in range(depth)]


def sensors_at(x, y, w=1, h=1):
    return [e for e in mod_call("tile_entities", {"x": x, "y": y, "width": w, "height": h})["entities"] if e["type"] == "TELogicSensor"]


async def part_a_b(session, p) -> None:
    print("\nA. Placing each component")
    site = await find_site(session, p, STRIP_W, 6, lift=12)   # floats in clear air; it has its own floor
    if not site:
        check("found a site for the test strip", False)
        return
    sx, sy, _ = site
    floor = sy + 5
    r, err = await tool(session, "place_blueprint", {"x": sx, "y": sy, "legend": {"#": {"block": "Stone Slab"}, "w": {"wall": "Gray Brick Wall"}},
                                                     "tiles": ["." * STRIP_W] * 5 + ["#" * STRIP_W], "walls": ["w" * STRIP_W] * 5 + ["." * STRIP_W]})
    check("test strip built", err is None and r["failed"] == 0, err or json.dumps(r))
    steps = 1
    for i, item in enumerate(COMPONENTS):
        cx = sx + 2 + 4 * i
        r, err = await tool(session, "place_furniture", {"items": [{"x": cx, "y": floor - 1, "item": item}]})
        ok = err is None and r["failed"] == 0 and r["changed"] == 1
        why = err or (r["failures"][0]["why"] if r and r.get("failures") else json.dumps(r))
        check(f"{item} places", ok, why)
        if r and r.get("undo_id"):
            steps += 1
    gate_x = sx + 2 + 4 * (len(COMPONENTS) - 1)
    r, err = await tool(session, "place_furniture", {"items": [{"x": gate_x, "y": floor - 2, "item": "Logic Gate Lamp (Off)"},
                                                               {"x": gate_x, "y": floor - 3, "item": "Logic Gate Lamp (On)"}]})
    check("two lamps stack on the gate", err is None and r["failed"] == 0 and r["changed"] == 2,
          err or json.dumps(r.get("failures") if r else r))
    if r and r.get("undo_id"):
        steps += 1
    pic = await session.call_tool("render_area", {"x": sx - 1, "y": sy - 1, "width": STRIP_W + 2, "height": 8, "scale": 8})
    image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
    if image:
        (OUT / "w3-components.png").write_bytes(base64.b64decode(image.data))
    day_x = sx + 2 + 4 * COMPONENTS.index("Logic Sensor (Day)")
    check("the placed Day sensor has its tile entity", len(sensors_at(day_x, floor - 1)) == 1, str(sensors_at(day_x, floor - 1)))
    for _ in range(steps):
        await tool(session, "undo_last")
    check("strip undone, no sensor entities left behind", sensors_at(sx, sy, STRIP_W, 6) == [], str(sensors_at(sx, sy, STRIP_W, 6)))

    # ---------- B. sensor entity lifecycle ----------
    print("\nB. A logic sensor's tile entity through build and undo")
    r, err = await tool(session, "place_blueprint", {"x": sx, "y": sy, "legend": {"#": {"block": "Stone Slab"}, "w": {"wall": "Gray Brick Wall"},
                                                                               "N": {"object": "Logic Sensor (Night)"}},
                                                     "tiles": ["......", "......", "######"], "walls": ["wwwwww", "wwwwww", "......"],
                                                     "objects": ["......", "..N...", "......"]})
    nx, ny = sx + 2, sy + 1
    check("Night sensor built with its entity", err is None and len(sensors_at(nx, ny)) == 1, err or str(sensors_at(nx, ny)))
    first_id = (sensors_at(nx, ny) or [{}])[0].get("id")
    r, err = await tool(session, "clear_area", {"x": nx, "y": ny, "width": 1, "height": 1})
    check("removing the sensor removes its entity", err is None and sensors_at(nx, ny) == [], err or str(sensors_at(nx, ny)))
    u, err = await tool(session, "undo_last")
    back = sensors_at(nx, ny)
    check("undoing the removal brings the sensor and a new entity back", err is None and len(back) == 1 and back[0]["check"] == "Night",
          err or str(back))
    check("undo reports the recreated entity", u is not None and u.get("sensor_entities_fixed") == "0 removed, 1 recreated", json.dumps(u))
    u, err = await tool(session, "undo_last")
    check("undoing the build removes the entity quietly", err is None and sensors_at(nx, ny) == [] and u.get("sensor_entities_fixed") == "1 removed, 0 recreated",
          err or f"{sensors_at(nx, ny)} {json.dumps(u)}")
    print(f"      (entity ids: first {first_id}, recreated {back[0]['id'] if back else None})")



async def part_c(session, p) -> None:
    print("\nC. Circuit board (left standing)")
    # Its floor sits on the highest ground; a stone foundation fills down to lower ground.
    site = await find_site(session, p, BW, 7, near=400, uneven=8)
    if not site:
        check("found a site for the circuit board", False)
        return
    bx, by, ground = site
    base = foundation(by, 7, ground, BW)
    r, err = await tool(session, "place_blueprint", {"x": bx, "y": by, "legend": BOARD_LEGEND, "tiles": BOARD_TILES + base,
                                                     "walls": BOARD_WALLS, "objects": BOARD_OBJECTS, "wires": BOARD_WIRES})
    check("circuit board built", err is None and r["failed"] == 0, err or json.dumps(r.get("failures") if r else r))
    g, _ = await tool(session, "read_area", {"x": bx, "y": by, "width": BW, "height": 7, "mode": "grid", "layers": ["wires"]})
    check("board wiring reads back as designed", g["wires"]["rows"] == BOARD_WIRES, "\n" + "\n".join(g["wires"]["rows"]))
    check("board sensor has its entity", len(sensors_at(bx + SENSOR_COL, by + 5)) == 1, str(sensors_at(bx + SENSOR_COL, by + 5)))
    pic = await session.call_tool("render_area", {"x": bx - 2, "y": by - 2, "width": BW + 4, "height": 11 + len(base), "scale": 8, "wires": True})
    image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
    if image:
        (OUT / "w3-board.png").write_bytes(base64.b64decode(image.data))
    dx = bx + BW // 2 - p["x"]
    dy = by + 6 - (p["feet_y"] + 1)
    print(f"\n  Board at x {bx}-{bx + BW - 1}, floor at y {by + 6} (foundation rows: {len(base)}): "
          f"{abs(dx)} tiles {'east' if dx > 0 else 'west'} and {abs(dy)} tiles {'up' if dy < 0 else 'down'} from the player "
          f"(player at {p['x']}, {p['feet_y']}).")


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            ctx, _ = await tool(session, "get_context")
            p = ctx["player"]
            if "board" not in sys.argv[1:]:          # `python test_wiring_w3.py board` runs only part C
                await part_a_b(session, p)
            await part_c(session, p)
    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
