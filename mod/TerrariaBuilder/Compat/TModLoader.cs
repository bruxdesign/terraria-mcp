// The tModLoader side of everything that differs between tModLoader and a TShock server.
//
// The building code (Bridge/, Building/, World/) is shared with the TShock plugin. It never
// touches these game APIs directly; it goes through the names below instead. The plugin has
// its own copy of this file with the same names, built on vanilla Terraria's API. Here every
// member is a direct pass-through, so the mod behaves exactly as it did before the split.
//
// Keep the two copies in step: a member added here needs a TShock version too.

global using GameTile = Terraria.Tile;

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace TerrariaBuilder.Compat
{
	internal static class Tiles
	{
		// tModLoader's Tile is a handle: changing its properties changes the world.
		public static GameTile At(int x, int y) => Main.tile[x, y];

		// The furniture placement rules for the object this tile belongs to, or null.
		public static TileObjectData ObjectData(GameTile t) => TileObjectData.GetTileData(t);

		// The tile's colour on the world map.
		public static Color MapColor(int x, int y)
		{
			MapTile mapTile = MapHelper.CreateMapTile(x, y, 255);
			return MapHelper.GetMapTileXnaColor(ref mapTile);
		}
	}

	// Items lying in the world (slots 0 to Main.maxItems - 1).
	internal static class DroppedItems
	{
		public static bool IsActive(int i) => Main.item[i].active;

		public static Rectangle Hitbox(int i) => Main.item[i].Hitbox;

		public static void Remove(int i)
		{
			Item item = Main.item[i];
			item.TurnToAir();
			item.active = false;
		}
	}

	// What makes a room a home, as the game judges it.
	internal static class Housing
	{
		public static bool GameFindsNeeds() => WorldGen.RoomNeeds(NPCID.Guide);

		public static bool CountsAsDoor(int type) => In(TileID.Sets.RoomNeeds.CountsAsDoor, type);
		public static bool CountsAsTable(int type) => In(TileID.Sets.RoomNeeds.CountsAsTable, type);
		public static bool CountsAsChair(int type) => In(TileID.Sets.RoomNeeds.CountsAsChair, type);
		public static bool CountsAsLight(int type) => In(TileID.Sets.RoomNeeds.CountsAsTorch, type);

		private static bool In(int[] set, int type) => Array.IndexOf(set, type) >= 0;
	}

	// An exact copy of one tile (block, wall, liquid, paint, slope, wires, frames, coatings),
	// for undo snapshots.
	internal struct TileCopy
	{
		private TileTypeData _type;
		private WallTypeData _wall;
		private LiquidData _liquid;
		private TileWallWireStateData _state;
		private TileWallBrightnessInvisibilityData _coating;

		public static TileCopy Of(GameTile t) => new() {
			_type = t.Get<TileTypeData>(),
			_wall = t.Get<WallTypeData>(),
			_liquid = t.Get<LiquidData>(),
			_state = t.Get<TileWallWireStateData>(),
			_coating = t.Get<TileWallBrightnessInvisibilityData>(),
		};

		public readonly void WriteTo(GameTile t)
		{
			t.Get<TileTypeData>() = _type;
			t.Get<WallTypeData>() = _wall;
			t.Get<LiquidData>() = _liquid;
			t.Get<TileWallWireStateData>() = _state;
			t.Get<TileWallBrightnessInvisibilityData>() = _coating;
		}
	}

	internal static class Players
	{
		// The player a request builds around and keeps clear of. In single player, always you.
		public static Player Builder => Main.LocalPlayer;

		// Every player in the world, for the "inside a player" checks, with how messages name
		// them. In single player, only you.
		public static IEnumerable<(Player Player, string Who)> All()
		{
			yield return (Main.LocalPlayer, "the player");
		}
	}

	internal static class Host
	{
		public static bool IsSinglePlayer => Main.netMode == NetmodeID.SinglePlayer;

		// A world is loaded and playable (not the main menu).
		public static bool InWorld => !Main.gameMenu;

		public const string NotInWorldMessage = "not in a world: load a world in tModLoader first";
		public const string NoPlayerMessage = "no player in the world";

		public static string Version => ModContent.GetInstance<TerrariaBuilder>().Version.ToString();

		// How many block, wall and item types exist, including other mods' ones.
		public static int TileCount => TileLoader.TileCount;
		public static int WallCount => WallLoader.WallCount;
		public static int ItemCount => ItemLoader.ItemCount;

		// "OtherMod/Name" for another mod's block or wall, or null for the game's own.
		public static string ModdedTileName(int type) =>
			TileLoader.GetTile(type) is ModTile mt ? $"{mt.Mod.Name}/{mt.Name}" : null;

		public static string ModdedWallName(int type) =>
			WallLoader.GetWall(type) is ModWall mw ? $"{mw.Mod.Name}/{mw.Name}" : null;

		// Runs on the game's main thread; in single player this runs even while paused.
		public static void RunOnMainThread(Action work) => Main.QueueMainThreadAction(work);

		// Shows players the latest state of an area after a build or undo changed it. Single
		// player has nobody else to tell. Main thread only.
		public static void SyncArea(World.TileRect area) { }

		// A line in game chat. Call only on the main thread.
		public static void Post(string text, Color color) => Main.NewText(text, color);

		public static void LogInfo(string message) => Log.Info(message);

		public static void LogWarn(string message, Exception e = null) => Log.Warn(message, e);

		public static void LogError(string message, Exception e) => Log.Error(message, e);

		private static log4net.ILog Log => ModContent.GetInstance<TerrariaBuilder>().Logger;

		// Where a player finds the log, and changes the /mcp bridge's settings.
		public const string LogWhere = "client.log";
		public const string SettingsWhere = "Settings > Mod Configuration > Terraria Builder";

		public static Chat.BridgeSettings BridgeSettings => ModContent.GetInstance<Chat.BridgeConfig>().ToSettings();

		// Null if /mcp may ask Claude here, otherwise why not.
		public static string CantAskClaudeReason =>
			IsSinglePlayer ? null : "asking Claude from the game only works in single-player for now";

		// /mcp on its own opens the request editor. Returns false if this host has none.
		public static bool OpenRequestEditor(Action<string, Color> reply)
		{
			if (!IsSinglePlayer) {
				reply("Asking Claude from chat only works in single-player for now.", ChatColors.Warn);
				return true;
			}
			UI.EditorSystem.Open();
			return true;
		}

		// Added to /mcp help's first line.
		public const string EditorHint = "   (/mcp alone opens a bigger text box)";
	}

	// Listener commands only this host has: give_items, and the request editor's test commands.
	internal static class HostCommands
	{
		// False if this host has no such command.
		public static bool TryHandle(string cmd, Bridge.Args args, out Bridge.CommandResult result)
		{
			if (cmd == "give_items") {
				result = Commands.GiveItems.Run(args);
				return true;
			}
			return UI.EditorCommands.TryHandle(cmd, args, out result);
		}
	}
}
