"""A 7-segment display showing the digit set on 4 binary switches (A=8, B=4, C=2, D=1).

How it computes. Each segment is a constant XOR some inputs XOR some AND terms (found by search,
digits 10-15 are don't-cares). Terraria's XOR gate means "exactly one lamp on", not "an odd
number", so the XORs aren't gates at all: a Gemspark block toggles on every pulse, so a block
wired to several signals shows their parity for free.
  - wave 0: a switch pulses its wire: the AND gates' lamps and the display blocks it feeds;
  - wave 1: the five AND gates (C·D, B·D, B·C, A·D, B·C·D) pulse when they change;
  - wave 2: seven "parity" gates, one per segment (an XOR with one or two lamps, each lamp toggled
    by up to three AND outputs), pulse, so no display block needs more than the four wire colours.
    Private parity gates keep the display simple: only the switch wires go to several segments.
A gate may change only once per trigger (the game makes a puff of smoke and stops it otherwise),
so every gate's lamps are fed from a single wave. Every AND term is false with all switches
off, so the circuit is built in the 0000 state: segments a-f lit, g dark.

16 wire networks share 4 colours. The script picks colours and lamp orders so neighbouring
parts never share a colour, routes each colour separately so same-colour networks never touch,
builds it all as one blueprint (one undo step) in clear air near the player, and tests all 10
digits with trigger.

Run from the mcp-server folder:  .venv\\Scripts\\python.exe build_7seg.py   (add "nobuild" to only route, "slow" to
pause 2 s on each digit so it can be watched in game)
"""

from __future__ import annotations

import asyncio
import itertools
import json
import random
import sys
from collections import deque
from pathlib import Path

HERE = Path(__file__).parent
OUT = HERE / "smoke-output"

# ---------------- logic ----------------

SEG = {0: "1111110", 1: "0110000", 2: "1101101", 3: "1111001", 4: "0110011",
       5: "1011011", 6: "1011111", 7: "1110000", 8: "1111111", 9: "1111011"}
SEGS = "abcdefg"
BIT = {"A": 8, "B": 4, "C": 2, "D": 1}
ANDS = ["CD", "BD", "BC", "AD", "BCD"]
# parity gates, one per segment: name -> the AND terms it combines
PARITY = {"Pa": ["CD", "BC", "AD"], "Pb": ["BD", "BC"], "Pc": ["CD", "BC", "BCD"], "Pd": ["CD", "BC", "AD", "BCD"],
          "Pe": ["BD", "BC"], "Pf": ["CD", "BD", "BC", "AD"], "Pg": ["BC", "BCD"]}
# segment -> (lit at 0000, signals that toggle it): the switches it uses directly, plus its own parity gate
DISPLAY = {
    "a": (1, ["D", "B", "Pa"]),
    "b": (1, ["Pb"]),
    "c": (1, ["C", "Pc"]),
    "d": (1, ["D", "B", "Pd"]),
    "e": (1, ["D", "B", "BCD", "Pe"]),
    "f": (1, ["D", "C", "Pf"]),
    "g": (0, ["C", "B", "A", "Pg"]),
}
NETS = list(BIT) + ANDS + list(PARITY)


def value(sig: str, digit: int) -> int:
    if sig in PARITY:
        return sum(value(t, digit) for t in PARITY[sig]) % 2
    return int(all(digit & BIT[ch] for ch in sig))


def check_logic():
    for d in range(10):
        shown = "".join(str((DISPLAY[s][0] + sum(value(t, d) for t in DISPLAY[s][1])) % 2) for s in SEGS)
        assert shown == SEG[d], (d, shown)


# ---------------- layout ----------------

GATE_ROW, FLOOR_ROW, H = 22, 23, 28
SWITCH_X = 2
SWITCH_ROWS = {"A": 4, "B": 9, "C": 14, "D": 19}
AND_X0, PAR_X0, STEP = 8, 30, 4
DISP_X, DISP_Y, L = 62, 4, 4
W = DISP_X + L + 4 + 4


def display_tiles():
    """Segments with a gap at every corner, so wires can reach the middle segment."""
    x, y = DISP_X, DISP_Y
    hz = lambda r: [(x + 2 + i, y + r) for i in range(L)]
    vt = lambda c, r0: [(x + c, y + r0 + i) for i in range(L)]
    return {"a": hz(0), "f": vt(0, 2), "b": vt(L + 3, 2), "g": hz(L + 3),
            "e": vt(0, L + 5), "c": vt(L + 3, L + 5), "d": hz(2 * L + 6)}


def colouring(rnd: random.Random) -> dict:
    """A random colour per net such that nets sharing a display segment (they share tiles) or a
    parity gate (its lamps share tiles or touch) differ."""
    clash = {n: set() for n in NETS}
    for sigs in [s for _, s in DISPLAY.values()] + list(PARITY.values()):
        for a, b in itertools.permutations(sigs, 2):
            clash[a].add(b)
    order = sorted(NETS, key=lambda n: (-len(clash[n]), rnd.random()))
    col = {}

    def go(i):
        if i == len(order):
            return True
        n = order[i]
        opts = [c for c in range(4) if all(col.get(m) != c for m in clash[n])]
        rnd.shuffle(opts)
        for c in opts:
            col[n] = c
            if go(i + 1):
                return True
            del col[n]
        return False

    go(0)
    return col


def plan(rnd: random.Random):
    """Pick colours, lamp groupings and orders. Returns (colour of each net, stacks) or None.
    A stack is (x, gate kind, gate net, [lamp net sets from the bottom up])."""
    col = colouring(rnd)
    cs = lambda nets: [col[n] for n in nets]
    distinct = lambda nets: len(set(cs(nets))) == len(nets)
    if not all(distinct(sigs) for _, sigs in DISPLAY.values()):
        return None

    def stack_ok(gate_net, lamps):
        sets = [{col[gate_net]}] + [set(cs(l)) for l in lamps]
        return all(distinct(l) for l in lamps) and all(not (a & b) for a, b in zip(sets, sets[1:]))

    stacks = []
    for name in ANDS:
        orders = [list(p) for p in itertools.permutations(name)]
        rnd.shuffle(orders)
        good = next((o for o in orders if stack_ok(name, [[c] for c in o])), None)
        if good is None:
            return None
        stacks.append(("and", name, [[c] for c in good]))
    for name, terms in PARITY.items():
        options = [[terms]] if len(terms) <= 3 else []
        for k in range(1, len(terms)):           # two lamps
            for first in itertools.combinations(terms, k):
                rest = [t for t in terms if t not in first]
                options.append([list(first), rest])
        rnd.shuffle(options)
        good = next((o for o in options if stack_ok(name, o)), None)
        if good is None:
            return None
        stacks.append(("xor", name, good))
    ands, pars = stacks[:5], stacks[5:]
    rnd.shuffle(ands)
    rnd.shuffle(pars)
    placed = [(AND_X0 + STEP * i, *s) for i, s in enumerate(ands)] + [(PAR_X0 + STEP * i, *s) for i, s in enumerate(pars)]
    return col, placed


def components(stacks):
    """{cell: (kind, frozenset of nets)}"""
    comps = {}
    for name, row in SWITCH_ROWS.items():
        comps[(SWITCH_X, row)] = ("switch", frozenset([name]))
    for x, kind, net, lamps in stacks:
        comps[(x, GATE_ROW)] = (kind, frozenset([net]))
        for k, l in enumerate(lamps):
            comps[(x, GATE_ROW - 1 - k)] = ("lamp", frozenset(l))
    for s, cells in display_tiles().items():
        for c in cells:
            comps[c] = ("seg_on" if DISPLAY[s][0] else "seg_off", frozenset(DISPLAY[s][1]))
    return comps


# ---------------- router ----------------

def route_colour(comps, nets, rnd, tries=60):
    """Route the nets of one colour so they never touch. Returns {net: cells} or None."""
    terms = {n: [c for c, (_, ns) in comps.items() if n in ns] for n in nets}
    for _ in range(tries):
        owner = {c: n for n in nets for c in terms[n]}
        trees = {}

        def free(cell, net):
            x, y = cell
            if not (0 <= x < W and 0 <= y < H):
                return False
            comp = comps.get(cell)
            if comp and net not in comp[1]:
                return False
            if owner.get(cell, net) != net:
                return False
            return all(owner.get(nb, net) == net for nb in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)))

        order = list(nets)
        rnd.shuffle(order)
        ok = True
        for net in order:
            if not all(free(t, net) for t in terms[net]):
                ok = False
                break
            tree = {terms[net][0]}
            remaining = set(terms[net]) - tree
            while remaining and ok:
                prev = {c: None for c in tree}
                q = deque(tree)
                hit = None
                while q:
                    cur = q.popleft()
                    if cur in remaining:
                        hit = cur
                        break
                    x, y = cur
                    nbs = [(x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)]
                    rnd.shuffle(nbs)
                    for nb in nbs:
                        if nb not in prev and free(nb, net):
                            prev[nb] = cur
                            q.append(nb)
                if hit is None:
                    ok = False
                    break
                c = hit
                while c is not None and c not in tree:
                    tree.add(c)
                    c = prev[c]
                remaining -= tree
            if not ok:
                break
            for c in tree:
                owner[c] = net
            trees[net] = tree
        if ok:
            return trees
    return None


def design(max_attempts=3000):
    check_logic()
    rnd = random.Random(7)
    for attempt in range(max_attempts):
        p = plan(rnd)
        if not p:
            continue
        col, stacks = p
        comps = components(stacks)
        routed = {}
        for c in range(4):
            nets = [n for n in NETS if col[n] == c]
            trees = route_colour(comps, nets, rnd) if nets else {}
            if trees is None:
                break
            routed.update({n: (c, t) for n, t in trees.items()})
        else:
            return attempt, col, stacks, comps, routed
    raise SystemExit("couldn't route the circuit")


# ---------------- blueprint ----------------

WIRE_CHAR = {1: "r", 2: "b", 4: "g", 8: "y", 3: "1", 5: "2", 9: "3", 6: "4", 10: "5", 12: "6",
             7: "7", 11: "8", 13: "9", 14: "0", 15: "*"}


def blueprint(stacks, comps, routed):
    tiles = [["."] * W for _ in range(H)]
    walls = [["w"] * W for _ in range(H)]
    objects = [["."] * W for _ in range(H)]
    for x, *_ in stacks:
        tiles[FLOOR_ROW][x] = "#"
    mark = {"switch": "S", "and": "G", "xor": "X", "lamp": "L"}
    for (x, y), (kind, _) in comps.items():
        if kind in mark:
            objects[y][x] = mark[kind]
        else:
            tiles[y][x] = "R" if kind == "seg_on" else "r"
    masks = {}
    for colour, cells in routed.values():
        for c in cells:
            masks[c] = masks.get(c, 0) | (1 << colour)
    wires = [["."] * W for _ in range(H)]
    for (x, y), m in masks.items():
        wires[y][x] = WIRE_CHAR[m]
    legend = {
        "#": {"block": "Stone Slab"}, "w": {"wall": "Gray Brick Wall"},
        "R": {"block": "Ruby Gemspark Block"}, "r": {"block": "RubyGemsparkOff"},
        "S": {"object": "Switch"}, "G": {"object": "Logic Gate (AND)"}, "X": {"object": "Logic Gate (XOR)"},
        "L": {"object": "Logic Gate Lamp (Off)"},
    }
    j = lambda g: ["".join(r) for r in g]
    return {"legend": legend, "tiles": j(tiles), "walls": j(walls), "objects": j(objects), "wires": j(wires)}


# ---------------- build and test ----------------

async def build_and_test(bp):
    from mcp import ClientSession, StdioServerParameters
    from mcp.client.stdio import stdio_client
    from test_wiring_w3 import find_site, tool

    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            ctx, err = await tool(session, "get_context")
            if err:
                print("Game not reachable:", err)
                return 1
            site = await find_site(session, ctx["player"], W, H, lift=6, near=300)
            if not site:
                print("No clear air big enough nearby.")
                return 1
            x0, y0, _ = site
            print(f"Site: x {x0}-{x0 + W - 1}, y {y0}-{y0 + H - 1} (player at {ctx['player']['x']}, {ctx['player']['feet_y']})")
            r, err = await tool(session, "place_blueprint", {"x": x0, "y": y0, **bp})
            if err or r["failed"]:
                print("Build problem:", err or json.dumps(r["failures"]))
                return 1
            print(f"Built: {r['changed']} changes, undo id {r['undo_id']}")
            g, _ = await tool(session, "read_area", {"x": x0, "y": y0, "width": W, "height": H, "mode": "grid", "layers": ["wires"]})
            print("wiring reads back as routed:", g["wires"]["rows"] == bp["wires"])

            disp = display_tiles()

            async def shown():
                g, _ = await tool(session, "read_area", {"x": x0 + DISP_X, "y": y0 + DISP_Y, "width": L + 4,
                                                          "height": 2 * L + 7, "mode": "grid", "layers": ["tiles"]})
                names = {ch: v.split(" (")[0] for ch, v in g["tiles"]["legend"].items()}
                rows = g["tiles"]["rows"]
                out = ""
                for s in SEGS:
                    got = {names.get(rows[y - DISP_Y][x - DISP_X], "") for x, y in disp[s]}
                    out += "1" if got == {"RubyGemspark"} else "0" if got == {"RubyGemsparkOff"} else "?"
                return out

            print("  start:", await shown(), " expected", SEG[0])
            state, presses, ok_digits = 0, 0, 0
            for digit in [1, 2, 3, 4, 5, 6, 7, 8, 9, 0]:
                for name, bit in BIT.items():
                    if (state ^ digit) & bit:
                        res, err = await tool(session, "trigger", {"x": x0 + SWITCH_X, "y": y0 + SWITCH_ROWS[name]})
                        if err:
                            print(f"  trigger {name} refused: {err}")
                            return 1
                        presses += 1
                state = digit
                if "slow" in sys.argv[1:]:     # time to watch each digit in game
                    await asyncio.sleep(2)
                got = await shown()
                good = got == SEG[digit]
                ok_digits += good
                print(f"  digit {digit} ({digit:04b}): segments {got}  expected {SEG[digit]}  {'OK' if good else 'WRONG'}")
            for _ in range(presses):        # back to exactly how it was built
                await tool(session, "undo_last")
            print(f"\n{ok_digits} of 10 digits correct; {presses} test presses undone. Display shows: {await shown()}")
            pic = await session.call_tool("render_area", {"x": x0 - 1, "y": y0 - 1, "width": W + 2, "height": H + 2, "scale": 6, "wires": True})
            img = next((c for c in pic.content if getattr(c, "type", "") == "image"), None)
            if img:
                import base64
                OUT.mkdir(exist_ok=True)
                (OUT / "7seg.png").write_bytes(base64.b64decode(img.data))
            dx = x0 + W // 2 - ctx["player"]["x"]
            print(f"Left standing at x {x0}-{x0 + W - 1}, y {y0}-{y0 + H - 1}: about {abs(dx)} tiles {'east' if dx > 0 else 'west'} "
                  f"of the player. Switches A, B, C, D (8, 4, 2, 1) are top to bottom on the left.")
            return 0 if ok_digits == 10 else 1


def main() -> int:
    attempt, col, stacks, comps, routed = design()
    bp = blueprint(stacks, comps, routed)
    print(f"Routed on attempt {attempt}: {len(routed)} nets, {len(comps)} components, blueprint {W} x {H}")
    print("colours:", {n: "rbgy"[c] for n, c in col.items()})
    if "nobuild" in sys.argv[1:]:
        for t, o, w in zip(bp["tiles"], bp["objects"], bp["wires"]):
            print("".join(oo if oo != "." else tt for tt, oo in zip(t, o)), " ", w)
        return 0
    return asyncio.run(build_and_test(bp))


if __name__ == "__main__":
    sys.exit(main())
