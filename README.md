# Terraria MCP

**Ask Claude to build things in your Terraria world, and watch them appear.**

Describe what you want, like *"a cozy mushroom-shaped house with a rounded roof"* or *"an underground bunker with rooms for ten NPCs"*. Claude looks at the land around you, plans the build, places the blocks, walls and furniture, and checks its own work. You can ask from inside the game, or from an AI app on your PC while you play (see [Two ways to play](#two-ways-to-play)).

Some things it has built so far:
- **Houses and castles** with furniture, lighting, sloped and spiked roofs, and rooms that NPCs will actually move into.
- **A rounded mushroom house** using sloped blocks for the curves.
- **An underground bunker network** with tunnels, doors, lights and ten NPC rooms.
- **Working machines:** doors on pressure plates, a two-switch lock built from logic gates, and a 7-segment display that shows the number you set on four switches. Claude wires them up and flips the switches itself to test them.

Don't like something? **Everything can be undone**, a single build or a whole request. Claude never touches your chests, signs or other things that hold items.

> **Good to know:** this is a personal hobby project, shared as-is. It's single-player only and runs on Windows. The in-game chat needs a Claude account; the MCP server works with other AI apps too. Back up your world before you try it, just to be safe.

## Two ways to play

**1. Type in the game (needs Claude).**
Use `/mcp` in Terraria's chat, or the bigger request editor, and Claude builds while you watch. This needs **Claude Code** on your PC, signed in to a Claude account. The mod starts Claude Code for you, locked down so it can only use the Terraria tools.

**2. Ask from an AI app on your PC (works with other AIs too).**
The MCP server in this repo works with any app that supports MCP. That includes the Claude desktop app, and should include others such as Cursor, VS Code with GitHub Copilot, and Gemini CLI. Keep the game running, connect the app to the server, and ask for builds in the app's chat.

> **Not sure which?** If you have a Claude account, the in-game chat is the most fun, since you never leave the game. If you use a different AI, choose option 2. It has only been tested with Claude so far. Other strong models should work, but smaller local models may struggle with anything bigger than a simple room.

## How you use it

**In the game (Claude only),** type in chat:

| Command | What it does |
|---|---|
| `/mcp <request>` | Asks Claude to build something, for example `/mcp build a small stone house to my right`. |
| `/mcp` | Opens a bigger text box for long, detailed requests (see below). |
| `/mcp undo` | Takes back everything from Claude's last request. |
| `/mcp undo step` | Takes back a single build. |
| `/mcp stop` | Stops Claude partway through a request. |
| `/mcp new` | Starts a fresh conversation. |
| `/mcp status` | Shows what's running. |
| `/mcp ping` | Checks that the mod answers. |
| `/mcp help` | Lists these commands. |

Claude posts short progress lines in chat while it works, then tells you what it built.

**The request editor.** Terraria's chat line is short, so `/mcp` on its own opens a larger text box for describing a build in detail.
- **Writing:** Enter starts a new line, and Ctrl+V pastes.
- **Sending:** use the **Send** button or Ctrl+Enter.
- **Earlier requests:** the last 20 are kept. Bring one back with Alt+Up/Down or the Older and Newer buttons, edit it and send it again.
- **Controllers:** it works with a controller and on the Steam Deck.
- **Shortcut:** you can bind a key to open it in Settings → Controls.

**From an AI app** such as the Claude desktop app, just ask in a normal chat while the game is running ("build me a lighthouse on the beach"). The app talks to the game through the MCP server in this repo.

## How it works

```
Claude desktop app ──MCP (stdio)──> mcp-server (Python) ──TCP 127.0.0.1:47821──> TerrariaBuilder mod (in game)
/mcp in game chat ──> the mod starts Claude Code headless, locked to the Terraria tools ──┘
```

- **`mod/TerrariaBuilder/`**: the tModLoader mod (C#).
  - It listens on `127.0.0.1:47821` for JSON commands and runs them on the game's main thread.
  - It also handles `/mcp`, the request editor and the chat bridge.
- **`mcp-server/`**: the MCP server (Python, FastMCP). It turns Claude's tool calls into commands for the mod. It also holds:
  - the test scripts that run against the live game;
  - the scripts behind the showcase builds: `build_mushroom_house.py`, `build_bunker.py` and `build_7seg.py`.
- **`tests/EditorTests/`**: unit tests for the request editor's text handling. They don't need the game.
- **`tools/test-listener.ps1`**: a raw TCP check of the mod's listener.
- **The plan documents** (`Terraria Builder Build Plan (revised).md`, `In-Game Request Editor Plan.md`, `Wiring Plan.md`): the design and a build log of every step, including what went wrong and how it was fixed.

### The tools Claude gets

| Tool | What it does |
|---|---|
| `get_context` | Gives the player's position, the biome, the time of day and the world's layout. |
| `read_area` | Reads an area: a summary, or text grids of tiles, walls, liquids, slopes, paint and wiring. |
| `render_area` | Renders an area as a picture in map colours, optionally with the wiring drawn on top. |
| `lookup_items` | Finds blocks, walls, furniture and wiring parts by their in-game names, with each item's size and placement needs. |
| `place_blueprint` | Builds a whole structure from text grids: tiles, walls, objects (furniture), wires and actuators. |
| `set_tiles` | Places blocks one tile at a time, with slope and paint. |
| `clear_area` | Clears a rectangle of blocks, walls or liquids. |
| `place_walls` | Fills a rectangle with background walls. |
| `paint_area` | Paints the blocks or walls in an area. |
| `place_furniture` | Places furniture by item name: doors, tables, chairs, torches and more. |
| `place_liquid` | Fills a basin with water, lava or honey. |
| `set_wires` | Lays or removes red, blue, green and yellow wire, and actuators, along a path. |
| `wiring_guide` | A short manual on wiring and logic gates, with worked examples tested in the game. |
| `trigger` | Flips a switch, lever or pressure plate so Claude can test a circuit, and reports what changed. |
| `check_housing` | Checks whether a room is valid NPC housing, and why not. |
| `undo_last` | Undoes the most recent build or test exactly. |
| `say` | Posts a message in game chat. |
| `give_items` | Gives you items when you ask, coins included: a cheat, off until you switch it on, and gifts can't be undone. `lookup_items` with kind `item` finds any item's name. |

### Safety rules

- **Undoable:** every build is all-or-nothing and saves an exact undo snapshot, wiring included.
- **Hands off your things:** chests, signs, item frames and other storage or display objects are never touched, and neither are the blocks holding them up.
- **You and the world:** nothing is built inside the player or at the world's edge.
- **Liquids stay put:** water, lava and honey must be held in by full blocks, so they can't flow anywhere undo couldn't restore.
- **Careful testing:** `trigger` refuses circuits connected to traps, explosives, statues, teleporters and similar.

**Locked down in game.** `/mcp` runs Claude Code (`claude -p`) with your Claude sign-in, under these limits:
- **Tools:** no general tools (`--tools ""`, `--restricted`), and only this MCP server (`--strict-mcp-config`).
- **Permissions:** `dontAsk` permission mode, no skills, and an empty working folder.
- **Startup check:** it checks the tool list when it starts and stops the run if anything besides a Terraria tool shows up.

**Local only.** The mod's listener only accepts connections from your own PC (127.0.0.1), and it has no password. While the game is running, any program on your computer could send it build commands.

**Settings** are in **Settings → Mod Configuration → Terraria Builder**:
- the Claude Code path and the MCP server's Python;
- the model and the effort (medium by default);
- the default building style;
- the step lines and the time limit;
- **Let Claude give items (cheat):** off by default. When on, Claude can hand you up to 10 kinds of item per request, 9,999 of each (at most 50 inventory slots' worth). This applies to `/mcp` and to AI apps alike.

## Setup (Windows)

You'll need:
- **Terraria and tModLoader** on Steam. This project is built against tModLoader 2026.09 (1.4.4.9).
- **The .NET 8 SDK**, to build the mod.
- **Python 3.12 or newer**, for the MCP server.
- **An AI to build with:** **Claude Code** with a Claude account for `/mcp` in game, and/or an app that supports MCP (the Claude desktop app or another).

1. **Mod:** tModLoader builds mods from `Documents\My Games\Terraria\tModLoader\ModSources`. Link the mod folder there, so that folder and this repo are one and the same. This command finds your Documents folder wherever Windows keeps it:
   ```powershell
   New-Item -ItemType Junction -Path "$([Environment]::GetFolderPath('MyDocuments'))\My Games\Terraria\tModLoader\ModSources\TerrariaBuilder" -Target "<repo>\mod\TerrariaBuilder"
   ```
   Then in tModLoader go to Workshop → Develop Mods → **Build + Reload**.
2. **MCP server:**
   ```powershell
   cd mcp-server
   python -m venv .venv
   .venv\Scripts\pip install -e .
   ```
3. **AI app (option 2):** add the server to your app's MCP settings. For the Claude desktop app, that's `claude_desktop_config.json`:
   ```json
   "terraria-builder": {
     "command": "<repo>\\mcp-server\\.venv\\Scripts\\python.exe",
     "args": ["-m", "terraria_builder_mcp.server"]
   }
   ```
   Other apps take the same command and arguments as a local (stdio) MCP server; see your app's MCP instructions.
4. **In-game `/mcp` (option 1, Claude only):** install Claude Code and sign in. If your paths differ from the defaults, set them in Mod Configuration. If you're only using another AI app, skip this step.

Each `/mcp` request uses your Claude plan's usage, just like a chat would.

## Hosting for friends on a server (work in progress)

Terraria 1.4.6 added crossplay, but only for the unmodded game: console players can't run tModLoader or join a tModLoader world. So there's a second version of the builder: a plugin for **TShock**, a server for the unmodded game that runs plugins. You host the world on your PC, friends join it (PC, mobile, and PlayStation or Xbox), and anyone you allow types `/mcp` in chat. Claude Code and the MCP server run on your PC, as with the mod. The plugin shares the mod's building code; see `TShock Port Plan.md` for the details and progress.

> **Not ready to play yet.**
> - **No release yet:** TShock has no release for Terraria 1.4.6 yet, and the current Terraria can't join an older server. A test build from TShock's open 1.4.6 pull request works (see `TShock Port Plan.md`), but it isn't ready to hand to friends.
> - **What does work, on that test build:** joining from PC Terraria 1.4.6.2, typing `/mcp` requests in chat, watching builds appear, `/mcp undo`, and Claude testing the circuits it wires up. Building from the server's console and from an AI app on your PC works too.
> - **A console tried it too:** a console on the same wifi joined with Crossplay on and built a fortress with `/mcp` from its chat. It got dropped from the server twice, for no reason found yet.
> - **Not tried yet:** `/mcp undo` from a console, several players at once, and friends joining over the internet.
>
> **Some players can't join a server you host:**
> - **Switch players** can't join privately hosted servers at all.
> - **PlayStation and Xbox players** need their online subscription to join over the internet.

**What's the same as the mod:** the tools, the safety rules, undo, and `/mcp` with its subcommands.

**What's different:**
- **No request editor:** a server can't add on-screen UI, so `/mcp` on its own shows help.
- **Who may ask:** `/mcp` needs the `terrariabuilder.use` permission. The server console has it; give it to a group of friends with `/group addperm <group> terrariabuilder.use`.
- **Safer undo:** undo is refused when anyone changed blocks, walls, paint or wiring in a build's area since Claude built it, because undoing would wipe their work out too. Grass spreading, plants growing and doors opening don't count.
- **Settings** live in `tshock\TerrariaBuilder.json` in the server's folder, created with the defaults the first time someone uses `/mcp`. They're read on every request, so edits apply without a restart.

**Setup (Windows), for trying it out:**
1. **TShock:** download the Windows release from [TShock's releases](https://github.com/Pryaxis/TShock/releases) and unpack it. TShock needs the **.NET 9** runtime, and building the plugin needs the .NET 9 SDK.
2. **Plugin:** build it against your TShock folder and copy it into the server's `ServerPlugins` folder:
   ```powershell
   dotnet build plugin-tshock /p:TShockPath=<tshock folder>
   Copy-Item plugin-tshock\bin\Debug\net9.0\TerrariaBuilder.TShock.dll <tshock folder>\ServerPlugins\
   ```
3. **Run the server:** `TShock.Server.exe -world <path to .wld>`. To try it on your own PC only, add `-ip 127.0.0.1`.
4. **MCP server and Claude Code:** the same as steps 2 to 4 above.
   - The plugin listens on the same port as the mod (47821). To run both at once, start the server with the environment variable `TERRARIA_BUILDER_PORT` set to another port.
   - Give your AI app's MCP server the same variable, under `"env"` in its settings. `/mcp` passes it on by itself.

## Tests

**With the game running** and a world loaded, run from `mcp-server`:

```powershell
.venv\Scripts\python.exe test_phase7.py
```

Each test builds near the player, checks the result and undoes what it built. The other `test_*.py` files cover:
- housing and furniture;
- roofs and ropes;
- each wiring step.

**On a TShock server,** `test_tshock_undo.py` checks the safer undo. It needs no player. Start the server with `TERRARIA_BUILDER_TEST=1`, which adds a test-only command that edits tiles like another player would, then run the script with `TERRARIA_BUILDER_PORT` set to the server's port.

**The editor's unit tests** don't need the game:

```powershell
dotnet test tests\EditorTests
```

## License

MIT: you're free to use, change and share this, as long as the license notice comes along. See [LICENSE](LICENSE).

Terraria is made by Re-Logic, and tModLoader by the tModLoader team. This project is unofficial and not connected to either of them, or to Anthropic.
