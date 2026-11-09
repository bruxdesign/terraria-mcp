"""Wiring W4 check against the live game: the trigger tool.

A rig floating in clear air (it has its own floor) with four circuits:
  1. switch A -> torch                                   (red)
  2. AND lock: switch 1 -> lamp 1, switch 2 -> lamp 2 on an AND gate -> door   (blue, green, yellow)
  3. 1-second timer -> torch                             (red)
  4. switch D -> lamp on an XOR gate -> gate output -> DART TRAP   (red, yellow): must be refused,
     which means the trace has to follow the signal through the gate to find the trap.
Everything is triggered, checked, undone; then the rig is removed.

Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_wiring_w4.py
"""

from __future__ import annotations

import asyncio
import json
import sys
import time
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

from test_wiring_w3 import find_site, tool   # same site search and tool helper

HERE = Path(__file__).parent
W = 31

LEGEND = {
    "#": {"block": "Stone Slab"}, "P": {"block": "Gray Brick"}, "w": {"wall": "Gray Brick Wall"},
    "S": {"object": "Switch"}, "T": {"object": "Torch"}, "D": {"object": "Wooden Door"},
    "G": {"object": "Logic Gate (AND)"}, "X": {"object": "Logic Gate (XOR)"}, "L": {"object": "Logic Gate Lamp (Off)"},
    "M": {"object": "1 Second Timer"}, "R": {"object": "Dart Trap"},
}
TILES = [".............P................."] * 3 + ["." * W] * 3 + ["#" * W]
WALLS = ["w" * W] * 6 + ["." * W]
OBJECTS = [
    "." * W,
    "." * W,
    "....T...S......................",   # torch 1; switch 2
    "..........L........T...........",   # lamp 2 (AND); torch 2
    ".S.....S..L............S..L....",   # switch A; switch 1; lamp 1 (AND); switch D; lamp (XOR)
    "..........G..D..M.........X..R.",    # AND gate; door; timer; XOR gate; dart trap
    "." * W,
]
WIRES = [
    "." * W,
    "." * W,
    ".rrrr...ggg....................",   # red: switch A up and over to torch 1; green: switch 2 -> lamp 2's column
    ".r........g.....rrrr...........",   # red down to switch A; green onto lamp 2; red: timer up and over to torch 2
    ".r.....bbbb.....r......rrrr....",   # red on switch A; blue: switch 1 -> lamp 1; red up from the timer; red: switch D -> XOR lamp
    "..........yyyy..r.........yyyy.",   # yellow: AND gate -> door; red on the timer; yellow: XOR gate -> dart trap
    "." * W,
]
assert all(len(r) == W for r in TILES + WALLS + OBJECTS + WIRES)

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


def texts(r) -> list[str]:
    return [c["change"] for c in (r or {}).get("changes", [])]


async def main() -> int:
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            names = {t.name for t in (await session.list_tools()).tools}
            check("trigger tool listed", "trigger" in names)
            ctx, _ = await tool(session, "get_context")
            site = await find_site(session, ctx["player"], W, 7, lift=12)
            if not site:
                check("found clear air for the rig", False)
                return 1
            x, y, _ = site
            at = lambda c, r: {"x": x + c, "y": y + r}
            print(f"\nRig at x {x}-{x + W - 1}, y {y}-{y + 6}")
            r, err = await tool(session, "place_blueprint", {"x": x, "y": y, "legend": LEGEND, "tiles": TILES, "walls": WALLS,
                                                             "objects": OBJECTS, "wires": WIRES})
            check("rig built", err is None and r["failed"] == 0, err or json.dumps(r.get("failures") if r else r))
            if err:
                return 1
            undo = 0

            print("\n1. Switch A -> torch")
            r, err = await tool(session, "trigger", at(1, 4))
            undo += bool(r and r.get("undo_id"))
            check("torch 1 switches", err is None and any(t.startswith("Torches") for t in texts(r)), err or json.dumps(r))

            print("\n2. AND lock")
            r, err = await tool(session, "trigger", at(7, 4))
            undo += bool(r and r.get("undo_id"))
            check("switch 1: lamp 1 on, door still shut", err is None and "logic gate lamp: off -> on" in texts(r)
                  and not any("door" in t for t in texts(r)), err or json.dumps(texts(r)))
            r, err = await tool(session, "trigger", at(8, 2))
            undo += bool(r and r.get("undo_id"))
            check("switch 2: lamp 2 on, gate on, door opens", err is None and "logic gate lamp: off -> on" in texts(r)
                  and "door: opened" in texts(r) and r["circuit"]["logic_gates_followed"] == 1, err or json.dumps(r))
            r, err = await tool(session, "trigger", at(7, 4))
            undo += bool(r and r.get("undo_id"))
            check("switch 1 again: lamp 1 off, door closes", err is None and "logic gate lamp: on -> off" in texts(r)
                  and "door: closed" in texts(r), err or json.dumps(texts(r)))

            print("\n3. Timer -> torch")
            r, err = await tool(session, "trigger", at(16, 5))
            undo += bool(r and r.get("undo_id"))
            check("timer switches on", err is None and any(t.startswith("Timers") for t in texts(r)), err or json.dumps(r))

            print("\n4. Refusals")
            r, err = await tool(session, "trigger", at(23, 4))
            check("switch D is refused: its circuit reaches a dart trap through the XOR gate",
                  err is not None and "trap" in err and "refused, nothing changed" in err, err or json.dumps(r))
            _, err = await tool(session, "trigger", at(13, 5))
            check("a door can't be triggered", err is not None and "can be triggered" in err, err or "accepted!")

            print("\n5. Undo")
            time.sleep(2.5)   # let the timer run a little
            for _ in range(undo):
                u, err = await tool(session, "undo_last")
                if err:
                    check("undo", False, err)
            r, err = await tool(session, "trigger", at(8, 2))
            check("after undoing, switch 2 alone lights lamp 2 but the door stays shut (lamp 1 is off again)",
                  err is None and "logic gate lamp: off -> on" in texts(r) and not any("door" in t for t in texts(r)),
                  err or json.dumps(texts(r)))
            await tool(session, "undo_last")
            u, err = await tool(session, "undo_last")
            check("rig removed", err is None and "place_blueprint" in u["undone"], err or json.dumps(u))

    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
