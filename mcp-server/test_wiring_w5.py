"""Wiring W5 check: every worked example in wiring_guide is built exactly as the guide shows it,
its wires read back as written, each listed trigger gives the listed changes, and the triggers
and the build are undone. If this passes, the guide's examples are true in this game.

Run from the mcp-server folder:  .venv\\Scripts\\python.exe test_wiring_w5.py
"""

from __future__ import annotations

import asyncio
import json
import sys
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

from terraria_builder_mcp.wiring_examples import EXAMPLES
from test_wiring_w3 import find_site, tool

HERE = Path(__file__).parent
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


async def main() -> int:
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            names = {t.name for t in (await session.list_tools()).tools}
            check("wiring_guide tool listed", "wiring_guide" in names)
            guide = "\n".join(c.text for c in (await session.call_tool("wiring_guide", {})).content if c.type == "text")
            check("the guide includes every example", all(ex["name"] in guide for ex in EXAMPLES))
            ctx, _ = await tool(session, "get_context")

            for n, ex in enumerate(EXAMPLES, 1):
                print(f"\n{n}. {ex['name']}")
                h, w = len(ex["tiles"]), len(ex["tiles"][0])
                site = await find_site(session, ctx["player"], w, h, lift=12)
                if not site:
                    check("found clear air", False)
                    continue
                x, y, _ = site
                r, err = await tool(session, "place_blueprint", {"x": x, "y": y, "legend": ex["legend"], "tiles": ex["tiles"],
                                                                 "walls": ex["walls"], "objects": ex["objects"], "wires": ex["wires"]})
                check("built as the guide shows", err is None and r["failed"] == 0, err or json.dumps(r.get("failures")))
                if err:
                    continue
                g, _ = await tool(session, "read_area", {"x": x, "y": y, "width": w, "height": h, "mode": "grid", "layers": ["wires"]})
                check("wires read back as written", g["wires"]["rows"] == ex["wires"], "\n" + "\n".join(g["wires"]["rows"]))
                steps = 0
                for (tx, ty), want, avoid in ex["tests"]:
                    r, err = await tool(session, "trigger", {"x": x + tx, "y": y + ty})
                    got = [c["change"] for c in (r or {}).get("changes", [])]
                    steps += bool(r and r.get("undo_id"))
                    ok = err is None and all(any(wt in c for c in got) for wt in want) and not any(av in c for av in avoid for c in got)
                    check(f"trigger ({tx}, {ty}) gives {want}{f', no {avoid}' if avoid else ''}", ok, err or json.dumps(got))
                for _ in range(steps):
                    await tool(session, "undo_last")
                u, err = await tool(session, "undo_last")
                check("triggers and build undone", err is None and "place_blueprint" in u["undone"], err or json.dumps(u))

    print(f"\n{passed} passed, {failed} failed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
