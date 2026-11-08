using System.Collections.Generic;
using Terraria;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ObjectData;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Building
{
	// Size, position and placement rules for multi-tile objects (doors, tables, chairs, torches...).
	// Furniture is positioned by its BOTTOM-LEFT tile.
	internal static class Furniture
	{
		public static TileObjectData Data(int type, int style) => TileObjectData.GetTileData(type, style);

		public static (int Width, int Height) Size(int type, int style)
		{
			TileObjectData data = Data(type, style);
			return (data?.Width ?? 1, data?.Height ?? 1);
		}

		// The tiles an object covers when its bottom-left tile is (x, bottomY).
		public static TileRect Footprint(int x, int bottomY, int type, int style)
		{
			(int w, int h) = Size(type, style);
			return new TileRect(x, bottomY - h + 1, x + w - 1, bottomY);
		}

		// The tile the game's placement code expects (the object's "origin"), for a footprint.
		public static (int X, int Y) Origin(TileRect footprint, int type, int style)
		{
			TileObjectData data = Data(type, style);
			return (footprint.Left + (data?.Origin.X ?? 0), footprint.Top + (data?.Origin.Y ?? 0));
		}

		// Objects that hold items or text can't be placed by the builder: their contents need
		// set-up the builder doesn't do, and undo couldn't safely remove them.
		public static string RefuseReason(int type)
		{
			if (Protection.IsProtectedType(type))
				return $"{Protection.Describe(type)}s hold items or text, so the builder doesn't place them; the player can add those by hand";
			return null;
		}

		// A plain-language description of what an object needs around it.
		public static string Needs(int type, int style)
		{
			if (type == TileID.Torches)
				return "a block below or beside it, or a background wall behind it";

			TileObjectData data = Data(type, style);
			if (data == null)
				return "nothing special";

			var needs = new List<string>();
			if (data.AnchorBottom.type != AnchorType.None)
				needs.Add($"{Describe(data.AnchorBottom.type)} under all {data.Width} of its bottom tiles");
			if (data.AnchorTop.type != AnchorType.None)
				needs.Add($"{Describe(data.AnchorTop.type)} above it");
			if (data.AnchorLeft.type != AnchorType.None)
				needs.Add($"{Describe(data.AnchorLeft.type)} on its left");
			if (data.AnchorRight.type != AnchorType.None)
				needs.Add($"{Describe(data.AnchorRight.type)} on its right");
			if (data.AnchorWall)
				needs.Add("a background wall behind it");
			needs.Add($"{data.Width}x{data.Height} tiles of empty space");
			return string.Join(", ", needs);
		}

		private static string Describe(AnchorType anchor)
		{
			var kinds = new List<string>();
			if (anchor.HasFlag(AnchorType.SolidTile)) kinds.Add("solid blocks");
			if (anchor.HasFlag(AnchorType.SolidWithTop)) kinds.Add("platforms");
			if (anchor.HasFlag(AnchorType.Table)) kinds.Add("a table");
			if (anchor.HasFlag(AnchorType.SolidSide)) kinds.Add("block sides");
			if (anchor.HasFlag(AnchorType.SolidBottom)) kinds.Add("block bottoms");
			if (anchor.HasFlag(AnchorType.Tree)) kinds.Add("a tree");
			if (anchor.HasFlag(AnchorType.AlternateTile)) kinds.Add("specific blocks");
			if (anchor.HasFlag(AnchorType.EmptyTile)) kinds.Add("empty space");
			return kinds.Count > 0 ? string.Join(" or ", kinds) : anchor.ToString();
		}
	}
}
