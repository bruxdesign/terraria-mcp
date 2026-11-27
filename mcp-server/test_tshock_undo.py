"""Safe undo on a TShock server: undo is refused when someone else changed the build's area.

Runs against the TShock plugin, not the tModLoader mod (single player doesn't check). Start the
test server with TERRARIA_BUILDER_TEST=1, which adds the `test_player_edit` helper that changes a
tile the way another player would (no undo step), and point this script at the plugin's port:

    TERRARIA_BUILDER_PORT=47822 python test_tshock_undo.py

It needs no player on the server. It builds in open air at x 3150-3175, y 435-455 of the test
world and leaves the area exactly as it found it.
"""

from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent / "src"))
from terraria_builder_mcp import mod_client as m  # noqa: E402

GRAY_BRICK, STONE, GRASS, PLANTS = 38, 1, 2, 3
AREA = {"x": 3150, "y": 435, "width": 25, "height": 20, "mode": "grid", "layers": ["tiles", "walls"]}

results: list[bool] = []


def check(name: str, ok: bool, detail: str | None = "") -> None:
    results.append(ok)
    print(("  PASS  " if ok else "  FAIL  ") + name + (f"\n        {detail}" if detail and not ok else ""))


def try_call(cmd: str, args: dict | None = None):
    try:
        return m.call(cmd, args or {}), None
    except Exception as e:  # the mod's refusals arrive as errors
        return None, str(e)


def row(block: str) -> dict:
    return {"changes": [{"x": 3160 + i, "y": 445, "block": block} for i in range(5)]}


def edit(x: int, y: int, block: int) -> None:
    m.call("test_player_edit", {"x": x, "y": y, "block": block})


def main() -> None:
    if m.call("status")["undo_steps"] != 0:
        sys.exit("The undo history isn't empty; restart the server first.")
    start = m.call("read_area", AREA)

    print("1. Nobody touched the build")
    m.call("set_tiles", row("Gray Brick"))
    _, err = try_call("undo_last")
    check("undo works", err is None, err)

    print("2. A player mines one of Claude's bricks")
    m.call("set_tiles", row("Gray Brick"))
    edit(3162, 445, -1)
    _, err = try_call("undo_last")
    check("undo is refused and names the tile", err is not None and "(3162, 445) is now empty" in err, err)
    check("the refusal keeps the build in the undo history", m.call("status")["undo_steps"] == 1)
    edit(3162, 445, GRAY_BRICK)
    _, err = try_call("undo_last")
    check("undo is allowed once the area matches the build again", err is None, err)

    print("3. A player builds beside the build, inside the area undo restores")
    m.call("set_tiles", row("Gray Brick"))
    edit(3157, 442, STONE)
    _, err = try_call("undo_last")
    check("undo is refused", err is not None and "(3157, 442) now holds" in err, err)
    edit(3157, 442, -1)
    _, err = try_call("undo_last")
    check("undo is allowed after the player's block is gone", err is None, err)

    print("4. Several changes")
    m.call("set_tiles", row("Gray Brick"))
    for x in (3160, 3161, 3163, 3164):
        edit(x, 445, -1)
    _, err = try_call("undo_last")
    check("the refusal counts all four", err is not None and err.startswith("4 tiles were changed"), err)
    for x in (3160, 3161, 3163, 3164):
        edit(x, 445, GRAY_BRICK)
    _, err = try_call("undo_last")
    check("undo is allowed after putting them back", err is None, err)

    print("5. Changes the world makes by itself don't count")
    m.call("set_tiles", row("Dirt Block"))
    edit(3162, 445, GRASS)
    _, err = try_call("undo_last")
    check("grass spreading onto Claude's dirt doesn't block undo", err is None, err)
    m.call("set_tiles", row("Dirt Block"))
    edit(3161, 445, GRASS)
    edit(3161, 444, PLANTS)
    grew = m.call("read_area", {"x": 3161, "y": 444, "width": 1, "height": 1, "mode": "grid", "layers": ["tiles"]})
    _, err = try_call("undo_last")
    if grew["tiles"]["rows"][0] == ".":
        print("        (the game didn't accept the test plant, so this only checks the grass)")
    check("a plant growing on it doesn't block undo either", err is None, err)

    end = m.call("read_area", AREA)
    check("the area ends exactly as it started", start == end)
    check("the undo history is empty again", m.call("status")["undo_steps"] == 0)

    failed = results.count(False)
    print(f"\n{len(results) - failed} passed, {failed} failed")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
