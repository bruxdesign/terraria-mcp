using System.Collections.Generic;
using System.Text.Json.Nodes;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Building
{
	// Parses the building commands and hands them to EditEngine.
	internal static class BuildCommands
	{
		// set_tiles: {"changes": [{"x": 10, "y": 20, "block": "GrayBrick"}, {"x": 11, "y": 20, "remove": true}]}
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
					if (change.Failed)
						return CommandResult.Fail($"change #{n + 1}: {change.Error}");

					if (remove) {
						ops.Add(new EditOp(x, y, OpKind.RemoveBlock));
						continue;
					}
					if (block is null)
						return CommandResult.Fail($"change #{n + 1}: give \"block\" (a name or ID), or \"remove\": true");
					if (!Names.TryResolveBlock(block, out int type, out string error))
						return CommandResult.Fail($"change #{n + 1}: {error}");
					ops.Add(new EditOp(x, y, OpKind.PlaceBlock, type));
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

		// place_walls: {"x", "y", "width", "height", "wall": "Wood"}
		public static CommandResult PlaceWalls(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			int width = args.Int("width", 1, EditEngine.MaxWidth);
			int height = args.Int("height", 1, EditEngine.MaxHeight);
			JsonNode wall = args.Raw("wall");
			if (args.Failed)
				return CommandResult.Fail(args.Error);

			return CommandRouter.OnMain(() => {
				if (!Names.TryResolveWall(wall, out int type, out string error))
					return CommandResult.Fail(error);
				var ops = new List<EditOp>(width * height);
				for (int j = y; j < y + height; j++) {
					for (int i = x; i < x + width; i++)
						ops.Add(new EditOp(i, j, OpKind.SetWall, type));
				}
				return EditEngine.Apply($"place_walls {width}x{height} {WorldQuery.WallName(type)}", ops);
			});
		}

		public static CommandResult UndoLast() => CommandRouter.OnMain(EditEngine.UndoLast);

		private static IEnumerable<string> Which(bool blocks, bool walls, bool liquids)
		{
			if (blocks) yield return "blocks";
			if (walls) yield return "walls";
			if (liquids) yield return "liquids";
		}
	}
}
