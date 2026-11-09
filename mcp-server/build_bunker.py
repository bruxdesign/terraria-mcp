"""Builds an underground bunker next to the player: an entrance shaft with a rope from the surface,
a 5-floor tower of 10 NPC rooms (two per floor, each in its own furniture style) around a central
shaft with a rope and platform landings, and a tunnel from the bottom to a common hall with
crafting stations. Gray brick, gray brick background walls (natural cave walls don't count for
housing), chandeliers and torches throughout.

Site rules: flat enough ground for the entrance with no buildings, trees, chests or NPCs there;
underground, no liquids, no chests, no sand/silt/slush (they fall when undermined) and no
existing structures in or just around the bunker. One blueprint, so one undo step.

Run from the mcp-server folder:  .venv\\Scripts\\python.exe build_bunker.py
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

DEPTH = 25           # rows from the surface to the bunker's top
W = 63               # tower 0-24, tunnel to 40, hall 41-62
TOWER_H = 36         # tower rows 0-30, tunnel rows 31-34, floor row 35
H = DEPTH + TOWER_H

ROOM_SETS = ["Boreal Wood", "Palm Wood", "Ebonwood", "Shadewood", "Pearlwood",
             "Living Wood", "Granite", "Marble", "Steampunk", "Frozen",
             "Glass", "Bone", "Spooky", "Meteorite", "Cactus"]   # spares if a set has odd sizes
FALLING = ("Sand", "Silt", "Slush", "Ebonsand", "Crimsand", "Pearlsand")   # tile names that fall
STRUCTURE = ("WoodBlock", "Platforms", "Torches", "ClosedDoor", "OpenDoor", "Chairs", "Tables",
             "Beds", "Bookcases", "Brick", "Containers", "Pots", "Banners", "Statues")


def text_of(result) -> str:
    return "\n".join(c.text for c in result.content if getattr(c, "type", "") == "text")


async def call(session, name, args):
    r = await session.call_tool(name, args)
    body = text_of(r)
    return (None, body) if r.isError else (json.loads(body), None)


# ---------- blueprint ----------

class Grid:
    def __init__(self):
        self.tiles = [["."] * W for _ in range(H)]
        self.walls = [["."] * W for _ in range(H)]
        self.objects = [["."] * W for _ in range(H)]

    def rect(self, layer, x0, y0, x1, y1, ch):
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                layer[y][x] = ch

    def rows(self, layer):
        return ["".join(r) for r in layer]


def tower(t: int) -> int:
    """Blueprint row for tower row t."""
    return DEPTH + t


def design(sets: list[dict], hall: dict, legend: dict) -> Grid:
    g = Grid()
    T, Wl, O = g.tiles, g.walls, g.objects

    # Entrance shaft: brick lining at columns 10 and 14, open 11-13, rope down the middle.
    g.rect(T, 10, 0, 14, DEPTH - 1, "_")
    g.rect(T, 10, 0, 10, DEPTH - 1, "#")
    g.rect(T, 14, 0, 14, DEPTH - 1, "#")
    g.rect(Wl, 11, 0, 13, DEPTH - 1, "w")

    # Tower: solid brick block 0-24 x rows 0-30, then hollow it out.
    g.rect(T, 0, tower(0), 24, tower(30), "#")
    g.rect(Wl, 0, tower(0), 24, tower(30), "w")
    g.rect(T, 11, tower(0), 13, tower(34), "_")                    # central shaft, through the tunnel
    for f in range(5):
        top = tower(1 + 6 * f)
        floor = tower(6 + 6 * f)
        g.rect(T, 1, top, 9, top + 4, "_")                            # left room
        g.rect(T, 15, top, 23, top + 4, "_")                          # right room
        g.rect(T, 10, top + 2, 10, top + 4, "_")                      # door gaps
        g.rect(T, 14, top + 2, 14, top + 4, "_")
        T[floor][11] = T[floor][13] = "P"                             # landing platforms

    # Tunnel: rows 31-34 from the shaft to the hall. Its ceiling is the tower's bottom floor (row
    # 30, where the shaft keeps its landing and rope), extended in brick past the tower.
    g.rect(T, 25, tower(30), 41, tower(30), "#")
    g.rect(T, 10, tower(31), 41, tower(35), "#")
    g.rect(T, 11, tower(31), 40, tower(34), "_")
    g.rect(Wl, 10, tower(30), 41, tower(35), "w")
    g.rect(T, 12, 0, 12, tower(34), "r")                              # one rope, surface to tunnel floor

    # Hall: interior 42-61 x rows 27-34, walls 41 and 62, ceiling 26, floor 35.
    g.rect(T, 41, tower(26), 62, tower(35), "#")
    g.rect(T, 42, tower(27), 61, tower(34), "_")
    g.rect(T, 41, tower(32), 41, tower(34), "_")                     # door gap from the tunnel
    g.rect(Wl, 41, tower(26), 62, tower(35), "w")

    # ---------- furniture ----------
    def put(x, y, ch):
        O[y][x] = ch

    for f in range(5):
        bottom = tower(5 + 6 * f)        # room's bottom interior row
        for side in (0, 1):
            s = sets[2 * f + side]
            if side == 0:    # left room 1-9, door on the right (column 10)
                put(10, bottom, s["door"])
                put(1, bottom, s["bed"])
                put(5, bottom, s["chair_r"])
                put(6, bottom, s["table"])
                put(5, bottom - 2, s["chandelier"])
            else:            # right room 15-23, door on the left (column 14)
                put(14, bottom, s["door"])
                put(16, bottom, s["table"])
                put(19, bottom, s["chair_l"])
                put(20, bottom, s["bed"])
                put(17, bottom - 2, s["chandelier"])
        # Shaft torch at the top of each floor, above where the room doors swing open.
        put(11, tower(1 + 6 * f), legend_torch(legend))
    for x in range(16, 40, 6):
        put(x, tower(32), legend_torch(legend))                     # tunnel torches
    put(41, tower(34), hall["door"])
    put(43, tower(34), hall["workbench"])   # column 42 stays free for the door to swing open
    put(45, tower(34), hall["furnace"])
    put(49, tower(34), hall["anvil"])
    put(52, tower(34), hall["sawmill"])
    put(56, tower(34), hall["loom"])
    put(59, tower(34), hall["bookcase"])
    put(45, tower(29), hall["chandelier"])
    put(55, tower(29), hall["chandelier"])
    for x in (43, 51, 60):
        put(x, tower(30), legend_torch(legend))
    return g


def legend_torch(legend: dict) -> str:
    return next(k for k, v in legend.items() if v.get("object") == "Torch")


# ---------- site ----------

def decode(grid: dict, layer: str) -> list[list[str]]:
    g = grid[layer]
    names = {ch: name.split(" (")[0] for ch, name in g["legend"].items()}
    return [[names.get(ch, "") for ch in row] for row in g["rows"]]


async def read_region(session, x0, y0, width, height):
    """Tiles, walls and liquids for a region, as name grids indexed [y - y0][x - x0]."""
    tiles, walls, liquids = ([[""] * width for _ in range(height)] for _ in range(3))
    # read_area's grid limit (30,000 cells) counts every layer, so read one layer at a time.
    for left in range(0, width, 200):
        w = min(200, width - left)
        for top in range(0, height, 150):
            h = min(150, height - top)
            for name, out in (("tiles", tiles), ("walls", walls), ("liquids", liquids)):
                g, err = await call(session, "read_area", {"x": x0 + left, "y": y0 + top, "width": w, "height": h,
                                                           "mode": "grid", "layers": [name]})
                if err:
                    raise RuntimeError(err)
                for j, row in enumerate(decode(g, name)):
                    out[top + j][left:left + w] = row
    return tiles, walls, liquids


SEARCH = 600   # tiles each way from the player (spawn is crowded with earlier builds)


async def find_site(session, px: int, feet: int):
    rx0, ry0 = px - SEARCH - 20, feet - 30
    rw, rh = 2 * SEARCH + 40 + W, H + 75     # tall enough to reach the bunker's bottom from raised ground
    ground, blocked, npcs = {}, set(), []
    for left in range(rx0, rx0 + rw, 400):
        summary, err = await call(session, "read_area", {"x": left, "y": ry0, "width": min(400, rx0 + rw - left), "height": rh})
        if err:
            raise RuntimeError(err)
        for seg in summary["ground"]:
            for x in range(seg["from_x"], seg["to_x"] + 1):
                ground[x] = seg["ground_y"]
        # Protected objects are listed by their top-left tile; block a margin around each.
        blocked |= {(o["x"] + dx, o["y"] + dy) for o in summary.get("protected_objects", [])
                    for dx in range(-1, 4) for dy in range(-1, 4)}
        npcs += [(n["x"], n["feet_y"]) for n in summary.get("town_npcs", [])]
    tiles, walls, liquids = await read_region(session, rx0, ry0, rw, rh)

    def cell(layer, x, y):
        j, i = y - ry0, x - rx0
        return layer[j][i] if 0 <= j < rh and 0 <= i < rw else "?"

    reasons = {}
    def reject(why):
        reasons[why] = reasons.get(why, 0) + 1

    for dx in sorted(range(-SEARCH, SEARCH), key=abs):
        x0 = px + dx - 12                          # the shaft (column 12) lands near px + dx
        if abs((x0 + 12) - px) < 5:
            continue
        # The shaft's own three columns must be nearly level; the brick lining either side can run
        # into a mound or stand a little proud where the ground dips.
        shaft = [ground.get(x0 + c) for c in range(11, 14)]
        if None in shaft or max(shaft) - min(shaft) > 3:
            reject("uneven or no ground at the entrance")
            continue
        top = min(shaft)
        why = None
        # Entrance (columns 10-14): nothing built, no trees, chests or NPCs above the ground.
        for x in range(x0 + 10, x0 + 15):
            for y in range(top - 8, ground.get(x, top)):
                if cell(walls, x, y):
                    why = why or "a building at the entrance"
                elif cell(tiles, x, y) == "Trees":
                    why = why or "a tree at the entrance"
                elif (x, y) in blocked:
                    why = why or "a chest or sign at the entrance"
        if not why and any(x0 + 6 <= nx <= x0 + 18 and top - 8 <= ny <= top + 2 for nx, ny in npcs):
            why = "an NPC at the entrance"
        # Underground: no liquid, falling tiles, structures or chests in the bunker or the tile
        # around it (the builder itself refuses to open a block next to liquid).
        if not why:
            for y in range(top, top + H + 1):
                for x in range(x0 - 1, x0 + W + 1):
                    if y < top + DEPTH - 2 and not (x0 + 6 <= x <= x0 + 18):
                        continue   # above the tower only the entrance column area matters
                    if y < ground.get(x, top):
                        continue   # open air above the ground (the entrance check covers it)
                    t = cell(tiles, x, y)
                    if t == "?":
                        why = "outside the area read"
                    elif cell(liquids, x, y):
                        why = f"{cell(liquids, x, y).lower()} underground"
                    elif (x, y) in blocked:
                        why = "a chest underground"
                    elif t in FALLING:
                        why = f"{t.lower()} (falls when dug under)"
                    elif any(s in t for s in STRUCTURE):
                        why = f"an existing structure ({t})"
                    if why:
                        break
                if why:
                    break
        if why:
            reject(why)
            continue
        return x0, top
    print("Rejected sites:", ", ".join(f"{n} x {r}" for r, n in sorted(reasons.items(), key=lambda kv: -kv[1])))
    return None


# ---------- main ----------

async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()

            # Furniture: sizes from the game, so positions are right; skip sets with odd sizes.
            sizes = {}
            async def size(item):
                if item not in sizes:
                    r, _ = await call(session, "lookup_items", {"query": item, "kind": "furniture", "limit": 5})
                    m = next((m for m in (r or {}).get("matches", []) if m["name"].lower() == item.lower()), None)
                    sizes[item] = m and m.get("size")
                return sizes[item]
            want = {"Bed": "4x2", "Table": "3x2", "Chair": "1x2", "Chandelier": "3x3", "Door": "1x3"}
            chosen = []
            for st in ROOM_SETS:
                if all([await size(f"{st} {p}") == s for p, s in want.items()]):
                    chosen.append(st)
                if len(chosen) == 10:
                    break
            if len(chosen) < 10:
                print("Not enough furniture sets with standard sizes:", chosen)
                return 1
            print("Room styles:", ", ".join(chosen))

            legend = {"#": {"block": "Gray Brick"}, "P": {"block": "Stone Platform"}, "r": {"block": "Rope"},
                      "w": {"wall": "Gray Brick Wall"}, "!": {"object": "Torch"}}
            pool = iter("ABCDEFGHIJKLMNOQRSTUVWXYZabcdefghijklmnopqstuvxyz0123456789$%&*+=?@^~")

            def obj(item, facing=None):
                for k, v in legend.items():
                    if v.get("object") == item and v.get("facing") == facing:
                        return k
                k = next(pool)
                legend[k] = {"object": item, **({"facing": facing} if facing else {})}
                return k

            sets = [{"door": obj(f"{st} Door"), "bed": obj(f"{st} Bed"), "table": obj(f"{st} Table"),
                     "chair_r": obj(f"{st} Chair", "right"), "chair_l": obj(f"{st} Chair", "left"),
                     "chandelier": obj(f"{st} Chandelier")} for st in chosen]
            hall = {"door": obj("Wooden Door"), "workbench": obj("Work Bench"), "furnace": obj("Furnace"),
                    "anvil": obj("Iron Anvil"), "sawmill": obj("Sawmill"), "loom": obj("Loom"),
                    "bookcase": obj("Bookcase"), "chandelier": obj("Copper Chandelier")}
            g = design(sets, hall, legend)

            ctx, _ = await call(session, "get_context", {})
            p = ctx["player"]
            site = await find_site(session, p["x"], p["feet_y"])
            if site is None:
                print(f"No safe site found within {SEARCH} tiles.")
                return 1
            x0, top = site
            print(f"Site: entrance at x {x0 + 11}-{x0 + 13}, y {top} (player x {p['x']}); bunker x {x0}-{x0 + W - 1}, "
                  f"y {top + DEPTH}-{top + H - 1}")

            r, err = await call(session, "place_blueprint", {"x": x0, "y": top, "legend": legend,
                                                             "tiles": g.rows(g.tiles), "walls": g.rows(g.walls),
                                                             "objects": g.rows(g.objects)})
            if err:
                print("Refused:", err)
                return 1
            print(f"Placed: {r['changed']} changed, {r['failed']} failed, {r['loose_items_removed']} loose items removed, undo id {r['undo_id']}")
            for f in r.get("failures") or []:
                print("   failed:", f)

            valid = 0
            for f in range(5):
                for side, cx in (("left", 3), ("right", 21)):
                    h, err = await call(session, "check_housing", {"x": x0 + cx, "y": top + DEPTH + 3 + 6 * f})
                    ok = h is not None and h["valid"]
                    valid += ok
                    print(f"  floor {f + 1} {side:5} ({chosen[2 * f + (side == 'right')]}): "
                          f"{'valid' if ok else 'NOT valid'} {'' if ok else (h or {}).get('problems') or err}")
            print(f"{valid} of 10 rooms are valid housing")

            pic = await session.call_tool("render_area", {"x": x0 - 3, "y": top - 4, "width": W + 6, "height": H + 7, "scale": 6})
            image = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if image:
                (OUT / "bunker.png").write_bytes(base64.b64decode(image.data))
                print("Picture: smoke-output/bunker.png")
    return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
