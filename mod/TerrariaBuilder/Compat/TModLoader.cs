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
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaBuilder.Compat
{
	internal static class Tiles
	{
		// tModLoader's Tile is a handle: changing its properties changes the world.
		public static GameTile At(int x, int y) => Main.tile[x, y];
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
	}

	internal static class Host
	{
		public static bool IsSinglePlayer => Main.netMode == NetmodeID.SinglePlayer;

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

		// A line in game chat. Call only on the main thread.
		public static void Post(string text, Color color) => Main.NewText(text, color);

		public static void LogInfo(string message) => Log.Info(message);

		public static void LogError(string message, Exception e) => Log.Error(message, e);

		private static log4net.ILog Log => ModContent.GetInstance<TerrariaBuilder>().Logger;
	}
}
