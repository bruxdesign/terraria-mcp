# TShock Port Plan

Nov 26, 2026 · @bruxdesign · draft 1

## Progress

- **T0: done (Nov 26), branch `tshock/port`.**
  - The current version is tagged `v1-tmodloader` as a restore point. The tag is only local for now; it isn't pushed to GitHub.
  - The port lives on its own branch, checked out in its own folder (`terraria-builder-tshock`, next to the main `terraria-builder` folder, as a git worktree). `main` and the working tModLoader mod don't change while the port is built.
- **T1: done (Nov 26), branch `tshock/port`.** The whole existing suite passes in tModLoader, built from this branch:
  - `smoke_test.py` all OK
  - `test_phase3.py` 16/16, `test_phase4.py` 18/18, `test_phase5.py` 16/16, `test_phase7.py` 14/14
  - `test_roofs_ropes.py` 12/12
  - `test_wiring_w1.py` 12/12, `test_wiring_w3.py` 22/22, `test_wiring_w4.py` 11/11, `test_wiring_w5.py` 17/17
  - `build_7seg.py`: all 10 digits right, the 18 test presses undone

  What changed:
  - **A new file, `Compat/TModLoader.cs`**, holds everything that differs between tModLoader and a TShock server: `GameTile` and `Tiles.At(x, y)` for tile access, `TileCopy` for undo snapshots, `Players.Builder`, and `Host` (single player or not, version, block/wall/item counts, other mods' block names, the main thread, chat, logging). In the mod, each one is a direct pass-through to tModLoader, so behaviour is unchanged. The plugin gets its own copy with the same names.
  - **18 files switched over to it** (`Bridge/`, `Building/`, `World/`, plus `Chat/AskClaude.cs` and `Chat/ClaudeBridge.cs`). It's renames only, no logic changes. None of `Bridge/`, `Building/` or `World/` imports `Terraria.ModLoader` any more.
  - **Undo snapshots** store one `TileCopy` per tile instead of five separate arrays of tModLoader's tile data.

  **Left for later steps:**
  - **T2:** the shared files still use a few names that only tModLoader adds to the game (`SlopeType`, `NetmodeID`, maybe `LiquidID` and `PaintID`). The plugin's `Compat` has to supply whichever ones vanilla lacks. Compiling against TShock will show exactly which.
  - **T2:** `CommandRouter` still has the request editor's test commands (`editor_open`, `editor_state`) and its `status` reply reads editor and input state. Those parts move out of the shared file.
  - **T6:** `ClaudeBridge` still reads its settings through `ModConfig` and logs through tModLoader's logger.

  Notes for testing:
  - **Compile-only build,** which doesn't replace the installed `.tmod`: put a copy of `ModSources\tModLoader.targets` in `mod\` (it's in `.git\info\exclude`), then run `dotnet build "/p:CustomAfterMicrosoftCommonTargets=<file>"`, where the file is `<Project><Target Name="BuildMod" /></Project>`. That replaces tModLoader's packaging step with an empty one.
  - **To test in game,** point the `ModSources\TerrariaBuilder` junction at this folder's `mod\TerrariaBuilder` and Build + Reload, then point it back afterwards. The installed `.tmod` stays this branch's build until the next Build + Reload from `main`.
  - **Run phase 3 with an empty undo history.** Its last check expects "nothing to undo", and phase 4, phase 5 and W3 leave builds standing. Also don't stand next to a sign: the builder reports each tile only once, so the sign hides the "inside the player" message.
  - **Set `PYTHONIOENCODING=utf-8`** when sending test output to a file, or printing `◢` crashes phase 4 and the roofs test partway.
- **T2: done (Nov 26), branch `tshock/port`.** The plugin builds and runs on TShock 6.2.1 (Terraria 1.4.5.8) with a copy of the clean test world. Tested from Python against the empty server (no player can join yet, see below):
  - `ping` and `status` answer (`in_world: true`, world `testworld`); `get_context` says "no player is on the server"
  - `read_area` (summary and grid), `lookup_items` and `render_area` work; the server's picture shows sky, grass, trees and dirt
  - a row of 5 Gray Bricks built with `set_tiles` reads back, and `undo_last` restores the area exactly

  What's in it:
  - **`plugin-tshock/`:** `TerrariaBuilder.TShock.csproj` (.NET 9) links the mod's `Bridge/`, `Building/` and `World/` files and `ChatColors.cs`. `TerrariaBuilderPlugin.cs` starts the listener and runs the main-thread queue. `Compat/TShock.cs` is the twin of the mod's `Compat/TModLoader.cs`; its `GameTile` wraps vanilla's `ITile` in tModLoader's property names, and it supplies `SlopeType`, which vanilla lacks.
  - **The listener port** comes from `TERRARIA_BUILDER_PORT` (the same variable the MCP server reads), default 47821. That lets the server run next to the tModLoader game: the tests used 47822.
  - **The main-thread queue runs from `Main.OnTickForThirdPartySoftwareOnly`,** not TShock's `GameUpdate`. The server skips its update while nobody is connected, so `GameUpdate` never fired and every command timed out. That vanilla hook runs every tick either way.
  - **`render_area` builds the map colour tables itself** (`MapHelper.Initialize()`, once), because only the game client normally does. That settles the T3 colour-table risk.
  - **Vanilla 1.4.5 differs from tModLoader's 1.4.4 in three more places,** now behind Compat helpers on both sides: dropped items are `WorldItem` (removed with `TurnToAirAndSync`, which also tells players), map colours take the tile's position, and housing's `RoomNeeds` takes no NPC with the furniture lists stored as flags.
  - **Shared-file changes:** `Host.InWorld` replaces `Main.gameMenu` (a server has no menu). With no player, the body checks use an empty rectangle and `get_context` says so. The listener logs through `Host`. The request editor's test commands moved from `CommandRouter` to `UI/EditorCommands.cs` (tModLoader only), reached through `HostCommands`. `Tiles.ObjectData`, `Tiles.MapColor`, `DroppedItems` and `Housing` were added to Compat.

  **The tModLoader suite passes again on these shared changes** (rerun Nov 26, mod built from this branch):
  - `smoke_test.py` all OK; `test_phase3.py` 15/16; `test_phase4.py` 18/18; `test_phase5.py` 16/16; `test_phase7.py` 14/14; `test_roofs_ropes.py` 12/12; `test_wiring_w1.py` 12/12; `test_wiring_w3.py` 22/22; `test_wiring_w4.py` 11/11; `test_wiring_w5.py` 17/17; `build_7seg.py` 10/10 digits.
  - Phase 3's one failure was the sign at spawn again (see the T1 testing notes). The same check, run by hand on two body tiles away from the sign, refused both as "inside the player".
  - The request editor's `editor_state` command still answers through its new route (`HostCommands`).

  **Not yet checked:**
  - **No player has joined the server.** Steam's Terraria is 1.4.6 now and can't join a 1.4.5.8 server, so T3 onwards needs either an older PC client or TShock's 1.4.6 release.

  Notes for testing:
  - **Setup outside the repo,** in a `tshock-server` folder next to the repo folders (the plugin's project expects it there): TShock 6.2.1 in `server\`; the .NET 9 SDK (9.0.321) installed privately in `dotnet\` (the system-wide .NET is untouched); the test world copy in `worlds\testworld.wld`.
  - **Build:** run the private `dotnet.exe build` in `plugin-tshock\` with `DOTNET_ROOT` set to that folder, then copy `bin\Debug\net9.0\TerrariaBuilder.TShock.dll` into the server's `ServerPlugins\`.
  - **Run:** `TShock.Server.exe -world <wld> -ip 127.0.0.1 -port 7777` with `DOTNET_ROOT` and `TERRARIA_BUILDER_PORT` set.
- **Safe undo on a server: done (Nov 26), branch `tshock/port`.** This settles the "undo over other players' changes" decision: undo is refused. `mcp-server\test_tshock_undo.py` passes 12/12 against the empty test server:
  - undo works when nobody touched the area
  - it's refused when a player mined one of Claude's blocks, or built beside the build inside the area undo restores, and the refusal names up to 3 tiles and counts the rest
  - it's allowed again once the area matches the build
  - grass spreading onto Claude's dirt and a plant growing on it don't block it

  How it works (`Building/ChangeCheck.cs`):
  - When a build joins the undo history, the server records a fingerprint of every tile in its area (4 bytes a tile). Undo compares the area against it first, after the existing chest and sign checks.
  - The fingerprint covers what people change: blocks with their shape and paint, walls with their paint, wires and actuators. It leaves out what the world changes by itself, or what's only state: liquids, frames, actuated (switched-off) blocks, grass spreading over dirt and mud, plants, vines, trees and saplings, doors, tall gates and trapdoors opening and closing.
  - **Single player is unchanged:** the mod records nothing and never refuses for this.
  - `/mcp undo` stops at the first refused step and says why, as it already did for chest and sign refusals.
  - **Test helper:** with `TERRARIA_BUILDER_TEST=1`, the plugin has a `test_player_edit` listener command that changes a tile like another player would (no undo step, no checks). Without the variable it doesn't exist.

  **Not yet checked:** doors and gates opening or closing (no way to switch one without a player yet).
- **T6, first part: `/mcp` from the server console, done (Nov 26), branch `tshock/port`.** Typed into the test server's console with no player on:
  - `/mcp ping`, `status`, `undo` (with nothing to undo), `stop`, and `/mcp` on its own (shows help) all answer in the console.
  - **A real request:** "build a small stone brick hut with a wooden door and a torch inside, standing on the ground between x 3150 and 3170". Claude Code started, read the area, built (155 tiles), checked it with a picture and `check_housing` (valid), and replied, all in 40 s and 5 steps. The progress lines and the answer appeared in the console. `/mcp undo` from the console then took the whole request back.

  What's in it:
  - **`Chat/McpChat.cs` (shared)** holds what each `/mcp` does, taken from the mod's `McpCommand`, which is now a thin wrapper. The plugin adds a TShock `/mcp` command that needs the `terrariabuilder.use` permission (the console has every permission) and hands each call to the main thread, because TShock runs console commands on their own thread.
  - **`Chat/ClaudeBridge.cs` and `AskClaude.cs` are shared.** Settings come from `Host.BridgeSettings`, a plain `Chat/BridgeSettings.cs`. The mod fills it from its Mod Configuration (`BridgeConfig.ToSettings()`); the plugin reads `tshock\TerrariaBuilder.json`, created with the defaults on first use and read fresh for every request. Logging goes through `Host`.
  - **The MCP config Claude Code gets now sets `TERRARIA_BUILDER_PORT`** to the listener's port, so Claude's tools reach the listener that started them, whatever its port.
  - **Chat output** goes to every player and to the console. The echo names who asked ("The server asked Claude: ...", a player's name on a server, "You" in the mod).
  - **The system prompt** now says that with no game context (nobody in the world, as from the console) Claude builds where the request says.
  - **Test helper:** with `TERRARIA_BUILDER_TEST=1`, `test_console` types a line into the server console.

  **Checked in the mod (Nov 26),** built from this branch, typed in game chat:
  - `/mcp status` answers, and `/mcp` on its own opens the request editor.
  - "build a small wooden shed just to my left": Claude built it in 34 s and 7 steps (2 builds).
  - `/mcp undo` took back both builds; the picture afterwards shows the ground as it was.

  **Still to do for T6:** players typing `/mcp` in chat on a server (needs a player), one conversation per player (decided: per player), and a "builders" group for the permission. `-ip 127.0.0.1` keeps it to this PC. TShock prints a one-time `/setup` code on first start; it's only needed to make the first admin account in game.
- **A 1.4.6.2 test server, so players can join: done (Dec 9).** TShock still has no 1.4.6 release, and Steam's Terraria (1.4.6.2) has no older version under Betas. So the test server is TShock built from the two open 1.4.6 pull requests, in `tshock-server\` next to the repo; nothing in the repo changed for it. A PC player (1.4.6.2, Steam) joined, and `/mcp` from chat built and undid houses.
  - **The pieces:** [Pryaxis/TShock#3331](https://github.com/Pryaxis/TShock/pull/3331) in `src\TShock`, with its `TerrariaServerAPI` submodule on [NyxStudios/TerrariaAPI-Server#286](https://github.com/NyxStudios/TerrariaAPI-Server/pull/286). Both pin OTAPI 3.3.15 (Terraria 1.4.6.1); the test build uses **OTAPI 3.3.18 (Terraria 1.4.6.2)** instead, which matches Steam's client. Both use network protocol 329.
  - **32-bit, on purpose.** 1.4.6 networking (the GNS crossplay path consoles use) needs Re-Logic's native `GNS_Wrapper.dll`, and Re-Logic ships it for Windows as **32-bit only**, in the game and in the official dedicated server download. The pull request's author made a 64-bit rebuild; instead the test server runs TShock on Microsoft's 32-bit .NET 9 runtime (`dotnet-x86\`, installed privately) with Re-Logic's own DLLs from the 1.4.6.2 server download. That took a 2-line change to the pull request's native-library loader in `TShockLauncher\Program.cs` (pick `win-x86` in a 32-bit process) and a `win-x86` entry in `TShockLauncher.csproj`.
  - **The PC client came in over GNS.** The server logged the player from a virtual network adapter's address, not `127.0.0.1`, while its TCP port only listens on `127.0.0.1`. So the join used the UDP path, the same one consoles use.
  - **Layout:** `server-146\` (the build, the plugin, a copy of the `tshock\` settings; the 6.2.1 `server\` is untouched), `worlds\testworld-146.wld` (a copy: a world opened in 1.4.6 can't go back to 1.4.5), and `start-146.ps1` to run it (`-Lan` listens on every network, for consoles on the wifi). The plugin listens on the default port, 47821.
  - **The plugin needed no code changes for 1.4.6.2.** Build it with `-p:TShockPath=..\..\tshock-server\server-146`.
  - **Testing notes:** uv's managed Python links are broken on this PC; the tests run with `terraria-builder\mcp-server\.venv\Scripts\python.exe` and `PYTHONPATH` set to this worktree's `mcp-server\src`. `smoke_test.py` stops at `get_context` until a player is on. The MCP library doesn't pass `TERRARIA_BUILDER_PORT` to the server it starts, so `smoke_test.py` only reaches a listener on the default port.
- **T4: done (Dec 9), branch `tshock/port`.** Builds and undos now reach players who are already connected. Checked in game on the 1.4.6.2 test server: "a medium lookout tower to my right" (464 tiles, 2 builds) appeared while the player watched, and `/mcp undo` took both builds away the same way. `test_tshock_undo.py` still passes 12/12.

  How it works:
  - **`Host.SyncArea(area)`** runs after every build and every undo (`EditEngine`). On the server it marks the world sections the area touches (200 x 150 tiles each, plus one tile around the area for re-framed neighbours) as not sent, for every connected player, then calls the game's `RemoteClient.CheckSection` so sections around each player are sent again right away; the rest go out when the player comes near. This is how TShock's teleport refreshes the world, and the game builds the packets itself, so it follows the game's own format. A section carries blocks, walls, liquids, paint, wires, chests, signs and logic sensors, and the game frames the tiles on arrival. In the mod it does nothing.
  - **The safety checks keep clear of every player:** solid blocks and furniture inside anyone, lava within 3 tiles of anyone, and undo bringing blocks back where anyone stands. `Players.All()` and `TileRect.OfEveryone()` list them. On a server the refusal names the player ("inside the player lets be funny"); the mod's messages are unchanged.
  - **The mod still compiles** (compile-only build, 0 errors, 0 warnings); its test suite wasn't rerun, since in the mod the changes only rename the one player it checks.

  **Not yet checked:**
  - **A second player:** another player watching builds appear, and builds refusing to go inside them.
  - **A player who joins after a build** (should get the finished build from the normal join).
  - **Liquids and logic sensors** reaching players (they ride in the same sections, but no test placed them with a player on).
  - **Builds near the edge of what's on a player's screen,** and whether big builds over several sections arrive in one go.
- **T7, first try: a console player built with `/mcp` (Dec 9).** A console on the home wifi joined the 1.4.6.2 test server (started with `start-146.ps1 -Lan`, at the PC's wifi address, port 7777) with Crossplay on. It came in as a guest from `192.168.50.98`, a different subnet from the PC's `192.168.1.141` that the router passes between. No plugin or server changes were needed.
  - **`/mcp ping`** from console chat ran, and the reply showed on the console.
  - **"please make a modest fortress with some defense to the left"** from console chat built a gray-brick fortress with towers and dart traps on pressure plates (206 s, 17 steps), and the console player saw it appear live (T4) and got the summary in chat.
  - **Slash commands from console chat** reach TShock like a PC player's.
  - **The server said** "Automatic port forwarding failed for this crossplay session. The host requires a router with UPnP enabled." That doesn't matter on the same wifi; friends joining over the internet will need UPnP or a forwarded port 7777 (UDP).

  **Problems seen:**
  - **The console dropped twice, without a reason in the log:** once about 2 minutes after joining (after a ping), once about 5 minutes after (a minute after the fortress finished). The only sign is the vanilla "last player left" world save; the server kept running. Not yet known whether the console showed a message, or whether it's the network, the console or the pull requests.
  - **TShock never logs the leave** ("has left" / "disconnected"). TSAPI's `RemoteClient_Reset` hook (`ServerHooks.cs`) only raises `ServerLeave` when `client.IsActive` is still true, and on 1.4.6's GNS connections it seems to be false by then, so TShock's leave handler never runs and keeps a stale `TSPlayer` in the slot. A tester already reported the missing "has left" on the pull request (see Risks).

  **Not yet checked:** `/mcp undo` from a console, which console it was (PlayStation or Xbox), a console and a PC player together, and a friend joining over the internet.
- **T5: done (Dec 9), branch `tshock/port`.** `trigger` works on the server, so Claude can test the circuits it builds there. Checked in game on the 1.4.6.2 test server: `build_7seg.py` built the 7-segment display (74 x 28, logic gates) next to a PC player and stepped through all 10 digits with `trigger`, every one right, and the player saw each digit change on screen. All 18 test presses were undone.

  What changed, all in `Trigger.cs`:
  - **No single-player refusal.**
  - **It keeps clear of every player:** an actuated block that would turn solid inside anyone is refused, naming who (`TileRect.OfEveryone()`, as builds do since T4).
  - **Players see the result:** after a trigger that changed something, `Host.SyncArea` sends the circuit's area again to every player, like a build. Undoing a trigger already did (T4).

  Tests: the new `test_tshock_trigger.py` (no player needed) builds a small rig, flips its switches (a torch, three actuated bricks), undoes everything and checks the area is exactly as before: 15/15. `test_tshock_undo.py` still passes 12/12. `build_7seg.py slow` pauses 2 s on each digit so it can be watched in game. The mod compiles (0 errors, 0 warnings); its tests weren't rerun.

  **Not yet checked:** a player flipping the display's switches by hand (the game's own path, not Claude's), timers (they keep switching after the trigger, through the game's own syncing), and the actuated-block refusal with a player standing in a gate.

## The goal

Let friends on PlayStation and Xbox use the builder in a world hosted on your PC. Terraria 1.4.6 (Nov 24, 2026) added crossplay, but only for vanilla Terraria: consoles can't run tModLoader or join a tModLoader world. So the game side of the builder moves into a **TShock plugin**. TShock runs a vanilla dedicated server with plugins, so players with the normal game can join, and the plugin makes the edits on the server, which sends them to everyone.

Console players would ask with `/mcp` in chat. Claude Code and the MCP server still run on the PC that hosts the server.

**Not possible:**
- **Switch players** can't join privately hosted dedicated servers at all (Nintendo's restriction), so they can't join this world.
- **The request editor** can't come along. A server plugin can't add on-screen UI to players' games, so everyone uses plain chat.

**The tModLoader mod stays.** It keeps working for single player, with the request editor, and gets the shared fixes from this work.

## What we found in the code

- **Most of the building logic is the game's own code,** which a TShock server has too: `WorldGen` placement, `TileObjectData` furniture rules, `Wiring.HitSwitch`, housing checks, item names through `Lang` and `ContentSamples`.
- **But the code reads and writes tiles through tModLoader's tile API** (`t.HasTile`, `t.TileType`, `t.Slope`, `t.RedWire`, `t.Get<TileWallWireStateData>()`...): about 170 uses in 12 files, most of them in `EditEngine.cs`, `AreaReader.cs`, `Trigger.cs` and `Snapshot.cs`. A TShock server uses vanilla's older tile API (`active()`, `type`, `slope()`, `wire()`...). This is the main reason the port is more than moving files.
- **The code assumes one local player** in 7 places outside the request editor (`Main.LocalPlayer` in `ContextCommand`, `EditEngine` ×2, `Trigger`, `AreaReader`, `AreaRenderer`, and `CommandRouter`'s `status` reply).
- **It never sends edits over the network.** In single player there's nobody to send them to.
- **It refuses to run on a server on purpose:** `ListenerSystem` skips dedicated servers, and `Trigger` refuses outside single player.
- **Chat and settings are tModLoader-only:** `Main.NewText` for messages, `ModCommand` for `/mcp`, `ModConfig` for the Claude settings.
- **Carries over as it is:** the TCP listener and JSON commands, blueprint parsing, protection rules, furniture rules, wire characters, and the Claude Code launch with its lockdown flags (`--strict-mcp-config`, `--allowedTools mcp__terraria__*`, `--permission-mode dontAsk`).
- **The Python MCP server** barely changes: it already talks to `127.0.0.1:47821` and doesn't care what's on the other end.

## How the code is shared

- The plugin gets a new folder, `plugin-tshock/`, next to `mod/`.
- Shared files stay where they are in `mod/TerrariaBuilder/` and are **linked** into the plugin's project instead of copied, so a fix lands in both versions.
- Where the two APIs differ, a small shared layer hides it:
  - **Tile access:** one set of helpers (has a block, block type, slope, wires...) with a tModLoader version and a TShock version, picked at build time.
  - **Snapshots** get two versions, since they copy whole tiles.
  - **The builder player:** commands get the player they build around (position and body), instead of reading `Main.LocalPlayer`.
  - **Chat out:** one `Post(text, colour, to)` call.
- **Every change to a shared file is checked against the tModLoader mod** with the existing test scripts before it merges, so the working version never breaks.

## Build steps

Each step ends with something to try, like the other plans. Steps T1 to T6 can be built and tested now on TShock 6.2.1 (Terraria 1.4.5.8) with PC players. Only T7 needs TShock's 1.4.6 release.

**T1. Share the building code (tModLoader side first).**
- Add the tile access layer and the builder-player parameter, and switch the 12 files over to them.
- No new features: the mod should behave exactly as before.

Test: in tModLoader, the whole existing suite passes against the game (`smoke_test.py`, `test_phase3/4/5/7.py`, `test_roofs_ropes.py`, `test_wiring_w1/w3/w4/w5.py`), and `build_7seg.py` still builds a working digit.

**T2. Plugin skeleton.**
- `plugin-tshock/` project: a .NET 9 TShock plugin.
- On start it opens the same listener on `127.0.0.1:47821` (this PC only, as now).
- It runs commands on the game thread through TShock's update hook, the equivalent of `MainThread`.
- It clears undo history when the server shuts down or the world changes, and logs to TShock's log.

Test: a TShock server with a copy of the test world; `smoke_test.py` gets `ping`, `status` and `get_context` answers.

**T3. Reading the world.**
- `get_context` takes a `player` name. With no name it uses whoever made the current `/mcp` request, or the only player online; if several are online it says so and lists them.
- `read_area`, `lookup_items` and `check_housing` work on the server.
- `render_area`: check whether map colours work on a dedicated server. If they don't, add a colour table of our own.
- The MCP server's tool descriptions mention the `player` argument.

Test: from the Claude desktop app, "describe the area around <player>" while two PC players are connected.

**T4. Builds everyone sees.**
- After every build and every undo, send the changed area to all connected players, in pieces small enough for the game's network messages. Builds can be up to 200 × 150.
- Also send liquids and tile entities (logic sensors).
- The safety check keeps clear of every player's body, not just one.

Test: `test_phase3/4/5.py` and `test_roofs_ropes.py` pass on the server. A second PC player watches the builds appear and disappear on undo, and a player who joins afterwards sees the finished build.

**T5. Wiring and `trigger` on the server.**
- Lift `Trigger`'s single-player refusal and check that the switched doors, lamps and blocks reach every player.
- `trigger` refuses an actuated block that would turn solid inside *any* player, not just one.

Test: `test_wiring_w1/w3/w4/w5.py` and `build_7seg.py` on the server; a second player flips the 7-segment switches and sees the right digits.

**T6. `/mcp` in chat.**
- A TShock `/mcp` command with every subcommand the mod has (`undo`, `undo step`, `stop`, `new`, `status`, `ping`, `help`). Plain `/mcp` shows help instead of opening the editor.
- A TShock permission (`terrariabuilder.use`) decides who may use it, so strangers can't spend your Claude usage.
- Whoever sends a request becomes the builder player for it. Progress lines go to them, and the finished summary goes to everyone.
- One request at a time; others get "Claude is busy with <name>'s request".
- Claude settings move from `ModConfig` to a JSON file in TShock's folder.

Test: a PC player types `/mcp build a small stone house to my right` and gets the house, progress lines and an undo.

**T7. Crossplay (can be tried now on the 1.4.6.2 test server; the release still waits for TShock's).**
- Move to the TShock release for Terraria 1.4.6 and fix whatever changed.
- Have a PlayStation or Xbox player join on your wifi and type an `/mcp` request.

Test: a console player asks for a house, sees it built, and undoes it.

**T8. Docs.**
- The README gets a third way to play (a server for friends, including consoles), with TShock setup steps and the Switch limit.
- The tModLoader mod stays documented as the single-player version.

## Risks

- **TShock's 1.4.6 release has no date.** As of Dec 9 the pull requests ([#3331](https://github.com/Pryaxis/TShock/pull/3331), [TSAPI #286](https://github.com/NyxStudios/TerrariaAPI-Server/pull/286)) are open and waiting for review, and a tester reported bugs in them ("has left" never announced, duplicate join and connect lines). The test server built from them (see Progress) is enough to build and test T3 to T7, but it isn't something to hand to friends. When the release ships, rebuild the plugin against it; the plugin's code doesn't depend on which build runs it.
- **Testing on 1.4.5.8 needed an older PC Terraria. Settled:** Steam's Betas for Terraria only offer older versions, not 1.4.5.8, so testing moved to the 1.4.6.2 test server.
- **The test server runs 32-bit,** because Re-Logic ships GNS for Windows as 32-bit only. That limits the server to about 4 GB of memory, which is plenty for one world. TShock's official 1.4.6 release may solve this another way.
- **T1 changes the working mod.** It's the biggest change to existing code. The tag, the branch and the full test suite before merging are the safety net.
- **Undo can wipe other players' work.** Undo restores the whole area it saved. If someone builds or mines in that area after a Claude build, undoing puts their tiles back too. In single player that was only ever you; on a server it's anyone. See the decision below.
- **Big builds over the network.** 60,000 tile changes per request is a lot to send at once; large builds may need to be spread over a few frames or sent as whole map sections.
- **Console chat.** Console players type with a controller and an on-screen keyboard; long build requests will be tiring, and it's not yet confirmed how slash commands behave in console chat.
- **Console online subscriptions.** Over the internet, PlayStation and Xbox players need an online subscription to join a PC server. On local wifi it's not clear whether a dedicated server counts as local play.
- **Nobody with tModLoader can join.** PC players use plain Terraria (Steam) for the server; the tModLoader version is single player only.

## Decisions for you

- **Who can use `/mcp`:** only you, or everyone you add to a TShock group? I'd start with only you plus a "builders" group you add friends to.
- **Conversations:** one shared Claude conversation for the whole server, or one per player? I'd do one per player, so "make it taller" means that player's last build.
- **Undo over other players' changes:** refuse when tiles in the area changed since the build, or undo anyway with a warning? I'd refuse and say what changed.
- **When to start:** build T1 to T6 now on 1.4.5.8, or wait for TShock 1.4.6? I'd start now, since only T7 needs the new version.
