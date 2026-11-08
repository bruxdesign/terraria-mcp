# Terraria MCP

Lets Claude read and build in a Terraria (tModLoader) world: from the Claude desktop app through an MCP server, or from inside the game by typing `/mcp <request>` in chat.

Single-player only for now.

## How it fits together

```
Claude desktop app ──MCP (stdio)──> mcp-server (Python) ──TCP 127.0.0.1:47821──> TerrariaBuilder mod (in game)
/mcp in game chat ──> the mod starts Claude Code headless, locked to the Terraria tools ──┘
```

- **`mod/TerrariaBuilder/`**: the tModLoader mod (C#). It listens on `127.0.0.1:47821` for JSON commands and runs them on the game's main thread. It also handles the `/mcp` chat command and the chat bridge.
- **`mcp-server/`**: the MCP server (Python, FastMCP). It turns Claude's tool calls into commands for the mod. It also holds the test scripts that run against the live game (`smoke_test.py`, `test_phase3.py` … `test_phase7.py`).
- **`tools/test-listener.ps1`**: a raw TCP check of the mod's listener.
- **`Terraria Builder Build Plan (revised).md`**: the design and the build log, phase by phase.

## Tools

| Tool | What it does |
|---|---|
| `get_context` | Gives the player's position, the biome, the time of day and the world's layout. |
| `read_area` | Reads an area: a summary, or text grids of tiles, walls, liquids, slopes and paint. |
| `render_area` | Renders an area as a picture in map colours. |
| `lookup_items` | Finds blocks, walls and furniture by their in-game names, with each item's size and placement needs. |
| `place_blueprint` | Builds a whole structure from text grids: a tiles layer, a walls layer and an objects (furniture) layer. |
| `set_tiles` | Places blocks one tile at a time, with slope and paint. |
| `clear_area` | Clears a rectangle of blocks, walls or liquids. |
| `place_walls` | Fills a rectangle with background walls. |
| `paint_area` | Paints the blocks or walls in an area. |
| `place_furniture` | Places furniture by item name: doors, tables, chairs, torches and more. |
| `place_liquid` | Fills a basin with water, lava or honey. |
| `check_housing` | Checks whether a room is valid NPC housing, and why not. |
| `undo_last` | Undoes the most recent build exactly. |
| `say` | Posts a message in game chat. |

**Safety rules:**
- **Undoable:** every build is all-or-nothing and saves an exact undo snapshot.
- **Hands off your things:** chests, signs, item frames and other storage or display objects are never touched, and neither are the blocks holding them up.
- **You and the world:** nothing is built inside the player or at the world's edge.
- **Liquids stay put:** water, lava and honey must be held in by full blocks, so they can't flow anywhere undo couldn't restore.

## In-game chat

| Command | What it does |
|---|---|
| `/mcp <request>` | Asks Claude to build something, for example `/mcp build a small stone house to my right`. |
| `/mcp undo` | Takes back everything from Claude's last request. |
| `/mcp undo step` | Takes back a single build. |
| `/mcp stop` | Stops Claude partway through a request. |
| `/mcp new` | Starts a fresh conversation. |
| `/mcp status` | Shows what's running. |
| `/mcp ping` | Checks that the mod answers. |

`/mcp` runs Claude Code (`claude -p`) with your Claude sign-in. It's locked down: `--tools ""`, `--restricted`, only this MCP server (`--strict-mcp-config`), `dontAsk` permissions, no skills, and an empty working folder. It also checks the tool list at startup and stops the run if anything besides a Terraria tool shows up.

Settings are in **Settings → Mod Configuration → Terraria Builder**: the Claude Code path, the MCP server's Python, the model, the effort (medium by default), the default building style, the step lines and the time limit.

## Setup (Windows)

1. **tModLoader:** install it from Steam (built against 2026.09 / 1.4.4.9), plus the .NET 8 SDK.
2. **Mod:** tModLoader builds mods from `Documents\My Games\Terraria\tModLoader\ModSources`. Link the mod folder there, so that folder and this repo are one and the same:
   ```powershell
   New-Item -ItemType Junction -Path "$([Environment]::GetFolderPath('MyDocuments'))\My Games\Terraria\tModLoader\ModSources\TerrariaBuilder" -Target "<repo>\mod\TerrariaBuilder"
   ```
   Then go to Workshop → Develop Mods → **Build + Reload**.
3. **MCP server:**
   ```powershell
   cd mcp-server
   python -m venv .venv
   .venv\Scripts\pip install -e .
   ```
4. **Claude desktop app:** add the server to `claude_desktop_config.json`:
   ```json
   "terraria-builder": {
     "command": "<repo>\\mcp-server\\.venv\\Scripts\\python.exe",
     "args": ["-m", "terraria_builder_mcp.server"]
   }
   ```
5. **In-game `/mcp`:** install Claude Code and sign in. If your paths differ from the defaults, set them in Mod Configuration.

## Tests

With the game running and a world loaded, run from `mcp-server`:

```powershell
.venv\Scripts\python.exe test_phase7.py
```

Each test builds near the player, checks the result and undoes what it built.
