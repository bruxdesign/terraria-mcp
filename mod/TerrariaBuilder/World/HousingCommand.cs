using System.Collections.Generic;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.World
{
	// check_housing: is the room containing (x, y) valid NPC housing, and if not, why?
	// Uses the game's own room check, plus a flood fill of the room for clearer reasons.
	internal static class HousingCommand
	{
		private const int MaxRoomTiles = 750; // the game's limit for a room's inside

		public static CommandResult Run(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			if (args.Failed)
				return CommandResult.Fail(args.Error);

			return CommandRouter.OnMain(() => {
				if (Main.gameMenu)
					return CommandResult.Fail(WorldQuery.NotInWorld);
				if (!WorldGen.InWorld(x, y, 10))
					return CommandResult.Fail("that point is outside the world");
				if (IsBoundary(Tiles.At(x, y)))
					return CommandResult.Fail($"({x}, {y}) is inside a block, door or platform; give a point in the room's open space");

				// The game's verdict.
				bool structureOk = WorldGen.StartRoomCheck(x, y);
				string gameReason = structureOk ? null : Words(WorldGen.roomCheckFailureReason.ToString());
				bool needsOk = structureOk && WorldGen.RoomNeeds(NPCID.Guide);

				// Our own look, for reasons.
				Flood flood = FloodRoom(x, y);
				Needs found = flood.Enclosed ? FindNeeds(flood) : new Needs();
				var problems = new List<string>();
				if (!string.IsNullOrWhiteSpace(gameReason))
					problems.Add($"the game says: {gameReason}");
				if (!flood.Enclosed)
					problems.Add($"not enclosed: the open space around ({x}, {y}) goes on for more than {MaxRoomTiles} tiles, so there's a gap in the walls, floor or ceiling (doors and platforms count as walls)");
				else if (flood.MissingWall > 0)
					problems.Add($"{flood.MissingWall} tiles inside have no background wall, e.g. ({flood.MissingWallAt.x}, {flood.MissingWallAt.y}); every inside tile needs one (a door gap doesn't)");
				if (flood.Enclosed) {
					if (!found.Door) problems.Add("no door (or a platform in the outer wall)");
					if (!found.Table) problems.Add("no table or other flat surface item");
					if (!found.Chair) problems.Add("no chair or other comfort item");
					if (!found.Light) problems.Add("no light source (torch, lantern, candle...)");
				}
				if (!structureOk && flood.Enclosed && flood.MissingWall == 0)
					problems.Add($"the game rejects the room's shape or size: it has {flood.Tiles} open tiles inside; a room needs at least 60 tiles counting its walls, floor and ceiling, and at most {MaxRoomTiles} inside");

				bool valid = structureOk && needsOk;
				return CommandResult.Success(new JsonObject {
					["valid"] = valid,
					["verdict"] = valid ? "valid housing: a town NPC can live here" : "not valid housing",
					["problems"] = ToJson(problems),
					["has_door"] = found.Door,
					["has_table"] = found.Table,
					["has_chair"] = found.Chair,
					["has_light"] = found.Light,
					["enclosed"] = flood.Enclosed,
					["open_tiles_inside"] = flood.Enclosed ? flood.Tiles : null,
					["room_box"] = flood.Enclosed ? new TileRect(flood.MinX, flood.MinY, flood.MaxX, flood.MaxY).ToBoxJson() : null,
					["note"] = valid
						? "Homeless town NPCs move in on their own over time; the player can also assign one with the housing menu."
						: null,
				});
			});
		}

		private static bool IsBoundary(GameTile t) =>
			t.HasTile && !t.IsActuated &&
			(Main.tileSolid[t.TileType] || TileID.Sets.Platforms[t.TileType] || t.TileType == TileID.OpenDoor);

		private sealed class Flood
		{
			public bool Enclosed = true;
			public int Tiles;
			public int MissingWall;
			public (int x, int y) MissingWallAt;
			public int MinX = int.MaxValue, MinY = int.MaxValue, MaxX = int.MinValue, MaxY = int.MinValue;
		}

		private static Flood FloodRoom(int startX, int startY)
		{
			var f = new Flood();
			var seen = new HashSet<long>();
			var queue = new Queue<(int x, int y)>();
			queue.Enqueue((startX, startY));
			seen.Add(((long)startX << 32) | (uint)startY);

			while (queue.Count > 0) {
				(int x, int y) = queue.Dequeue();
				f.Tiles++;
				if (f.Tiles > MaxRoomTiles) {
					f.Enclosed = false;
					return f;
				}
				f.MinX = System.Math.Min(f.MinX, x);
				f.MinY = System.Math.Min(f.MinY, y);
				f.MaxX = System.Math.Max(f.MaxX, x);
				f.MaxY = System.Math.Max(f.MaxY, y);
				if (Tiles.At(x, y).WallType == WallID.None) {
					if (f.MissingWall == 0)
						f.MissingWallAt = (x, y);
					f.MissingWall++;
				}

				foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) {
					int nx = x + dx, ny = y + dy;
					if (!WorldGen.InWorld(nx, ny, 10)) {
						f.Enclosed = false;
						return f;
					}
					if (IsBoundary(Tiles.At(nx, ny)))
						continue;
					if (seen.Add(((long)nx << 32) | (uint)ny))
						queue.Enqueue((nx, ny));
				}
			}
			return f;
		}

		private sealed class Needs
		{
			public bool Door, Table, Chair, Light;
		}

		// Looks for the four kinds of furniture in the room and its walls (doors sit in the walls).
		private static Needs FindNeeds(Flood f)
		{
			var n = new Needs();
			for (int y = f.MinY - 1; y <= f.MaxY + 1; y++) {
				for (int x = f.MinX - 1; x <= f.MaxX + 1; x++) {
					GameTile t = Tiles.At(x, y);
					if (!t.HasTile)
						continue;
					int type = t.TileType;
					n.Door |= In(TileID.Sets.RoomNeeds.CountsAsDoor, type) || TileID.Sets.Platforms[type];
					n.Table |= In(TileID.Sets.RoomNeeds.CountsAsTable, type);
					n.Chair |= In(TileID.Sets.RoomNeeds.CountsAsChair, type);
					n.Light |= In(TileID.Sets.RoomNeeds.CountsAsTorch, type);
				}
			}
			return n;
		}

		private static bool In(int[] set, int type) => System.Array.IndexOf(set, type) >= 0;

		// "RoomIsTooSmall" -> "room is too small"; "None" -> null.
		private static string Words(string enumName)
		{
			if (string.IsNullOrEmpty(enumName) || enumName == "None")
				return null;
			var sb = new System.Text.StringBuilder();
			foreach (char c in enumName) {
				if (char.IsUpper(c) && sb.Length > 0)
					sb.Append(' ');
				sb.Append(char.ToLowerInvariant(c));
			}
			return sb.ToString();
		}

		private static JsonArray ToJson(List<string> items)
		{
			var a = new JsonArray();
			foreach (string s in items)
				a.Add(s);
			return a;
		}
	}
}
