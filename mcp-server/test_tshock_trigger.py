"""trigger on a TShock server (T5): build a small wired rig, flip its switches, undo everything.

Runs against the TShock plugin, not the tModLoader mod. It needs no player on the server; with one
on, they see the torch and the brick gate switch. It builds in open air at x 3190-3203,
y 405-410 of the test world (near spawn) and leaves the area exactly as it found it.

    PYTHONPATH=src python test_tshock_trigger.py

The rig, from test_wiring_w1.py:
    switch A (red wire) -> a torch
    switch B (blue wire) -> three actuated bricks (the gate)
"""

from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent / "src"))
from terraria_builder_mcp import mod_client as m  # noqa: E402

X, Y = 3190, 405
LEGEND = {"#": {"block": "Stone Slab"}, "G": {"block": "Gray Brick"}, "w": {"wall": "Gray Brick Wall"},
          "S": {"object": "Switch"}, "T": {"object": "Torch"}}
TILES = ["..............", "..............", ".......G......", ".......G......", ".......G......", "##############"]
WALLS = [".............."] + ["wwwwwwwwwwwwww"] * 4 + [".............."]
OBJECTS = ["..............", "..............", "...........T..", "..S.S.........", "..............", ".............."]
WIRES = ["..............", "..rrrrrrrrrr..", "..r....b...r..", "..r.bbbb......", ".......b......", ".............."]
ACTUATORS = ["..............", "..............", ".......a......", ".......a......", ".......a......", ".............."]
AREA = {"x": X - 2, "y": Y - 2, "width": 18, "height": 10, "mode": "grid", "layers": ["tiles", "walls", "wires", "actuators"]}
SWITCH_A, SWITCH_B = (X + 2, Y + 3), (X + 4, Y + 3)

results: list[bool] = []


def check(name: str, ok: bool, detail: object = "") -> None:
    results.append(ok)
    print(("  PASS  " if ok else "  FAIL  ") + name + (f"\n        {detail}" if detail and not ok else ""))


def try_call(cmd: str, args: dict | None = None):
    try:
        return m.call(cmd, args or {}), None
    except Exception as e:  # refusals arrive as errors
        return None, str(e)


def trigger(at: tuple[int, int]):
    return try_call("trigger", {"x": at[0], "y": at[1]})


def changes(r) -> str:
    return " | ".join(c["change"] for c in r["changes"]) if r else ""


def main() -> None:
    steps0 = m.call("status")["undo_steps"]
    start = m.call("read_area", AREA)

    print("1. Build the rig")
    r, err = try_call("place_blueprint", {"x": X, "y": Y, "legend": LEGEND, "tiles": TILES, "walls": WALLS,
                                          "objects": OBJECTS, "wires": WIRES, "actuators": ACTUATORS})
    check("rig built", err is None and r["failed"] == 0, err or r)
    if err:
        sys.exit(1)

    print("2. Trigger on the server")
    r, err = trigger(SWITCH_A)
    check("switch A runs on a server (no single-player refusal)", err is None, err)
    check("switch A switches the torch", r is not None and "Torches: switched" in changes(r), changes(r) or err)
    check("switch A's trigger is an undo step", r is not None and r["undo_id"] is not None, r)

    r, err = trigger(SWITCH_B)
    check("switch B runs", err is None, err)
    check("switch B turns the 3 gate bricks off", r is not None and changes(r).count("switched off (non-solid)") == 3, changes(r) or err)

    r, err = trigger(SWITCH_B)
    check("switch B again turns them back on", r is not None and changes(r).count("switched on (solid)") == 3, changes(r) or err)

    print("3. Undo the triggers, then the rig")
    for i in range(3):
        _, err = try_call("undo_last")
        check(f"undo trigger {3 - i}", err is None, err)
    r, err = trigger(SWITCH_B)
    check("after undo the gate is solid again (B turns it off)", r is not None and changes(r).count("switched off (non-solid)") == 3, changes(r) or err)
    try_call("undo_last")
    r, err = trigger(SWITCH_A)
    check("after undo the torch is back as built (A switches it)", r is not None and "Torches: switched" in changes(r), changes(r) or err)
    try_call("undo_last")

    _, err = try_call("undo_last")
    check("undo the rig", err is None, err)
    end = m.call("read_area", AREA)
    check("area exactly as before", all(end[k] == start[k] for k in ("tiles", "walls", "wires", "actuators")))
    check("undo history back where it started", m.call("status")["undo_steps"] == steps0, m.call("status"))

    print(f"\n{sum(results)}/{len(results)} passed")
    sys.exit(0 if all(results) else 1)


if __name__ == "__main__":
    main()
