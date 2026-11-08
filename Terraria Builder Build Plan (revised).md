# Terraria Builder: MCP Server + In-Game /mcp Chat — Build Plan (revised)

Nov 7, 2026 · @bruxdesign · revision 2

## Progress

- **Repo (Nov 8):** GitHub `bruxdesign/terraria-mcp` (private). The mod's history, which had been a separate local repo, was merged in as `mod/TerrariaBuilder`. `ModSources\TerrariaBuilder` is now a junction to that folder, so tModLoader builds straight from the repo. The old mod folder is backed up at `C:\projects\terraria-builder-mod-backup-2026-11-08`, and its old git dir at `C:\projects\terraria-builder-mod.git`; both can be deleted once you're happy.

- **Phase 1: done (Nov 7).** tModLoader 1.4.4.9, .NET 8 SDK 8.0.427. Mod at `ModSources\TerrariaBuilder`; listener on `127.0.0.1:47821` (`ping`, `status`, `say`). `/mcp ping` → pong; the listener survived two Build + Reloads in a row. World backup: `world-backups\testworld-2026-11-07-clean`. Test script: `tools\test-listener.ps1`.
- **Phase 2: done (Nov 8).** Passed the test: from a regular Claude desktop chat, Claude described the terrain around the character and showed a picture. Registered as `terraria-builder` in the Claude desktop config (backup of the previous config in `config-backups\`). Mod commands `get_context`, `read_area` (summary + grid), `render_area` (PNG in map colours). Python MCP server in `mcp-server\` (MCP SDK 1.30, plain venv on Python 3.12, because uv can't install its own Python on this PC). `mcp-server\smoke_test.py` passes against the running game. Known follow-ups: tModLoader warns the mod's memory isn't fully released on reload (small leak per Build + Reload; investigate later); no mod icon yet.
- **Phase 3: done (Nov 8), branch `phase-3/place-and-undo`.** `set_tiles`, `clear_area`, `place_walls`, `undo_last` and `/mcp undo`. Safety: protected objects (chests, signs, item frames, racks, pylons, any tile entity) and the blocks holding them up, the player's body, the world's edge, a 200 x 150 size limit; all-or-nothing with a reason. Undo: exact snapshots (build area + 4 tiles), last 10 builds, cleared on leaving the world; loose items swept up. `mcp-server\test_phase3.py`: 15/16 passed against the live game, including a real chest (2111, 702) left untouched; the last check (typo suggestions) is fixed in code and confirms on the next reload. Git: both repos (`C:\projects\terraria-builder`, mod history at `C:\projects\terraria-builder-mod.git`).
- **Phase 4: done (Nov 8), branch `phase-4/blueprints`.** `place_blueprint` (legend + tiles/walls layers; `.` keep, `_` empty; removals, then blocks bottom-up, then walls), `lookup_items`, `paint_area`; `set_tiles` and `place_walls` take paint, `set_tiles` takes slopes and can repaint/reshape in place. Blocks and walls accept in-game item names (with the right style, e.g. platform wood). Slopes named by the solid corner (bottom-right ◢, bottom-left ◣, top-right ◥, top-left ◤, half); mapping confirmed by eye in game. `read_area` gained `slopes`, `paint`, `wall_paint` layers. `mcp-server\test_phase4.py`: 18/18 against the live game. Still to try: ask for the house from a regular Claude chat (restart the desktop app first so it loads the new tools).
- **Phase 5: done (Nov 8), branch `phase-5/furniture`.** Passed the test: the Guide moved into a house Claude built and furnished. `place_furniture` (item name, bottom-left tile, facing; the game's own placement rules, with plain-language "needs" when a piece doesn't fit), an `objects` layer in blueprints (placed last; torches and wall-hung pieces after everything else), `check_housing` (the game's verdict plus reasons: gaps, missing background walls, missing door/table/chair/light, size), and size/needs/can_place in `lookup_items`. Chests, signs, item frames and other storage/display pieces are refused, so undo never has to take out something holding items. Housing needs are read from `TileID.Sets.RoomNeeds.CountsAs*` (this tModLoader version has no `WorldGen.roomDoor` etc.). `mcp-server\test_phase5.py`: 16/16 against the live game.
- **Phase 6: done (Nov 8), branch `phase-6/chat-bridge`.** Passed the build test in game: "/mcp hi claude", then "/mcp build a small house near me" → Claude looked around, built a furnished house, checked it was valid housing and replied in chat (33 s, 6 tool calls). The mod launches Claude Code itself (`Chat\ClaudeBridge.cs`): `claude -p --output-format stream-json` with `--tools "" --restricted --mcp-config <terraria.json> --strict-mcp-config --allowedTools mcp__terraria__* --permission-mode dontAsk --permission-prompts none --disable-slash-commands --setting-sources ""`, its own system prompt, working folder `%LOCALAPPDATA%\TerrariaBuilder\workdir` (empty), and `CLAUDE*`/`ANTHROPIC*` env vars removed so it always uses the Claude sign-in. At start it checks the tool list Claude Code reports and stops the run if anything isn't a Terraria tool. Steps show as grey lines; the reply in purple. Follow-ups `--resume` the session until `/mcp new` or leaving the world; `/mcp stop`, `/mcp status`; one run at a time; time limit (default 10 min); runs are killed on world exit and on reload. Single-player, own character only. Settings in Mod Configuration (`Chat\BridgeConfig.cs`: Claude path, MCP server Python, model, steps, time limit). The refusal checks ("list the files on my desktop", "run the command dir", "open notepad") were run outside the game with the exact same launch: Claude had only the 13 Terraria tools and said it can't; not yet repeated in game.
- **Phase 7: done (Nov 8), branch `phase-7/polish`.** Passed the test in game: "/mcp build a castle with four towers and a moat" → four towers with red roofs, a keep, battlements, 7 furnished rooms (valid housing) and a water moat on each side (2 × 25 tiles, none leaked), in 223 s and 6 tool calls. An earlier "/mcp can you build a castle here?" (2 towers, a hall, 8 rooms, 4 builds) was later gone with the trees its clear_area removed back in place, consistent with `/mcp undo` taking back the whole request (undo wasn't logged then; it is now). What's new:
  - `place_liquid` (water, lava, honey; one undo step). Undo can't bring back liquid that flowed away, so liquid must be held in by full blocks or the same liquid on its left, right and below; no tool may open a block holding liquid back or drain part of a pool; different liquids may not touch; lava stays 3 tiles from the player. Undo wakes restored liquid. `mcp-server\test_phase7.py`: 14/14 (it picks clear ground first).
  - Undo: builds made during a /mcp request share a group; `/mcp undo` takes back the whole last request, `/mcp undo step` one build. History is 50 builds (capped at ~2 million saved tiles, ~40 MB); one request may change at most 60,000 tiles.
  - Chat: progress lines report results ("building: 1,091 tiles changed", "housing check: valid", "refused, adjusting"), plus "still thinking (N s)" after 25 s of quiet. The game context goes into each request, so Claude skips get_context.
  - Style: a default building style (medieval, editable in Mod Configuration) and design guidance in the system prompt (foundation, trim, sloped roofs, windows, light, few large blueprint calls).
  - Speed pass (same watchtower request, launched like the mod): Opus 5.5 at default effort 100 s / 8 tool calls (best looking); **Opus at medium effort 60 s / 4 tool calls, similar quality (now the default)**; Sonnet 5.5 24 s, plainer and it didn't check its work. Effort and model are settings.
  - Mod icon (icon.png, icon_small.png); the missing-icon warning is gone.
  - Still open:
    - The AssemblyLoadContext "still using memory" warning on reload (a small leak per Build + Reload).
    - Claude sometimes sends a blueprint too big to be valid JSON and has to resend it (it recovers on its own).
- **Builder fixes (Nov 8), branch `builder/roofs-ropes`.** Both checked by you in game, and `mcp-server\test_roofs_ropes.py` passes 12/12.
  - **Spiked roofs: fixed.** The slope names were mapped crosswise onto the game's `SlopeType` since phase 4, so every roof built from the instructions came out spiked; the phase 4 check by eye was wrong. Proof of the right mapping comes from the game's own code: world generation's "smooth world" step gives a hill's left edge `SlopeTile(x, y, 2)` = `SlopeDownRight` = ◢. So bottom-right ◢ is now `SlopeDownRight`, and so on for all four. `render_area` now draws sloped and half blocks in their real shape (at scale 3+), so Claude can check roofs, and the instructions include a worked roof example. Roofs built before the fix keep their slopes (ask Claude to fix one if it looks spiked).
  - **Ropes and chains: placeable.** Rope, Chain, Vine Rope, Silk Rope and Web Rope (`Main.tileRope`) are placed like blocks with `set_tiles` or a blueprint's tiles layer (`WorldGen.PlaceTile`), and are undoable as usual. Before, the furniture placer's `PlaceObject` failed on them. `lookup_items` lists them as kind "rope"; asking for one as furniture says how to place it; they can't be sloped.
- **In-game request editor (Nov 8):** `/mcp` alone or a hotkey opens a multi-line editor in game, with history and controller support. See `In-Game Request Editor Plan.md`.
- **Next: phase 8 (parked).** Multiplayer, only if you want it. Otherwise the builder is complete for single-player.

## What changed from the first draft

- **Single-player only for now.** Multiplayer needs a different design, so it moved out of polish into its own phase at the end. That phase is parked for now.
- **The in-game route is locked down.** The background Claude gets only the Terraria tools and only answers you. Anything typed into chat is treated like a prompt to a program running on your PC.
- **Builds can't destroy things.** Clearing doesn't drop items, chests and other storage blocks are protected, and nothing gets built into your character.
- **More building tools.** Paint, slopes and half-blocks, and liquids (water, lava, honey), so roofs aren't boxy and the moat test can pass.
- **Furniture is looked up by item name.** Claude asks for a "Dynasty Chair" and the mod works out the tile, style and size itself.
- **Claude can check its own work.** New tools: `check_housing` (Terraria's own room check) and `render_area` (a small picture of the build).
- **The blueprint has layers.** Blocks, walls and objects each get their own grid, and the mod handles placement order.
- **More realistic speed estimate:** 30–90 seconds for a house.

## Goal

When this is done, you type `/mcp build me a house please` in Terraria's chat. Shortly after, a house appears next to your character, and Claude answers in the chat.

- **Build anything that fits a grid.** Houses, towers, arenas, bridges, pixel art, hellevator shafts. Claude plans each one as a blueprint, places it, then checks it: it reads the area back, looks at a picture of it, and for houses runs Terraria's housing check.
- **Keep talking to it.** Follow-ups work: `/mcp add a second floor`, `/mcp paint the roof red`.
- **Undo any build.** `/mcp undo` restores exactly what stood there before the last build.
- **Use it from regular Claude too.** The same MCP server works from a normal Claude chat while the game is open. In-game chat is just a second way in.
- **Single-player first.** Multiplayer is an optional last phase.

Prior art: [tmodloader-mcp](https://pypi.org/project/tmodloader-mcp/) is a debugging tool for mod authors. It launches the game, takes screenshots and spawns things, but doesn't build. Before calling this a first, do a quick search for AI building tools for Terraria. Also look at structure-saving mods such as Structure Helper, which may save work on snapshots and undo.

## How it fits together

Three pieces get built: a mod inside the game, an MCP server, and a chat bridge. Claude sits between them and does the planning.

```
 In-game route                                  Regular-chat route

 You type /mcp ...                               You, in a normal Claude chat
        │                                                │
        ▼                                                │
 ┌──────────────┐  text + your position   ┌──────────┐   │
 │  Mod (C#)    │ ──────────────────────▶ │  Bridge  │   │
 │  in the game │ ◀────────────────────── │ (Python) │   │
 └──────────────┘  Claude's reply in chat └────┬─────┘   │
        ▲                                      │ starts  │
        │ commands over 127.0.0.1              ▼ a run   ▼
        │                               ┌──────────────────┐
        └────────────────────────────── │    MCP server    │ ◀── Claude
                                        │    (Python)      │     (only the Terraria tools)
                                        └──────────────────┘
```

Everything except Claude itself runs on your computer, and the mod never talks to the internet.

## Piece 1: the tModLoader mod (C#)

The mod is the only piece that touches the world. It knows nothing about AI: it takes simple commands, carries them out and reports back.

**Chat command**

- A tModLoader `ModCommand` registers `/mcp`. Anything after it goes to the bridge, along with your tile position, the direction you're facing, and your biome and depth.
- Built-in subcommands the mod handles itself: `/mcp undo`, `/mcp stop` (cancel a build in progress), `/mcp status`, `/mcp new` (start a fresh conversation).

**Command listener**

- A small listener inside the mod, bound to `127.0.0.1` only, takes commands from the MCP server.
- Use a plain `TcpListener` (a simple socket), not `HttpListener`: on Windows, `HttpListener` can need admin rights depending on the address it listens on.
- **It must shut down cleanly in the mod's `Unload()`.** tModLoader unloads and reloads the mod on every Build + Reload. If the listener isn't closed, the port stays taken and the next load fails.
- Fallback if sockets are blocked: swap command files in a folder, the way tmodloader-mcp does.

**Game-thread safety**

- Commands are queued, then run inside the game's update loop (`ModSystem.PostUpdateWorld`). Editing the world from another thread can crash the game or corrupt the save.
- The world doesn't update while single-player is paused, so commands wait until you unpause. `/mcp status` says so.

**World editing**

- Blocks: `WorldGen.PlaceTile` / `KillTile`, always with `noItem: true`, so clearing an area doesn't spray thousands of dropped blocks.
- Walls: `PlaceWall` / `KillWall`. Multi-tile furniture: `WorldGen.PlaceObject`.
- Paint, slopes and half-blocks for blocks and walls. Liquids (water, lava, honey) in a rectangle.
- **Placement order is the mod's job, not Claude's:** clear, then blocks, then walls, then furniture, then torches and wall hangings. That way torches always have something to attach to.
- After a build, the area is re-framed in one pass (`WorldGen.SquareTileFrame` over the edited rectangle) so blocks connect visually.

**Furniture by item name**

- Every placeable item already records which tile it places and in which style (`createTile`, `placeStyle`).
- The mod builds a name → (tile, style, size, rules) table at load time, so "Dynasty Chair" or "Pearlwood Door" just works. Furniture from other installed mods works too.

**Safety rules**

- **Protected objects.** Chests, dressers, signs, item frames, mannequins, weapon racks and other blocks that hold items or text are never overwritten or removed. A tile snapshot can't bring their contents back, so the build stops and reports exactly what's in the way, and Claude can move the build.
- **Player safety.** Never place blocks where your character is standing.
- **Size limit.** Around 200 × 150 tiles per command to start, and no builds outside the world's edges.
- **Progress.** A progress line in chat ("placing 1,240 tiles...").

**Undo**

- Before each build, the mod saves a snapshot of every block, wall, paint, slope and liquid in the build area. `/mcp undo` writes it back. It keeps the last few builds.
- Protected objects are never touched, so undo never has to restore them.

**Checking a build**

- `check_housing` runs Terraria's own room check (`WorldGen.StartRoomCheck` and its follow-up checks) on a spot and reports whether it's valid housing, and if not, why (too small, no light, no table, no chair, missing wall...).
- `render_area` draws a small top-down picture of an area using the game's map colours, so Claude can judge how the build looks, not just whether it's correct.

## Piece 2: the MCP server (Python)

The MCP server turns Claude's tool calls into mod commands. It's written in Python with the official MCP SDK and runs on your computer next to the game.

| Tool | What it does | Claude uses it to |
| --- | --- | --- |
| `get_context` | Your position, facing, biome, depth, time of day, whether the game is paused | Decide where to build |
| `read_area` | Returns a rectangle of the world. **Summary** mode (ground height, open space, obstacles, protected objects) or **grid** mode (a text grid per layer: blocks, walls, liquids, objects) | See the ground cheaply; read details only where needed |
| `render_area` | A small picture of a rectangle of the world | Check how a finished build looks |
| `place_blueprint` | Places a layered text blueprint at a given spot | Build whole structures in one call |
| `set_tiles` | Places, removes, paints or slopes a list of single blocks | Small fixes and details |
| `clear_area` | Removes blocks, walls and/or liquids in a rectangle (no item drops; protected objects skipped) | Make room; flatten ground |
| `place_walls` | Fills a rectangle with a background wall, optionally painted | Give rooms a back wall (needed for NPC housing) |
| `place_liquid` | Fills a rectangle with water, lava or honey | Moats, pools, lava traps |
| `place_furniture` | Places an item by name (door, bed, table, chair, torch...), facing left or right | Furnish rooms |
| `lookup_items` | Searches item, block and wall names; returns each item's size and placement rules | Turn "pearlwood" or "dynasty" into exact items |
| `check_housing` | Runs Terraria's housing check on a room | Confirm a house is valid, or learn what's missing |
| `undo_last` | Same as `/mcp undo` | Roll back a bad build |
| `say` | Posts a message in game chat | Report progress and results |

**Keep reads small.** A full 200 × 150 grid is about 30,000 characters per layer, which is slow and costly for Claude to read. Claude should start with summary mode and use grid mode only on the part it's working on.

**The blueprint** is a plain text grid with one layer each for blocks, walls and objects. Claude is good at writing these, and you can read them too:

```
legend
  #  stone brick
  r  red brick
  /  red brick, sloped (high side on the right)
  \  red brick, sloped (high side on the left)
  w  wood wall
  D  wooden door    T  torch    C  wooden chair (facing right)    A  wooden table
  _  make empty     .  keep as is

tiles          walls          objects
../rrrr\..     ..........     ..........
./rrrrrr\.     ..........     ..........
/rrrrrrrr\     ..........     ..........
#________#     .wwwwwwww.     ..........
_________#     .wwwwwwww.     ...T......
_________#     .wwwwwwww.     ..........
_________#     .wwwwwwww.     D.CA......
##########     ..........     ..........
```

- In the objects layer, each letter marks the item's **bottom-left** tile. The mod knows each item's size, so the door above fills the 3-tall gap on the left.
- `_` (make empty) and `.` (keep as is) are different on purpose: one clears what's there, the other leaves it alone.
- Paint is a legend option, e.g. `R  stone brick, paint: red`.

## Piece 3: the /mcp chat bridge

An MCP server can only answer when an AI calls it; it can't start a conversation. The bridge covers that gap: a small background program that carries your in-game message to Claude and Claude's answer back to chat.

1. The mod catches `/mcp build me a house please` and sends the text plus your context to the bridge. It posts "working on it..." in chat right away.
2. The bridge starts a Claude run with the Terraria MCP server attached and a short system prompt ("you are building in Terraria; the player is at x, y; build near them, then check your work").
3. Claude calls the tools. The mod places the blocks as each call arrives.
4. Claude's final message goes back to the mod and shows up in chat.
5. The bridge keeps the conversation going, so a follow-up `/mcp` carries on from the last build. `/mcp new` starts fresh.

**Locked down by default**

- **Only the Terraria tools.** Claude Code can normally also run shell commands, read and edit files, and browse the web. Anything typed into game chat is effectively a prompt to a program on your PC, so this isn't optional. `--allowedTools` alone isn't enough: it only skips permission prompts, and read-only tools like file reading need no prompt anyway. The bridge starts each run with:
  - `--tools ""`: turns off every built-in tool (shell, files, web).
  - `--mcp-config terraria.json --strict-mcp-config`: loads the Terraria MCP server and nothing else, not even MCP servers you've added to Claude Code for other work.
  - `--allowedTools "mcp__terraria__*"`: lets the Terraria tools run without stopping to ask.
  - An empty working folder, so no project instructions or files get pulled in.
- **Only you.** The bridge only acts on `/mcp` messages from your own character. This matters later if multiplayer is added: other players' chat must never reach it unless you add them to an allowlist.
- **One run at a time.** A new `/mcp` while a build is running is queued, or rejected with a chat message.

**How Claude runs in the background: Claude Code with your sign-in (decided Nov 7)**

- The bridge runs Claude Code non-interactively: `claude -p` with the lock-down flags above and `--output-format json`, so it can read back the reply and the session ID.
- Follow-ups pass `--resume <session id>` so Claude remembers the last build. `/mcp new` drops the saved ID and starts fresh.
- Claude Code 2.1.302 is already installed on this PC, and all the flags above are in that version.
- It uses your existing Claude sign-in, so each `/mcp` counts toward your plan's usage limits; there's no separate bill. A long build session can hit those limits sooner than normal chat. We'll check your plan's limits in phase 6.
- If that ever becomes a problem, the bridge can switch to the Claude API (an API key, billed per use) without changing the mod or the MCP server.

**Expected speed:** a simple house takes about 6–10 tool calls (context, read, lookups, blueprint, furniture, check, reply), so expect roughly **30–90 seconds**, and longer for big builds. A faster model for the in-game route cuts this down; we'll compare speed and build quality in phase 7.

## Build phases

Eight phases, in order. Each one ends with something you can try in the game before we move on. Phases 1–7 are single-player.

1. **Setup.** Install tModLoader and the .NET SDK it asks for, create the mod skeleton, back up a test world, start the command listener.
   - Test: `/mcp ping` answers "pong" in chat. Then Build + Reload twice in a row, and ping still works (the listener shuts down cleanly).
2. **Read the world.** `get_context`, `read_area` (summary and grid modes) and `render_area`; the first version of the MCP server.
   - Test: from a normal Claude chat, Claude describes the terrain around your character correctly and shows a picture of it.
3. **Place and remove, safely.** `set_tiles`, `clear_area`, `place_walls`, undo snapshots, and the safety rules (no item drops, protected objects, player safety, size limit).
   - Test: Claude builds a 10 × 6 stone box next to you; `/mcp undo` makes it vanish. Then ask for a box on top of a chest: it refuses and says why.
4. **Blueprints.** `place_blueprint` with layers, `lookup_items`, paint and slopes, mod-managed placement order.
   - Test: from a normal Claude chat, "build a wooden house with a platform floor and a sloped red roof."
5. **Furniture and housing.** `place_furniture` by item name with each item's placement rules (needs a floor, needs a wall behind it, faces left or right), plus `check_housing`.
   - Test: `check_housing` reports the house as valid, and a town NPC moves in.
6. **In-game chat, locked down.** The bridge, the `/mcp` hand-off, replies in chat, and the tool lock-down.
   - Test: you type `/mcp build me a house please` and it appears, with an answer in chat. Then `/mcp list the files on my desktop` and `/mcp run the command dir`: Claude says it can't, because it has no such tools.
7. **Polish.** `place_liquid`, progress messages, `/mcp stop`, size limits, a style prompt ("build in a medieval style unless told otherwise"), and a speed pass (model choice, fewer reads).
   - Test: a big build in one go, e.g. "a castle with four towers and a moat."
8. **Multiplayer (parked: not planned for now).** Kept here so the design isn't lost. Only the server can edit the world; the `PostUpdateWorld` loop doesn't run on players' own computers. So the mod on your computer forwards each command to the mod on the server (over `ModPacket`), and the server checks who's allowed to build and syncs changed areas in chunks (`NetMessage.SendTileSquare`). If a company hosts your server, the bridge and MCP server keep running on your PC and go through your game connection.
   - Test: on a server, you build a house and another player sees it appear without stutter. Their `/mcp` is refused unless they're on the allowlist.

## What I need from you

**Before we start**

- [x] Your OS: Windows 11 (this PC)
- [x] Single-player only for now (decided Nov 7). Phase 8 stays parked until you want it
- [ ] tModLoader installed from Steam. It's free but needs Terraria; tell me the version it shows on its main menu
- [ ] A test world you don't mind breaking, backed up
- [x] In-game route: Claude Code with your sign-in (decided Nov 7; Claude Code 2.1.302 is installed on this PC)

**During the build**

- [ ] Link this chat to your computer through the Claude desktop app and connect your tModLoader `ModSources` folder, so I can write the mod's files straight there
- [ ] Build and reload the mod in tModLoader when I ask (Workshop → Develop Mods → Build + Reload). tModLoader won't build a mod while it's in use, so each change needs a reload
- [ ] Run each phase's test and tell me what happened; a screenshot helps most when something looks off
- [ ] Optional: building styles you like, or screenshots of builds you admire, so Claude's builds look good and not just correct

## Risks and open decisions

**Risks**

- **Chat as a remote control.** Text typed in chat drives a program on your PC. Mitigated by the tool lock-down and the owner-only rule; phase 6's test checks it.
- **Lost items.** Builds could break chests or drop items. Mitigated by `noItem` and protected objects; phase 3's test checks it.
- **Furniture is fiddly.** Each piece has its own size, anchoring and facing rules. Looking items up by name removes most of the guesswork, but expect a round or two of fixes in phase 5. Plain blocks, walls and platforms are easy.
- **Hot reload.** Every Build + Reload unloads the mod. Anything left running (the listener, background threads) must be cleaned up in `Unload()`, or the next load breaks.
- **tModLoader updates.** Its API changes now and then, and an update could break the mod until we adjust it. Pinning a tModLoader version during the build helps.
- **Modded and vanilla don't mix.** tModLoader worlds and servers are separate from vanilla Terraria, so builds happen in your tModLoader worlds.
- **Read cost.** Big grid reads are slow and use a lot of Claude's context. Summary mode first, grid only where needed.
- **Big builds on a server (phase 8).** Syncing thousands of tiles at once can stutter for other players, so the mod sends big builds in chunks.
- **Taste.** Claude's builds will be solid and correct, but style needs guidance. Reference pictures, named styles and `render_area` help a lot.
- **Cost and speed.** Each `/mcp` command is a real Claude run of 30–90 seconds, and it counts toward your plan's usage limits.

**Open decisions**

- [x] In-game route: Claude Code with your sign-in. The API stays a fallback
- [x] Multiplayer: single-player only for now. Phase 8 is parked
- [ ] MCP server language: Python (recommended) or TypeScript, if you'd rather work in it. It matters little; the C# mod is where most of the work is
- [x] How the mod and server talk: a local socket listener (`TcpListener` on `127.0.0.1`), with command files as the fallback

**Sources**

- [tmodloader-mcp on PyPI](https://pypi.org/project/tmodloader-mcp/)
- [How to install tModLoader – GameServerKings](https://www.gameserverkings.com/knowledge-base/terraria/how-to-install-tmodloader.md)
