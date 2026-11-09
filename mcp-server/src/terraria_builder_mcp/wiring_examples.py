"""Worked wiring examples for wiring_guide, kept as data so test_wiring_w5.py can build and
trigger exactly what the guide shows. (0, 0) is each blueprint's top-left tile."""

from __future__ import annotations

FLOOR = {"#": {"block": "Stone Slab"}, "P": {"block": "Gray Brick"}, "w": {"wall": "Gray Brick Wall"}}

EXAMPLES = [
    {
        "name": "Switch -> torch",
        "legend": {**FLOOR, "S": {"object": "Switch"}, "T": {"object": "Torch"}},
        "tiles": ["......", "......", "......", "######"],
        "walls": ["wwwwww", "wwwwww", "wwwwww", "......"],
        "objects": ["......", "....T.", ".S....", "......"],
        "wires": ["......", ".rrrr.", ".r....", "......"],
        # (x, y) to trigger, text that must appear in the changes, text that must not
        "tests": [((1, 2), ["Torches: switched"], [])],
        "test_text": "trigger the switch at (1, 2): the torch switches.",
    },
    {
        "name": "Pressure plate -> door",
        "legend": {**FLOOR, "p": {"object": "Red Pressure Plate"}, "D": {"object": "Wooden Door"}},
        "tiles": ["....P..", ".......", ".......", ".......", "#######"],
        "walls": ["wwwwwww"] * 4 + ["......."],
        "objects": [".......", ".......", ".......", ".p..D..", "......."],
        "wires": [".......", ".......", ".......", ".rrrr..", "......."],
        "tests": [((1, 3), ["door: opened"], []), ((1, 3), ["door: closed"], [])],
        "test_text": "trigger the plate at (1, 3): \"door: opened\"; again: \"door: closed\".",
    },
    {
        "name": "AND lock: the door opens only while both switches are on",
        "legend": {**FLOOR, "S": {"object": "Switch"}, "G": {"object": "Logic Gate (AND)"},
                   "L": {"object": "Logic Gate Lamp (Off)"}, "D": {"object": "Wooden Door"}},
        "tiles": [".......P..", ".......P..", ".......P..", "..........", "..........", "..........", "##########"],
        "walls": ["wwwwwwwwww"] * 6 + [".........."],
        "objects": ["..........", "..........", "..S.......", "....L.....", ".S..L.....", "....G..D..", ".........."],
        "wires": ["..........", "..........", "..ggg.....", "....g.....", ".bbbb.....", "....yyyy..", ".........."],
        "note": "blue: switch 1 -> lower lamp; green: switch 2 -> upper lamp; yellow: gate -> door",
        "tests": [((1, 4), ["logic gate lamp: off -> on"], ["door"]),
                  ((2, 2), ["logic gate lamp: off -> on", "door: opened"], []),
                  ((1, 4), ["door: closed"], [])],
        "test_text": "trigger (1, 4): lamp on, door shut. trigger (2, 2): lamp on, gate on, \"door: opened\". "
                     "trigger (1, 4) again: \"door: closed\". Then undo_last three times.",
    },
]


def _rows(rows: list[str]) -> str:
    """Rows written out in full as a JSON list, so they can be copied straight into a blueprint."""
    return "[" + ", ".join(f'"{r}"' for r in rows) + "]"


def examples_text() -> str:
    import json
    lines = ["WORKED EXAMPLES (all built and tested in the game; (0, 0) is the blueprint's top-left)"]
    for n, ex in enumerate(EXAMPLES, 1):
        h, w = len(ex["tiles"]), len(ex["tiles"][0])
        lines.append(f"{n}. {ex['name']} ({w} wide, {h} tall):")
        lines.append(f"   legend  {json.dumps(ex['legend'])}")
        for layer in ("tiles", "walls", "objects", "wires"):
            lines.append(f"   {layer:<7} {_rows(ex[layer])}")
        if ex.get("note"):
            lines.append(f"   ({ex['note']})")
        lines.append(f"   Test: {ex['test_text']}")
    return "\n".join(lines) + "\n"
