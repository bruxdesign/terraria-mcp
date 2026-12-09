using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.World
{
	// A rectangle of tiles, inclusive on all sides, in world tile coordinates.
	internal readonly struct TileRect
	{
		public readonly int Left, Top, Right, Bottom;

		public TileRect(int left, int top, int right, int bottom)
		{
			Left = left;
			Top = top;
			Right = right;
			Bottom = bottom;
		}

		public int Width => Right - Left + 1;
		public int Height => Bottom - Top + 1;

		public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Top && y <= Bottom;

		public bool Intersects(TileRect o) =>
			o.Left <= Right && o.Right >= Left && o.Top <= Bottom && o.Bottom >= Top;

		// x/y/width/height form, for describing an area.
		public JsonObject ToAreaJson() => new() {
			["x"] = Left, ["y"] = Top, ["width"] = Width, ["height"] = Height,
		};

		// left/top/right/bottom form, for describing something's footprint.
		public JsonObject ToBoxJson() => new() {
			["left"] = Left, ["top"] = Top, ["right"] = Right, ["bottom"] = Bottom,
		};

		// Clips an x/y/width/height area to the world. False if nothing is left.
		public static bool TryClipToWorld(int x, int y, int width, int height, out TileRect rect)
		{
			int left = Math.Max(x, 0);
			int top = Math.Max(y, 0);
			int right = Math.Min(x + width - 1, Main.maxTilesX - 1);
			int bottom = Math.Min(y + height - 1, Main.maxTilesY - 1);
			rect = new TileRect(left, top, right, bottom);
			return left <= right && top <= bottom;
		}

		// The tiles a player's body overlaps.
		public static TileRect OfPlayer(Player p) => new(
			(int)(p.position.X / 16f),
			(int)(p.position.Y / 16f),
			(int)((p.position.X + p.width - 1) / 16f),
			(int)((p.position.Y + p.height - 1) / 16f));

		// The body of the player the current request builds around, or an empty rectangle far
		// outside the world when nobody is there (a server with no players), so every
		// "inside the player" check is simply false.
		public static TileRect OfBuilder() => Players.Builder is Player p ? OfPlayer(p) : Nowhere;

		// Every player's body, and how messages name them: builds keep clear of all of them,
		// not only the player who asked. Empty on a server with nobody on.
		public static List<(TileRect Body, string Who)> OfEveryone()
		{
			var bodies = new List<(TileRect, string)>();
			foreach ((Player p, string who) in Players.All())
				bodies.Add((OfPlayer(p), who));
			return bodies;
		}

		public static readonly TileRect Nowhere = new(-1000, -1000, -1001, -1001);
	}

	internal static class WorldQuery
	{
		public static string NotInWorld => Host.NotInWorldMessage;

		public const string CoordinatesNote =
			"Tile coordinates. x grows to the right; y grows DOWNWARD, so a smaller y is higher up. One tile is 16 pixels.";

		// Solid blocks and platforms: things you can stand on or build on top of.
		public static bool IsGround(GameTile t) =>
			t.HasTile && !t.IsActuated && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]);

		public static string TileName(int type)
		{
			if (type < TileID.Count)
				return TileID.Search.GetName(type);
			return Host.ModdedTileName(type) ?? $"Tile{type}";
		}

		public static string WallName(int type)
		{
			if (type < WallID.Count)
				return WallID.Search.GetName(type);
			return Host.ModdedWallName(type) ?? $"Wall{type}";
		}

		public static string LiquidName(int type) => type switch {
			LiquidID.Water => "Water",
			LiquidID.Lava => "Lava",
			LiquidID.Honey => "Honey",
			LiquidID.Shimmer => "Shimmer",
			_ => $"Liquid{type}",
		};
	}
}
