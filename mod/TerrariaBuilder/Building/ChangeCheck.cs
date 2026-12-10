using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using TerrariaBuilder.Compat;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Building
{
	// On a server, other players can build or mine inside an area after Claude built there.
	// Undo restores the whole area, so it would wipe their work out too. To catch that, each
	// build records a fingerprint of every tile right after it's done, and undo first checks
	// the area still matches.
	//
	// The fingerprint covers what people change: blocks and their shape and paint, walls and
	// their paint, wires and actuators. It leaves out what the world changes by itself, or
	// what's just state: liquids, frames, switched-off (actuated) blocks, grass spreading over
	// dirt or mud, plants and trees growing, doors and gates opening and closing.
	internal static class ChangeCheck
	{
		// Only servers check: in single player the only other builder is you.
		public static bool Enabled => !Host.IsSinglePlayer;

		public static int[] Record(TileRect area)
		{
			var prints = new int[area.Width * area.Height];
			int k = 0;
			for (int j = area.Top; j <= area.Bottom; j++)
				for (int i = area.Left; i <= area.Right; i++)
					prints[k++] = Fingerprint(Tiles.At(i, j));
			return prints;
		}

		// The tiles that no longer match, up to `max` of them, and how many there are in all.
		public static List<(int X, int Y)> Differences(TileRect area, int[] prints, int max, out int total)
		{
			var found = new List<(int, int)>();
			total = 0;
			int k = 0;
			for (int j = area.Top; j <= area.Bottom; j++) {
				for (int i = area.Left; i <= area.Right; i++) {
					if (Fingerprint(Tiles.At(i, j)) != prints[k++]) {
						total++;
						if (found.Count < max)
							found.Add((i, j));
					}
				}
			}
			return found;
		}

		// "(3160, 445) now holds Stone Block" or "(3160, 445) is now empty".
		public static string Describe(int x, int y)
		{
			GameTile t = Tiles.At(x, y);
			string what = t.HasTile ? $"now holds {WorldQuery.TileName(t.TileType)}"
				: t.WallType != WallID.None ? $"now has only a {WorldQuery.WallName(t.WallType)} wall"
				: "is now empty";
			return $"({x}, {y}) {what}";
		}

		private static int Fingerprint(GameTile t)
		{
			int block = 0;
			if (t.HasTile && !GrowsOnItsOwn(t.TileType))
				block = HashCode.Combine(SameAs(t.TileType), (int)t.Slope, t.IsHalfBlock, t.TileColor);
			return HashCode.Combine(block, t.WallType, t.WallColor, Wires.Get(t), t.HasActuator);
		}

		// Plants, vines, grass decorations (anything cut by swinging a sword), trees and saplings.
		private static bool GrowsOnItsOwn(int type) =>
			Main.tileCut[type] || TileID.Sets.IsATreeTrunk[type] || TileID.Sets.CommonSapling[type]
			|| type == TileID.PalmTree || type == TileID.MushroomTrees;

		// Types that turn into each other on their own count as one.
		private static int SameAs(int type)
		{
			if (type == TileID.OpenDoor)
				return TileID.ClosedDoor;
			if (type == TileID.TallGateOpen)
				return TileID.TallGateClosed;
			if (type == TileID.TrapdoorOpen)
				return TileID.TrapdoorClosed;
			// Grass spreads over dirt and mud (and dies back): all of it counts as ground.
			if (type == TileID.Dirt || type == TileID.Mud || TileID.Sets.Conversion.Grass[type] || TileID.Sets.Conversion.JungleGrass[type]
				|| TileID.Sets.Conversion.MushroomGrass[type] || TileID.Sets.GrassSpecial[type])
				return TileID.Dirt;
			return type;
		}
	}
}
