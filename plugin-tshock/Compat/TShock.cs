// The TShock side of everything that differs between tModLoader and a TShock server.
//
// The building code (Bridge/, Building/, World/) is shared with the tModLoader mod and goes
// through these names instead of the game's API. The mod's Compat\TModLoader.cs is the twin
// of this file: keep the two in step, with the same names and the same meaning.
//
// A TShock server runs vanilla Terraria, whose tile API is older than tModLoader's: tiles are
// ITile objects with methods such as active() and slope(), where tModLoader has properties
// such as HasTile and Slope. GameTile below wraps an ITile in tModLoader's property names, so
// the shared code reads the same on both.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Map;
using Terraria.ObjectData;
using TShockAPI;

namespace TerrariaBuilder.Compat
{
	// tModLoader's names for a tile's slope; vanilla stores the same numbers as a byte.
	internal enum SlopeType : byte
	{
		Solid = 0,
		SlopeDownLeft = 1,
		SlopeDownRight = 2,
		SlopeUpLeft = 3,
		SlopeUpRight = 4,
	}

	// One tile of the world, with tModLoader's property names. Like tModLoader's Tile it's a
	// handle: changing a property changes the world.
	internal struct GameTile
	{
		private readonly ITile _t;

		public GameTile(ITile t) => _t = t;

		// The vanilla tile, for the game's own methods (they take an ITile).
		public ITile Raw => _t;

		public bool HasTile { get => _t.active(); set => _t.active(value); }
		public ushort TileType { get => _t.type; set => _t.type = value; }
		public ushort WallType { get => _t.wall; set => _t.wall = value; }
		public short TileFrameX { get => _t.frameX; set => _t.frameX = value; }
		public short TileFrameY { get => _t.frameY; set => _t.frameY = value; }

		public SlopeType Slope { get => (SlopeType)_t.slope(); set => _t.slope((byte)value); }
		public bool IsHalfBlock { get => _t.halfBrick(); set => _t.halfBrick(value); }

		public byte TileColor { get => _t.color(); set => _t.color(value); }
		public byte WallColor { get => _t.wallColor(); set => _t.wallColor(value); }

		public byte LiquidAmount { get => _t.liquid; set => _t.liquid = value; }
		public int LiquidType { get => _t.liquidType(); set => _t.liquidType(value); }

		public bool RedWire { get => _t.wire(); set => _t.wire(value); }
		public bool BlueWire { get => _t.wire2(); set => _t.wire2(value); }
		public bool GreenWire { get => _t.wire3(); set => _t.wire3(value); }
		public bool YellowWire { get => _t.wire4(); set => _t.wire4(value); }
		public bool HasActuator { get => _t.actuator(); set => _t.actuator(value); }
		public bool IsActuated { get => _t.inActive(); set => _t.inActive(value); }
	}

	internal static class Tiles
	{
		public static GameTile At(int x, int y) => new(Main.tile[x, y]);

		// The furniture placement rules for the object this tile belongs to, or null.
		public static TileObjectData ObjectData(GameTile t) => TileObjectData.GetTileData(t.Raw);

		// The tile's colour on the world map. A server never sets up the map's colour tables
		// (only the game client does), so they're built here the first time.
		public static Color MapColor(int x, int y)
		{
			if (!_mapReady) {
				MapHelper.Initialize();
				_mapReady = true;
			}
			return MapHelper.GetMapTileXnaColor(MapHelper.CreateMapTile(x, y, 255), x, y);
		}

		private static bool _mapReady;
	}

	// Items lying in the world (slots 0 to Main.maxItems - 1). Vanilla 1.4.5 keeps them as
	// WorldItem, not Item.
	internal static class DroppedItems
	{
		public static bool IsActive(int i) => Main.item[i].active;

		public static Rectangle Hitbox(int i) => Main.item[i].Hitbox;

		// Also tells every player the item is gone.
		public static void Remove(int i) => Main.item[i].TurnToAirAndSync();
	}

	// What makes a room a home, as the game judges it. Vanilla 1.4.5 keeps the furniture
	// lists as flags by tile type, and its room check takes no NPC.
	internal static class Housing
	{
		public static bool GameFindsNeeds() => WorldGen.RoomNeeds();

		public static bool CountsAsDoor(int type) => Terraria.ID.TileID.Sets.RoomNeeds.CountsAsDoor[type];
		public static bool CountsAsTable(int type) => Terraria.ID.TileID.Sets.RoomNeeds.CountsAsTable[type];
		public static bool CountsAsChair(int type) => Terraria.ID.TileID.Sets.RoomNeeds.CountsAsChair[type];
		public static bool CountsAsLight(int type) => Terraria.ID.TileID.Sets.RoomNeeds.CountsAsTorch[type];
	}

	// An exact copy of one tile (block, wall, liquid, paint, slope, wires, frames, coatings),
	// for undo snapshots.
	internal struct TileCopy
	{
		private Tile _copy;

		public static TileCopy Of(GameTile t)
		{
			var copy = new Tile();
			copy.CopyFrom(t.Raw);
			return new TileCopy { _copy = copy };
		}

		public readonly void WriteTo(GameTile t) => t.Raw.CopyFrom(_copy);
	}

	internal static class Players
	{
		// The player a request builds around and keeps clear of. For now, the first player
		// on the server (step T3 lets a request name the player), or null if nobody is on.
		public static Player Builder
		{
			get {
				for (int i = 0; i < Main.maxPlayers; i++) {
					Player p = Main.player[i];
					if (p != null && p.active)
						return p;
				}
				return null;
			}
		}

		// Every player on the server, for the "inside a player" checks, with how messages name
		// them ("the player" keeps the mod's wording, then their name).
		public static IEnumerable<(Player Player, string Who)> All()
		{
			for (int i = 0; i < Main.maxPlayers; i++) {
				Player p = Main.player[i];
				if (p != null && p.active)
					yield return (p, $"the player {p.name}");
			}
		}
	}

	internal static class Host
	{
		private static readonly ConcurrentQueue<Action> Queue = new();
		private static volatile bool _inWorld;

		public static bool IsSinglePlayer => false;

		// The server has finished loading its world.
		public static bool InWorld => _inWorld;

		public const string NotInWorldMessage = "the server hasn't finished loading its world yet";
		public const string NoPlayerMessage = "no player is on the server";

		public static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

		// How many block, wall and item types exist. A TShock server has no other mods' ones.
		public static int TileCount => Terraria.ID.TileID.Count;
		public static int WallCount => Terraria.ID.WallID.Count;
		public static int ItemCount => Terraria.ID.ItemID.Count;

		public static string ModdedTileName(int type) => null;
		public static string ModdedWallName(int type) => null;

		// Runs on the server's main thread, from the plugin's tick hook (within about 1/60 s).
		public static void RunOnMainThread(Action work) => Queue.Enqueue(work);

		// Shows every player the latest state of an area after a build or undo changed it. Main
		// thread only.
		//
		// The server sends the world to each player in sections of 200 x 150 tiles, and remembers
		// which ones it has sent (RemoteClient.TileSections). Builds change tiles directly, which
		// tells nobody, so this marks the sections the area touches as unsent and lets the game
		// send them again: right away for sections around the player (CheckSection, as TShock's
		// teleport does), and when they come near for the rest. A section carries blocks, walls,
		// liquids, paint, wires, and the chests, signs and logic sensors in it, and the game
		// frames the tiles on arrival.
		public static void SyncArea(World.TileRect area)
		{
			// One tile more on each side: a build or undo re-frames its neighbours too.
			if (!World.TileRect.TryClipToWorld(area.Left - 1, area.Top - 1, area.Width + 2, area.Height + 2, out World.TileRect r))
				return;
			int sx1 = Netplay.GetSectionX(r.Left), sx2 = Netplay.GetSectionX(r.Right);
			int sy1 = Netplay.GetSectionY(r.Top), sy2 = Netplay.GetSectionY(r.Bottom);

			for (int i = 0; i < Main.maxPlayers; i++) {
				RemoteClient client = Netplay.Clients[i];
				if (client == null || !client.IsActive || client.TileSections == null)
					continue;
				bool resend = false;
				for (int sx = sx1; sx <= sx2; sx++) {
					for (int sy = sy1; sy <= sy2; sy++) {
						if (client.TileSections[sx, sy]) {
							client.TileSections[sx, sy] = false;
							resend = true;
						}
					}
				}
				Player p = Main.player[i];
				if (resend && p != null && p.active)
					RemoteClient.CheckSection(i, p.position);
			}
		}

		// A line in chat for everyone on the server, and in the server's console. Main thread only.
		public static void Post(string text, Color color)
		{
			TSPlayer.All.SendMessage(text, color);
			TSPlayer.Server.SendMessage(text, color);
		}

		public static void LogInfo(string message) => TShock.Log.ConsoleInfo(message);

		public static void LogWarn(string message, Exception e = null) =>
			TShock.Log.ConsoleWarn(e == null ? message : $"{message}: {e}");

		public static void LogError(string message, Exception e) =>
			TShock.Log.ConsoleError(e == null ? message : $"{message}: {e}");

		// Where an admin finds the log, and changes the /mcp bridge's settings.
		public static string LogWhere => "the server's log (tshock\\logs)";
		public static string SettingsWhere => $"tshock\\{SettingsFileName} (read on every request)";

		private const string SettingsFileName = "TerrariaBuilder.json";
		private static string SettingsPath => Path.Combine(TShock.SavePath, SettingsFileName);

		// Read fresh for every request, so edits apply without a restart. A missing file is
		// created with the defaults; a broken one falls back to them and says so in the log.
		public static Chat.BridgeSettings BridgeSettings
		{
			get {
				try {
					if (!File.Exists(SettingsPath)) {
						var defaults = new Chat.BridgeSettings();
						File.WriteAllText(SettingsPath, JsonSerializer.Serialize(defaults, new JsonSerializerOptions { WriteIndented = true }));
						return defaults;
					}
					return JsonSerializer.Deserialize<Chat.BridgeSettings>(File.ReadAllText(SettingsPath)) ?? new Chat.BridgeSettings();
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) {
					LogWarn($"Terraria Builder: couldn't read {SettingsPath}, using the defaults", e);
					return new Chat.BridgeSettings();
				}
			}
		}

		// Anyone with the terrariabuilder.use permission may ask; the command checks that.
		public static string CantAskClaudeReason => null;

		// No request editor on a server: /mcp on its own shows help.
		public static bool OpenRequestEditor(Action<string, Color> reply) => false;

		public const string EditorHint = "";

		// Called by the plugin.
		internal static void OnWorldReady() => _inWorld = true;

		internal static void OnWorldClosed() => _inWorld = false;

		internal static void RunQueuedWork()
		{
			while (Queue.TryDequeue(out Action work))
				work();
		}
	}

	// Listener commands only this host has.
	internal static class HostCommands
	{
		// Test helpers exist only when the server starts with TERRARIA_BUILDER_TEST=1.
		private static readonly bool Testing = Environment.GetEnvironmentVariable("TERRARIA_BUILDER_TEST") == "1";

		public static bool TryHandle(string cmd, Bridge.Args args, out Bridge.CommandResult result)
		{
			result = default;
			if (cmd == "give_items") {
				result = Bridge.CommandResult.Fail("giving items only works in the single-player mod for now, not on a server");
				return true;
			}
			if (Testing && cmd == "test_player_edit") {
				result = Bridge.CommandRouter.OnMain(() => PlayerEdit(args));
				return true;
			}
			if (Testing && cmd == "test_console") {
				result = TypeIntoConsole(args);
				return true;
			}
			return false;
		}

		// Types a line into the server console, e.g. {"text": "/mcp status"}. Replies go to the
		// console (the server's log).
		private static Bridge.CommandResult TypeIntoConsole(Bridge.Args args)
		{
			string text = args.Str("text");
			if (args.Failed)
				return Bridge.CommandResult.Fail(args.Error);
			return Commands.HandleCommand(TSPlayer.Server, text)
				? Bridge.CommandResult.Success("sent")
				: Bridge.CommandResult.Fail("TShock didn't take that as a command");
		}

		// Changes one tile the way another player would: no undo step, no safety checks.
		// {"x", "y", "block": tile type or -1 to remove}
		private static Bridge.CommandResult PlayerEdit(Bridge.Args args)
		{
			int x = args.Int("x"), y = args.Int("y"), block = args.Int("block", -1, Terraria.ID.TileID.Count - 1);
			if (args.Failed)
				return Bridge.CommandResult.Fail(args.Error);
			if (block < 0)
				WorldGen.KillTile(x, y, noItem: true);
			else
				WorldGen.PlaceTile(x, y, block, mute: true, forced: true);
			WorldGen.SquareTileFrame(x, y);
			return Bridge.CommandResult.Success("ok");
		}
	}
}
