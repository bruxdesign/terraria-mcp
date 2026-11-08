"""End-to-end check: starts the MCP server the way Claude would (over stdio), calls each tool
against the running game, and saves the render_area picture next to this file.

Run from the mcp-server folder:  uv run python smoke_test.py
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


def text_of(result) -> str:
    return "\n".join(c.text for c in result.content if getattr(c, "type", "") == "text")


async def main() -> int:
    OUT.mkdir(exist_ok=True)
    params = StdioServerParameters(command=sys.executable, args=["-m", "terraria_builder_mcp.server"], cwd=str(HERE))
    failures = 0

    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            tools = await session.list_tools()
            print("tools:", ", ".join(t.name for t in tools.tools))

            ctx = await session.call_tool("get_context", {})
            if ctx.isError:
                print("get_context FAILED:", text_of(ctx))
                return 1
            context = json.loads(text_of(ctx))
            (OUT / "context.json").write_text(json.dumps(context, indent=2))
            px, py = context["player"]["x"], context["player"]["feet_y"]
            print(f"player at x={px}, feet_y={py}; layer={context['layer']}, biomes={context['biomes']}")

            summary = await session.call_tool(
                "read_area", {"x": px - 60, "y": py - 30, "width": 120, "height": 50, "mode": "summary"}
            )
            failures += summary.isError
            (OUT / "summary.json").write_text(text_of(summary))
            print("read_area summary:", "FAILED " + text_of(summary) if summary.isError else "ok")

            grid = await session.call_tool(
                "read_area",
                {"x": px - 20, "y": py - 12, "width": 40, "height": 18, "mode": "grid", "layers": ["tiles", "walls"]},
            )
            failures += grid.isError
            (OUT / "grid.json").write_text(text_of(grid))
            print("read_area grid:", "FAILED " + text_of(grid) if grid.isError else "ok")

            render = await session.call_tool("render_area", {"x": px - 60, "y": py - 30, "width": 120, "height": 50})
            failures += render.isError
            if render.isError:
                print("render_area FAILED:", text_of(render))
            else:
                image = next(c for c in render.content if getattr(c, "type", "") == "image")
                (OUT / "render.png").write_bytes(base64.b64decode(image.data))
                print("render_area: ok,", text_of(render).replace("\n", " ")[:160])

            bad = await session.call_tool("read_area", {"x": 0, "y": 0, "width": 999, "height": 10})
            print("oversized read is refused:", "yes" if bad.isError else "NO (unexpected)")
            failures += not bad.isError

            said = await session.call_tool("say", {"text": "Phase 2 smoke test: I can see the world now."})
            failures += said.isError
            print("say:", "FAILED " + text_of(said) if said.isError else "ok")

    print("ALL OK" if failures == 0 else f"{failures} FAILURE(S)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
