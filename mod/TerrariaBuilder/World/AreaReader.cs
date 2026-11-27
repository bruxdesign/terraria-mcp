using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.World
{
	// read_area: describes a rectangle of the world.
	//   summary mode: ground height per column, what it's made of, protected objects, NPCs.
	//   grid mode:    one text grid per layer (tiles, walls, liquids), one character per tile.
	internal static class AreaReader
	{
		private const int MaxSummaryWidth = 400, MaxSummaryHeight = 300;
		private const int MaxGridWidth = 200, MaxGridHeight = 150, MaxGridCells = 30000;
		private const int MaxListed = 50;

		// Characters handed out to tile/wall kinds, most common first. '.' is always "empty".
		private const string Pool = "#=%&+*@$ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789~^:;<>!/|()[]{}";
		private static readonly string[] AllLayers = { "tiles", "walls", "liquids", "slopes", "paint", "wall_paint", "wires", "actuators" };

		public static CommandResult Run(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			int width = args.Int("width", 1, MaxSummaryWidth);
			int height = args.Int("height", 1, MaxSummaryHeight);
			string mode = args.Str("mode", "summary");
			List<string> layers = args.StrList("layers", "tiles");
			if (args.Failed)
				return CommandResult.Fail(args.Error);

			if (mode != "summary" && mode != "grid")
				return CommandResult.Fail("\"mode\" must be \"summary\" or \"grid\"");
			foreach (string layer in layers) {
				if (Array.IndexOf(AllLayers, layer) < 0)
					return CommandResult.Fail($"unknown layer \"{layer}\": use {string.Join(", ", AllLayers)}");
			}
			layers = layers.Distinct().ToList();
			if (layers.Count == 0)
				return CommandResult.Fail("\"layers\" is empty");

			if (mode == "grid") {
				if (width > MaxGridWidth || height > MaxGridHeight)
					return CommandResult.Fail($"grid mode reads at most {MaxGridWidth} x {MaxGridHeight} tiles; use summary mode or a smaller area");
				if (width * height * layers.Count > MaxGridCells)
					return CommandResult.Fail($"too much for one grid read ({width} x {height} x {layers.Count} layers); read fewer layers or a smaller area (limit {MaxGridCells} cells)");
			}

			return CommandRouter.OnMain(() => {
				if (Main.gameMenu)
					return CommandResult.Fail(WorldQuery.NotInWorld);
				if (!TileRect.TryClipToWorld(x, y, width, height, out TileRect area))
					return CommandResult.Fail("that area is entirely outside the world");

				var result = new JsonObject {
					["coordinates"] = WorldQuery.CoordinatesNote,
					["area"] = area.ToAreaJson(),
					["clipped_to_world"] = area.Left != x || area.Top != y || area.Width != width || area.Height != height,
				};

				if (mode == "grid")
					Grid(area, layers, result);
				else
					Summary(area, result);

				AddPlayer(area, result);
				return CommandResult.Success(result);
			});
		}

		// ---------- grid mode ----------

		private static void Grid(TileRect area, List<string> layers, JsonObject result)
		{
			result["how_to_read"] =
				"Each layer is a list of rows, top row first: row 0 is y = area.y, row 1 is y = area.y + 1, and so on. " +
				"Each character is one tile, left to right, starting at x = area.x. '.' means empty. " +
				"The legend gives each character's name and game ID.";

			foreach (string layer in layers) {
				if (layer == "wires") {
					result[layer] = FixedLayer(area, t => Wires.Get(t), m => m == 0 ? '.' : Wires.Char(m), Wires.Name,
						"Fixed characters, the same as a blueprint's wires layer: " + Wires.Key + ".");
					continue;
				}
				if (layer == "actuators") {
					result[layer] = FixedLayer(area, t => !t.HasActuator ? 0 : t.IsActuated ? 2 : 1, k => k switch { 1 => 'a', 2 => 'A', _ => '.' },
						k => k == 2 ? "actuator, block switched off" : "actuator",
						"a = actuator, A = actuator whose block is switched off (non-solid) right now.");
					continue;
				}
				result[layer] = layer switch {
					"tiles" => EncodeLayer(area, t => t.HasTile ? t.TileType : -1, WorldQuery.TileName),
					"walls" => EncodeLayer(area, t => t.WallType != WallID.None ? t.WallType : -1, WorldQuery.WallName),
					"liquids" => EncodeLayer(area, t => t.LiquidAmount > 0 ? t.LiquidType : -1, WorldQuery.LiquidName),
					// '.' = no block or a full block; otherwise the block's shape
					"slopes" => EncodeLayer(area, t => t.HasTile && Shapes.Of(t) != Shape.Full ? (int)Shapes.Of(t) : -1, k => Shapes.Name((Shape)k)),
					"paint" => EncodeLayer(area, t => t.HasTile && t.TileColor != PaintID.None ? t.TileColor : -1, Names.PaintName),
					_ => EncodeLayer(area, t => t.WallType != WallID.None && t.WallColor != PaintID.None ? t.WallColor : -1, Names.PaintName),
				};
			}
		}

		// A layer whose characters never change with the area read (so reads can be compared and
		// pasted back into a blueprint). kindOf returns 0 for "nothing here".
		private static JsonObject FixedLayer(TileRect area, Func<GameTile, int> kindOf, Func<int, char> charOf, Func<int, string> nameOf, string key)
		{
			var seen = new SortedSet<int>();
			var rows = new JsonArray();
			var sb = new StringBuilder(area.Width);
			for (int j = area.Top; j <= area.Bottom; j++) {
				sb.Clear();
				for (int i = area.Left; i <= area.Right; i++) {
					int kind = kindOf(Tiles.At(i, j));
					if (kind != 0)
						seen.Add(kind);
					sb.Append(charOf(kind));
				}
				rows.Add(sb.ToString());
			}
			var legend = new JsonObject();
			foreach (int kind in seen)
				legend[charOf(kind).ToString()] = nameOf(kind);
			return new JsonObject { ["legend"] = legend, ["key"] = key, ["rows"] = rows };
		}

		private static JsonObject EncodeLayer(TileRect area, Func<GameTile, int> kindOf, Func<int, string> nameOf)
		{
			var counts = new Dictionary<int, int>();
			for (int j = area.Top; j <= area.Bottom; j++) {
				for (int i = area.Left; i <= area.Right; i++) {
					int kind = kindOf(Tiles.At(i, j));
					if (kind >= 0)
						counts[kind] = counts.GetValueOrDefault(kind) + 1;
				}
			}

			List<int> byFrequency = counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
			var charFor = new Dictionary<int, char>();
			var legend = new JsonObject();
			for (int n = 0; n < byFrequency.Count; n++) {
				int kind = byFrequency[n];
				if (n < Pool.Length) {
					charFor[kind] = Pool[n];
					legend[Pool[n].ToString()] = $"{nameOf(kind)} ({kind})";
				}
				else {
					charFor[kind] = '?';
				}
			}
			if (byFrequency.Count > Pool.Length)
				legend["?"] = "other (too many kinds in this area to give each its own character)";

			var rows = new JsonArray();
			var sb = new StringBuilder(area.Width);
			for (int j = area.Top; j <= area.Bottom; j++) {
				sb.Clear();
				for (int i = area.Left; i <= area.Right; i++) {
					int kind = kindOf(Tiles.At(i, j));
					sb.Append(kind < 0 ? '.' : charFor[kind]);
				}
				rows.Add(sb.ToString());
			}

			return new JsonObject { ["legend"] = legend, ["rows"] = rows };
		}

		// ---------- summary mode ----------

		private static void Summary(TileRect area, JsonObject result)
		{
			var tiles = new Dictionary<int, int>();
			var walls = new Dictionary<int, int>();
			var liquids = new Dictionary<int, int>();
			int empty = 0;

			var ground = new JsonArray();
			int segStart = area.Left;
			int? segY = null;

			for (int i = area.Left; i <= area.Right; i++) {
				int? groundY = null;
				bool aboveIsGround = true; // unknown above the area's top row, so don't count it
				for (int j = area.Top; j <= area.Bottom; j++) {
					GameTile t = Tiles.At(i, j);

					if (t.HasTile)
						tiles[t.TileType] = tiles.GetValueOrDefault(t.TileType) + 1;
					else
						empty++;
					if (t.WallType != WallID.None)
						walls[t.WallType] = walls.GetValueOrDefault(t.WallType) + 1;
					if (t.LiquidAmount > 0)
						liquids[t.LiquidType] = liquids.GetValueOrDefault(t.LiquidType) + 1;

					bool isGround = WorldQuery.IsGround(t);
					if (groundY == null && isGround && !aboveIsGround)
						groundY = j;
					aboveIsGround = isGround;
				}

				// Run-length encode columns that share the same ground height.
				if (i == area.Left) {
					segY = groundY;
				}
				else if (groundY != segY) {
					ground.Add(Segment(segStart, i - 1, segY));
					segStart = i;
					segY = groundY;
				}
			}
			ground.Add(Segment(segStart, area.Right, segY));

			result["ground"] = ground;
			result["ground_note"] =
				"Per column range: ground_y is the first solid block or platform with open space above it, " +
				"scanning down from the top of the area. null means none was found in the area.";
			result["total_tiles"] = area.Width * area.Height;
			result["empty_tiles"] = empty;
			result["tiles"] = TopKinds(tiles, 12, WorldQuery.TileName);
			result["walls"] = TopKinds(walls, 8, WorldQuery.WallName);
			result["liquids"] = TopKinds(liquids, 4, WorldQuery.LiquidName);
			result["protected_objects"] = ProtectedObjects(area);
			result["protected_note"] =
				"Protected objects hold items or text. Builds must never overwrite or remove them.";
			result["town_npcs"] = TownNpcs(area);
		}

		private static JsonObject Segment(int fromX, int toX, int? groundY) => new() {
			["from_x"] = fromX, ["to_x"] = toX, ["ground_y"] = groundY,
		};

		private static JsonArray TopKinds(Dictionary<int, int> counts, int max, Func<int, string> nameOf)
		{
			var list = new JsonArray();
			foreach (var entry in counts.OrderByDescending(e => e.Value).Take(max))
				list.Add(new JsonObject { ["name"] = nameOf(entry.Key), ["id"] = entry.Key, ["count"] = entry.Value });
			if (counts.Count > max)
				list.Add(new JsonObject { ["name"] = $"...and {counts.Count - max} more kinds" });
			return list;
		}

		private static JsonArray ProtectedObjects(TileRect area)
		{
			var list = new JsonArray();

			for (int c = 0; c < Main.chest.Length && list.Count < MaxListed; c++) {
				Chest chest = Main.chest[c];
				if (chest == null || !area.Contains(chest.x, chest.y))
					continue;
				int items = 0;
				foreach (Item item in chest.item) {
					if (item != null && !item.IsAir)
						items++;
				}
				list.Add(new JsonObject {
					["kind"] = "chest",
					["x"] = chest.x,
					["y"] = chest.y,
					["tile"] = WorldQuery.TileName(Tiles.At(chest.x, chest.y).TileType),
					["name"] = string.IsNullOrEmpty(chest.name) ? null : chest.name,
					["items"] = items,
				});
			}

			for (int s = 0; s < Main.sign.Length && list.Count < MaxListed; s++) {
				Sign sign = Main.sign[s];
				if (sign == null || !area.Contains(sign.x, sign.y))
					continue;
				list.Add(new JsonObject {
					["kind"] = "sign",
					["x"] = sign.x,
					["y"] = sign.y,
					["tile"] = WorldQuery.TileName(Tiles.At(sign.x, sign.y).TileType),
				});
			}

			foreach (var kv in TileEntity.ByPosition) {
				if (list.Count >= MaxListed)
					break;
				Point16 pos = kv.Key;
				if (!area.Contains(pos.X, pos.Y))
					continue;
				list.Add(new JsonObject {
					["kind"] = kv.Value.GetType().Name,
					["x"] = pos.X,
					["y"] = pos.Y,
				});
			}

			return list;
		}

		private static JsonArray TownNpcs(TileRect area)
		{
			var list = new JsonArray();
			for (int n = 0; n < Main.maxNPCs; n++) {
				NPC npc = Main.npc[n];
				if (!npc.active || !npc.townNPC)
					continue;
				int nx = (int)(npc.Center.X / 16f);
				int ny = (int)((npc.Bottom.Y - 1) / 16f);
				if (area.Contains(nx, ny))
					list.Add(new JsonObject { ["name"] = npc.GivenOrTypeName, ["x"] = nx, ["feet_y"] = ny });
			}
			return list;
		}

		// ---------- shared ----------

		private static void AddPlayer(TileRect area, JsonObject result)
		{
			TileRect body = TileRect.OfPlayer(Players.Builder);
			result["player_in_area"] = body.Intersects(area) ? body.ToBoxJson() : null;
		}
	}
}
