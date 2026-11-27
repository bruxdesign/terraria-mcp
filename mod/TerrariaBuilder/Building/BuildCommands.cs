using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.World;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Building
{
	// Parses the building commands and hands them to EditEngine. Name lookups use the
	// game's language data, so all parsing happens on the main thread.
	internal static class BuildCommands
	{
		// set_tiles: {"changes": [
		//   {"x", "y", "block": "Red Brick", "paint": "deep red", "slope": "bottom-right"},   place / replace
		//   {"x", "y", "remove": true},                                                       remove
		//   {"x", "y", "paint": "white"} or {"x", "y", "slope": "half"}                        change an existing block
		// ]}
		public static CommandResult SetTiles(Args args)
		{
			JsonArray changes = args.List("changes");
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (changes.Count > EditEngine.MaxOps)
				return CommandResult.Fail($"too many changes in one call ({changes.Count}; limit {EditEngine.MaxOps})");

			return CommandRouter.OnMain(() => {
				var ops = new List<EditOp>(changes.Count);
				for (int n = 0; n < changes.Count; n++) {
					var change = new Args(changes[n] as JsonObject);
					int x = change.Int("x");
					int y = change.Int("y");
					bool remove = change.Bool("remove", false);
					JsonNode block = change.Raw("block");
					JsonNode paintNode = change.Raw("paint");
					JsonNode slopeNode = change.Raw("slope");
					if (change.Failed)
						return CommandResult.Fail($"change #{n + 1}: {change.Error}");

					if (remove) {
						ops.Add(new EditOp(x, y, OpKind.RemoveBlock));
						continue;
					}

					int paint = -1;
					if (paintNode != null && !Names.TryResolvePaint(paintNode, out paint, out string paintError))
						return CommandResult.Fail($"change #{n + 1}: {paintError}");
					if (!Shapes.TryParse(slopeNode, out Shape shape, out string shapeError))
						return CommandResult.Fail($"change #{n + 1}: {shapeError}");

					if (block is null) {
						if (paint < 0 && shape == Shape.Keep)
							return CommandResult.Fail($"change #{n + 1}: give \"block\" to place, \"remove\": true, or \"paint\"/\"slope\" to change the block that's there");
						ops.Add(new EditOp(x, y, OpKind.ModifyBlock, Paint: paint, Shape: shape));
						continue;
					}

					if (!Names.TryResolveBlock(block, out int type, out int style, out string error))
						return CommandResult.Fail($"change #{n + 1}: {error}");
					string notAllowed = Shapes.CheckAllowed(type, shape);
					if (notAllowed != null)
						return CommandResult.Fail($"change #{n + 1}: {notAllowed}");
					ops.Add(new EditOp(x, y, OpKind.PlaceBlock, type, style, paint, shape));
				}
				return EditEngine.Apply($"set_tiles ({ops.Count} changes)", ops);
			});
		}

		// clear_area: {"x", "y", "width", "height", "blocks": true, "walls": false, "liquids": false}
		public static CommandResult ClearArea(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			int width = args.Int("width", 1, EditEngine.MaxWidth);
			int height = args.Int("height", 1, EditEngine.MaxHeight);
			bool blocks = args.Bool("blocks", true);
			bool walls = args.Bool("walls", false);
			bool liquids = args.Bool("liquids", false);
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (!blocks && !walls && !liquids)
				return CommandResult.Fail("nothing to clear: set at least one of blocks, walls, liquids to true");

			return CommandRouter.OnMain(() => {
				var ops = new List<EditOp>();
				for (int j = y; j < y + height; j++) {
					for (int i = x; i < x + width; i++) {
						if (blocks) ops.Add(new EditOp(i, j, OpKind.RemoveBlock));
						if (walls) ops.Add(new EditOp(i, j, OpKind.RemoveWall));
						if (liquids) ops.Add(new EditOp(i, j, OpKind.RemoveLiquid));
					}
				}
				string what = string.Join(" + ", Which(blocks, walls, liquids));
				return EditEngine.Apply($"clear_area {width}x{height} ({what})", ops);
			});
		}

		// place_liquid: {"x", "y", "width", "height", "liquid": "water" | "lava" | "honey"}
		// Fills every open tile in the rectangle. Refused unless the liquid is held in (see EditEngine).
		public static CommandResult PlaceLiquid(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			int width = args.Int("width", 1, EditEngine.MaxWidth);
			int height = args.Int("height", 1, EditEngine.MaxHeight);
			string name = args.Str("liquid", "water");
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			int liquid = (name ?? "").Trim().ToLowerInvariant() switch {
				"water" => LiquidID.Water,
				"lava" => LiquidID.Lava,
				"honey" => LiquidID.Honey,
				_ => -1,
			};
			if (liquid < 0)
				return CommandResult.Fail($"unknown liquid \"{name}\": use water, lava or honey");

			return CommandRouter.OnMain(() => {
				if (Main.gameMenu)
					return CommandResult.Fail(WorldQuery.NotInWorld);
				if (!WorldGen.InWorld(x, y, 1) || !WorldGen.InWorld(x + width - 1, y + height - 1, 1))
					return CommandResult.Fail("that rectangle is outside the world");
				var ops = new List<EditOp>();
				for (int j = y; j < y + height; j++) {
					for (int i = x; i < x + width; i++) {
						GameTile t = Tiles.At(i, j);
						bool solid = t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
						if (!solid)
							ops.Add(new EditOp(i, j, OpKind.PlaceLiquid, liquid));
					}
				}
				if (ops.Count == 0)
					return CommandResult.Fail("every tile in that rectangle is a solid block; dig the basin first (clear_area)");
				return EditEngine.Apply($"place_liquid {width}x{height} ({WorldQuery.LiquidName(liquid).ToLowerInvariant()})", ops);
			});
		}

		// place_walls: {"x", "y", "width", "height", "wall": "Wood Wall", "paint": "white"}
		public static CommandResult PlaceWalls(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			int width = args.Int("width", 1, EditEngine.MaxWidth);
			int height = args.Int("height", 1, EditEngine.MaxHeight);
			JsonNode wall = args.Raw("wall");
			JsonNode paintNode = args.Raw("paint");
			if (args.Failed)
				return CommandResult.Fail(args.Error);

			return CommandRouter.OnMain(() => {
				if (!Names.TryResolveWall(wall, out int type, out string error))
					return CommandResult.Fail(error);
				int paint = -1;
				if (paintNode != null && !Names.TryResolvePaint(paintNode, out paint, out error))
					return CommandResult.Fail(error);
				var ops = new List<EditOp>(width * height);
				for (int j = y; j < y + height; j++) {
					for (int i = x; i < x + width; i++)
						ops.Add(new EditOp(i, j, OpKind.SetWall, type, Paint: paint));
				}
				return EditEngine.Apply($"place_walls {width}x{height} {WorldQuery.WallName(type)}", ops);
			});
		}

		// paint_area: {"x", "y", "width", "height", "paint": "red", "blocks": true, "walls": false}
		// Paints whatever blocks/walls are already there. "none" removes paint.
		public static CommandResult PaintArea(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			int width = args.Int("width", 1, EditEngine.MaxWidth);
			int height = args.Int("height", 1, EditEngine.MaxHeight);
			JsonNode paintNode = args.Raw("paint");
			bool blocks = args.Bool("blocks", true);
			bool walls = args.Bool("walls", false);
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (!blocks && !walls)
				return CommandResult.Fail("nothing to paint: set blocks and/or walls to true");

			return CommandRouter.OnMain(() => {
				if (!Names.TryResolvePaint(paintNode, out int paint, out string error))
					return CommandResult.Fail(error);
				var ops = new List<EditOp>();
				for (int j = y; j < y + height; j++) {
					for (int i = x; i < x + width; i++) {
						if (!WorldGen.InWorld(i, j))
							continue;
						GameTile t = Tiles.At(i, j);
						if (blocks && t.HasTile)
							ops.Add(new EditOp(i, j, OpKind.ModifyBlock, Paint: paint));
						if (walls && t.WallType != WallID.None)
							ops.Add(new EditOp(i, j, OpKind.PaintWall, Paint: paint));
					}
				}
				if (ops.Count == 0)
					return CommandResult.Fail("there are no blocks or walls in that area to paint");
				return EditEngine.Apply($"paint_area {width}x{height} {Names.PaintName(paint)}", ops);
			});
		}

		// place_blueprint: {"x", "y" (top-left), "legend": {"#": {"block": "Gray Brick"}, "w": {"wall": "Wood Wall"}},
		//                   "tiles": ["rows", ...], "walls": ["rows", ...]}
		// In every layer '.' (or a space) means "leave as is" and '_' means "make empty".
		// The mod handles order: removals first, then blocks from the bottom up, then walls.
		public static CommandResult PlaceBlueprint(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			JsonNode legendNode = args.Raw("legend");
			JsonNode tilesNode = args.Raw("tiles");
			JsonNode wallsNode = args.Raw("walls");
			JsonNode objectsNode = args.Raw("objects");
			JsonNode wiresNode = args.Raw("wires");
			JsonNode actuatorsNode = args.Raw("actuators");
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (tilesNode == null && wallsNode == null && objectsNode == null && wiresNode == null && actuatorsNode == null)
				return CommandResult.Fail("give at least one layer: \"tiles\", \"walls\", \"objects\", \"wires\" and/or \"actuators\"");
			if (legendNode is not JsonObject legend)
				return CommandResult.Fail("\"legend\" must be an object mapping single characters to {\"block\": ...}, {\"wall\": ...} or {\"object\": ...}");

			return CommandRouter.OnMain(() => {
				// Legend
				var entries = new Dictionary<char, EditOp>();
				var wireSets = new Dictionary<char, int>();   // legend entries like {"wires": ["red", "blue"]}
				foreach (var kv in legend) {
					string where = $"legend '{kv.Key}'";
					if (kv.Key.Length != 1)
						return CommandResult.Fail($"{where}: legend keys must be single characters");
					char ch = kv.Key[0];
					if (ch is '.' or '_' or ' ')
						return CommandResult.Fail($"{where}: '.', '_' and space are built in ('.' and space = leave as is, '_' = make empty)");
					if (kv.Value is not JsonObject entryObject)
						return CommandResult.Fail($"{where}: must be an object like {{\"block\": \"Gray Brick\"}}");

					var entry = new Args(entryObject);
					if (entry.Raw("wires") is JsonNode wireColors) {
						if (!Wires.TryParse(wireColors, out int wireMask, out string wireError))
							return CommandResult.Fail($"{where}: {wireError}");
						wireSets[ch] = wireMask;
						continue;
					}
					JsonNode block = entry.Raw("block");
					JsonNode wall = entry.Raw("wall");
					JsonNode obj = entry.Raw("object") ?? entry.Raw("furniture");
					JsonNode paintNode = entry.Raw("paint");
					JsonNode slopeNode = entry.Raw("slope");
					int given = (block != null ? 1 : 0) + (wall != null ? 1 : 0) + (obj != null ? 1 : 0);
					if (given != 1)
						return CommandResult.Fail($"{where}: give exactly one of \"block\", \"wall\" or \"object\"");

					if (obj != null) {
						if (!TryFurnitureOp(obj, entry.Raw("facing"), out EditOp furniture, out string objError))
							return CommandResult.Fail($"{where}: {objError}");
						entries[ch] = furniture;
						continue;
					}

					int paint = -1;
					if (paintNode != null && !Names.TryResolvePaint(paintNode, out paint, out string paintError))
						return CommandResult.Fail($"{where}: {paintError}");
					if (!Shapes.TryParse(slopeNode, out Shape shape, out string shapeError))
						return CommandResult.Fail($"{where}: {shapeError}");

					if (block != null) {
						if (!Names.TryResolveBlock(block, out int type, out int style, out string error))
							return CommandResult.Fail($"{where}: {error}");
						string notAllowed = Shapes.CheckAllowed(type, shape);
						if (notAllowed != null)
							return CommandResult.Fail($"{where}: {notAllowed}");
						entries[ch] = new EditOp(0, 0, OpKind.PlaceBlock, type, style, paint, shape);
					}
					else {
						if (shape != Shape.Keep)
							return CommandResult.Fail($"{where}: walls can't be sloped");
						if (!Names.TryResolveWall(wall, out int type, out string error))
							return CommandResult.Fail($"{where}: {error}");
						entries[ch] = new EditOp(0, 0, OpKind.SetWall, type, Paint: paint);
					}
				}

				// Layers
				var removals = new List<EditOp>();
				var blocks = new List<EditOp>();
				var walls = new List<EditOp>();
				var objects = new List<EditOp>();
				int width = 0, height = 0;

				// Objects layer: each character marks a piece of furniture's bottom-left tile.
				if (objectsNode != null) {
					if (!TryGetRows(objectsNode, out List<string> objectRows))
						return CommandResult.Fail("\"objects\" must be a list of text rows (or one text block with a row per line)");
					height = System.Math.Max(height, objectRows.Count);
					for (int r = 0; r < objectRows.Count; r++) {
						string row = objectRows[r];
						width = System.Math.Max(width, row.Length);
						for (int c = 0; c < row.Length; c++) {
							char ch = row[c];
							if (ch is '.' or ' ' or '_')
								continue;
							if (!entries.TryGetValue(ch, out EditOp e))
								return CommandResult.Fail($"objects row {r + 1}, column {c + 1}: '{ch}' isn't in the legend");
							if (e.Kind != OpKind.PlaceObject)
								return CommandResult.Fail($"objects row {r + 1}, column {c + 1}: '{ch}' is a {(e.Kind == OpKind.SetWall ? "wall" : "block")}; only objects go in the objects layer");
							objects.Add(e with { X = x + c, Y = y + r });
						}
					}
				}

				foreach ((string layer, JsonNode node, bool isWalls) in new[] { ("tiles", tilesNode, false), ("walls", wallsNode, true) }) {
					if (node == null)
						continue;
					if (!TryGetRows(node, out List<string> rows))
						return CommandResult.Fail($"\"{layer}\" must be a list of text rows (or one text block with a row per line)");
					if (rows.Count > EditEngine.MaxHeight || rows.Any(r => r.Length > EditEngine.MaxWidth))
						return CommandResult.Fail($"\"{layer}\" is bigger than {EditEngine.MaxWidth} x {EditEngine.MaxHeight}");
					height = System.Math.Max(height, rows.Count);
					width = System.Math.Max(width, rows.Count == 0 ? 0 : rows.Max(r => r.Length));

					for (int r = 0; r < rows.Count; r++) {
						string row = rows[r];
						for (int c = 0; c < row.Length; c++) {
							char ch = row[c];
							if (ch is '.' or ' ')
								continue;
							int tx = x + c, ty = y + r;
							if (ch == '_') {
								removals.Add(new EditOp(tx, ty, isWalls ? OpKind.RemoveWall : OpKind.RemoveBlock));
								continue;
							}
							if (!entries.TryGetValue(ch, out EditOp e))
								return CommandResult.Fail($"{layer} row {r + 1}, column {c + 1}: '{ch}' isn't in the legend");
							if (e.Kind == OpKind.PlaceObject)
								return CommandResult.Fail($"{layer} row {r + 1}, column {c + 1}: '{ch}' is furniture; put it in the objects layer (at its bottom-left tile)");
							bool entryIsWall = e.Kind == OpKind.SetWall;
							if (entryIsWall != isWalls)
								return CommandResult.Fail($"{layer} row {r + 1}, column {c + 1}: '{ch}' is a {(entryIsWall ? "wall" : "block")}; put it in the {(entryIsWall ? "walls" : "tiles")} layer");
							(isWalls ? walls : blocks).Add(e with { X = tx, Y = ty });
						}
					}
				}

				// Wires layer: a colour character per tile (see Wires.Key) or a legend wire entry;
				// '_' removes all wire there. Actuators layer: any character adds one, '_' removes one.
				var wiring = new List<EditOp>();
				foreach ((string layer, JsonNode node) in new[] { ("wires", wiresNode), ("actuators", actuatorsNode) }) {
					if (node == null)
						continue;
					if (!TryGetRows(node, out List<string> rows))
						return CommandResult.Fail($"\"{layer}\" must be a list of text rows (or one text block with a row per line)");
					height = System.Math.Max(height, rows.Count);
					width = System.Math.Max(width, rows.Count == 0 ? 0 : rows.Max(r => r.Length));
					for (int r = 0; r < rows.Count; r++) {
						for (int c = 0; c < rows[r].Length; c++) {
							char ch = rows[r][c];
							if (ch is '.' or ' ')
								continue;
							int tx = x + c, ty = y + r;
							if (layer == "actuators") {
								wiring.Add(new EditOp(tx, ty, ch == '_' ? OpKind.RemoveActuator : OpKind.AddActuator));
								continue;
							}
							if (ch == '_') {
								wiring.Add(new EditOp(tx, ty, OpKind.RemoveWire, Wires.Red | Wires.Blue | Wires.Green | Wires.Yellow));
								continue;
							}
							if (!wireSets.TryGetValue(ch, out int mask) && !Wires.TryMaskOfChar(ch, out mask))
								return CommandResult.Fail($"wires row {r + 1}, column {c + 1}: '{ch}' isn't a wire character ({Wires.Key}) or a legend entry like {{\"wires\": [\"red\", \"blue\"]}}");
							wiring.Add(new EditOp(tx, ty, OpKind.AddWire, mask));
						}
					}
				}

				// Removals, then blocks bottom-up (so things that need support get it first), then
				// walls, then furniture (which needs the floor and walls), torches last, then wiring.
				List<EditOp> ordered = removals
					.Concat(blocks.OrderByDescending(o => o.Y).ThenBy(o => o.X))
					.Concat(walls)
					.Concat(OrderObjects(objects))
					.Concat(wiring)
					.ToList();
				if (ordered.Count == 0)
					return CommandResult.Fail("the blueprint doesn't change anything (it's all '.')");

				return EditEngine.Apply($"place_blueprint {width}x{height} at ({x}, {y})", ordered);
			});
		}

		// set_wires: {"wires": [{"color": "red" | ["red","blue"], "path": [{"x","y"}, ...] or [[x,y], ...], "remove": false}],
		//             "actuators": [{"x","y","remove": false}]}
		// Each path runs in straight horizontal or vertical lines from point to point; one point is
		// a single tile. Wire goes on any tile (empty, block, wall, furniture); actuators go on blocks.
		public static CommandResult SetWires(Args args)
		{
			JsonArray wires = args.List("wires", required: false);
			JsonArray actuators = args.List("actuators", required: false);
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if ((wires?.Count ?? 0) + (actuators?.Count ?? 0) == 0)
				return CommandResult.Fail("give \"wires\" and/or \"actuators\"");

			var ops = new List<EditOp>();
			for (int n = 0; n < (wires?.Count ?? 0); n++) {
				var w = new Args(wires[n] as JsonObject);
				JsonNode color = w.Raw("color") ?? w.Raw("colors");
				JsonArray path = w.List("path");
				bool remove = w.Bool("remove", false);
				if (w.Failed)
					return CommandResult.Fail($"wire #{n + 1}: {w.Error}");
				if (!Wires.TryParse(color, out int mask, out string colorError))
					return CommandResult.Fail($"wire #{n + 1}: {colorError}");
				if (!TryPath(path, out List<(int x, int y)> tiles, out string pathError))
					return CommandResult.Fail($"wire #{n + 1}: {pathError}");
				foreach ((int x, int y) in tiles)
					ops.Add(new EditOp(x, y, remove ? OpKind.RemoveWire : OpKind.AddWire, mask));
			}
			for (int n = 0; n < (actuators?.Count ?? 0); n++) {
				var a = new Args(actuators[n] as JsonObject);
				int x = a.Int("x");
				int y = a.Int("y");
				bool remove = a.Bool("remove", false);
				if (a.Failed)
					return CommandResult.Fail($"actuator #{n + 1}: {a.Error}");
				ops.Add(new EditOp(x, y, remove ? OpKind.RemoveActuator : OpKind.AddActuator));
			}
			if (ops.Count > EditEngine.MaxOps)
				return CommandResult.Fail($"too many tiles in one call ({ops.Count}; limit {EditEngine.MaxOps})");
			return CommandRouter.OnMain(() => EditEngine.Apply($"set_wires ({ops.Count} changes)", ops));
		}

		// Points joined by straight horizontal or vertical runs, as the tiles they cover.
		private static bool TryPath(JsonArray path, out List<(int x, int y)> tiles, out string error)
		{
			tiles = new List<(int, int)>();
			error = null;
			var points = new List<(int x, int y)>();
			foreach (JsonNode p in path) {
				if (p is JsonArray pair && pair.Count == 2 && pair[0] is JsonValue px && px.TryGetValue(out int ax) && pair[1] is JsonValue py && py.TryGetValue(out int ay)) {
					points.Add((ax, ay));
				}
				else if (p is JsonObject o) {
					var pa = new Args(o);
					int x = pa.Int("x"), y = pa.Int("y");
					if (pa.Failed) {
						error = $"path point #{points.Count + 1}: {pa.Error}";
						return false;
					}
					points.Add((x, y));
				}
				else {
					error = $"path point #{points.Count + 1} must be {{\"x\", \"y\"}} or [x, y]";
					return false;
				}
			}
			if (points.Count == 0) {
				error = "\"path\" is empty";
				return false;
			}
			tiles.Add(points[0]);
			for (int i = 1; i < points.Count; i++) {
				(int x0, int y0) = points[i - 1];
				(int x1, int y1) = points[i];
				if (x0 != x1 && y0 != y1) {
					error = $"from ({x0}, {y0}) to ({x1}, {y1}) isn't a straight line; wire runs go horizontally or vertically, so add a corner point like ({x1}, {y0})";
					return false;
				}
				int dx = System.Math.Sign(x1 - x0), dy = System.Math.Sign(y1 - y0);
				for (int x = x0 + dx, y = y0 + dy; ; x += dx, y += dy) {
					tiles.Add((x, y));
					if (x == x1 && y == y1)
						break;
				}
			}
			tiles = tiles.Distinct().ToList();
			return true;
		}

		// place_furniture: {"items": [{"x", "y" (bottom-left tile), "item": "Wooden Chair", "facing": "right"}]}
		public static CommandResult PlaceFurniture(Args args)
		{
			JsonArray items = args.List("items");
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (items.Count > 500)
				return CommandResult.Fail($"too many items in one call ({items.Count}; limit 500)");

			return CommandRouter.OnMain(() => {
				var ops = new List<EditOp>(items.Count);
				for (int n = 0; n < items.Count; n++) {
					var a = new Args(items[n] as JsonObject);
					int x = a.Int("x");
					int y = a.Int("y");
					JsonNode item = a.Raw("item");
					JsonNode facing = a.Raw("facing");
					if (a.Failed)
						return CommandResult.Fail($"item #{n + 1}: {a.Error}");
					if (!TryFurnitureOp(item, facing, out EditOp op, out string error))
						return CommandResult.Fail($"item #{n + 1}: {error}");
					ops.Add(op with { X = x, Y = y });
				}
				return EditEngine.Apply($"place_furniture ({ops.Count} items)", OrderObjects(ops).ToList());
			});
		}

		// Resolves a furniture name and facing into a PlaceObject op (position filled in later).
		private static bool TryFurnitureOp(JsonNode item, JsonNode facing, out EditOp op, out string error)
		{
			op = default;
			if (!Names.TryResolveFurniture(item, out int type, out int style, out error))
				return false;
			error = Furniture.RefuseReason(type);
			if (error != null)
				return false;

			int dir = 1;
			if (facing != null) {
				string f = facing is JsonValue v && v.TryGetValue(out string s) ? s.Trim().ToLowerInvariant() : null;
				if (f is not ("left" or "right")) {
					error = "\"facing\" must be \"left\" or \"right\"";
					return false;
				}
				dir = f == "left" ? -1 : 1;
			}
			op = new EditOp(0, 0, OpKind.PlaceObject, type, style, Dir: dir);
			return true;
		}

		// Things standing on the floor first (bottom-up), then torches and other things that can
		// hang on walls, so they have something to attach to.
		private static IEnumerable<EditOp> OrderObjects(IEnumerable<EditOp> objects) =>
			objects.OrderBy(o => o.Type == TileID.Torches || (Furniture.Data(o.Type, o.Style)?.AnchorWall ?? false) ? 1 : 0)
				.ThenByDescending(o => o.Y)
				.ThenBy(o => o.X);

		public static CommandResult UndoLast() => CommandRouter.OnMain(EditEngine.UndoLast);

		private static bool TryGetRows(JsonNode node, out List<string> rows)
		{
			rows = new List<string>();
			if (node is JsonValue v && v.TryGetValue(out string block)) {
				rows.AddRange(block.Replace("\r", "").Split('\n'));
				return true;
			}
			if (node is not JsonArray array)
				return false;
			foreach (JsonNode item in array) {
				if (item is not JsonValue rv || !rv.TryGetValue(out string row))
					return false;
				rows.Add(row);
			}
			return true;
		}

		private static IEnumerable<string> Which(bool blocks, bool walls, bool liquids)
		{
			if (blocks) yield return "blocks";
			if (walls) yield return "walls";
			if (liquids) yield return "liquids";
		}
	}
}
