using System.Collections.Generic;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ObjectData;
using TerrariaBuilder.World;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Building
{
	// Finds the tiles that belong to "protected objects": things that hold items or text
	// (chests, dressers, signs, item frames, mannequins, racks, pylons...). Their contents
	// live outside the tile grid, so no snapshot can bring them back. Builds never touch them.
	internal static class Protection
	{
		public static bool IsProtectedType(int type) =>
			Main.tileContainer[type]
			|| Main.tileSign[type]
			|| TileID.Sets.BasicChest[type]
			|| TileID.Sets.BasicDresser[type]
			|| type == TileID.ItemFrame
			|| type == TileID.WeaponsRack
			|| type == TileID.WeaponsRack2
			|| type == TileID.DisplayDoll
			|| type == TileID.HatRack
			|| type == TileID.FoodPlatter
			|| type == TileID.TeleportationPylon
			|| type == TileID.TargetDummy;
		// Logic sensors aren't protected: their tile entity holds no items or text, and the builder
		// creates it on placement and puts it right on undo (see Sensors).

		public static string Describe(int type)
		{
			if (TileID.Sets.BasicChest[type])
				return "chest";
			if (TileID.Sets.BasicDresser[type])
				return "dresser";
			if (Main.tileSign[type])
				return "sign";
			return WorldQuery.TileName(type);
		}

		public static long Key(int x, int y) => ((long)x << 32) | (uint)y;

		// Every protected tile position in the area, with a short description.
		public static Dictionary<long, string> Scan(TileRect area)
		{
			var found = new Dictionary<long, string>();

			for (int j = area.Top; j <= area.Bottom; j++) {
				for (int i = area.Left; i <= area.Right; i++) {
					GameTile t = Tiles.At(i, j);
					if (t.HasTile && IsProtectedType(t.TileType))
						found[Key(i, j)] = Describe(t.TileType);
				}
			}

			// Tile entities (including other mods' ones) cover their whole footprint. Logic sensors
			// are the exception (see above).
			foreach (var kv in TileEntity.ByPosition) {
				if (kv.Value is Terraria.GameContent.Tile_Entities.TELogicSensor)
					continue;
				Point16 origin = kv.Key;
				if (origin.X < area.Left - 8 || origin.X > area.Right || origin.Y < area.Top - 8 || origin.Y > area.Bottom)
					continue;
				GameTile t = Tiles.At(origin.X, origin.Y);
				TileObjectData data = t.HasTile ? TileObjectData.GetTileData(t) : null;
				int w = data?.Width ?? 1, h = data?.Height ?? 1;
				for (int dy = 0; dy < h; dy++) {
					for (int dx = 0; dx < w; dx++) {
						int x = origin.X + dx, y = origin.Y + dy;
						if (area.Contains(x, y))
							found.TryAdd(Key(x, y), kv.Value.GetType().Name);
					}
				}
			}

			return found;
		}
	}
}
