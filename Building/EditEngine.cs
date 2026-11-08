using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Building
{
	internal enum OpKind { PlaceBlock, RemoveBlock, SetWall, RemoveWall, RemoveLiquid }

	internal readonly record struct EditOp(int X, int Y, OpKind Kind, int Type = 0)
	{
		public bool TouchesBlock => Kind is OpKind.PlaceBlock or OpKind.RemoveBlock;
	}

	// Applies a list of edits as one build: safety checks first (all or nothing), then an
	// undo snapshot, then the edits, then cleanup of any items knocked loose.
	// Everything here runs on the game's main thread.
	internal static class EditEngine
	{
		public const int MaxWidth = 200, MaxHeight = 150, MaxOps = 40000;
		private const int SnapshotMargin = 4;   // extra tiles saved around a build, for knock-on effects
		private const int WorldEdge = 42;        // Terraria's unreachable border is about 41 tiles
		private const int MaxReported = 8;

		public static CommandResult Apply(string label, List<EditOp> ops)
		{
			if (Main.gameMenu)
				return CommandResult.Fail(WorldQuery.NotInWorld);
			if (ops.Count == 0)
				return CommandResult.Fail("nothing to do");
			if (ops.Count > MaxOps)
				return CommandResult.Fail($"too many changes in one call ({ops.Count}; limit {MaxOps})");

			int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
			foreach (EditOp op in ops) {
				minX = Math.Min(minX, op.X);
				minY = Math.Min(minY, op.Y);
				maxX = Math.Max(maxX, op.X);
				maxY = Math.Max(maxY, op.Y);
			}
			var bounds = new TileRect(minX, minY, maxX, maxY);

			if (bounds.Left < WorldEdge || bounds.Top < WorldEdge || bounds.Right >= Main.maxTilesX - WorldEdge || bounds.Bottom >= Main.maxTilesY - WorldEdge)
				return CommandResult.Fail($"refused, nothing changed: the build reaches the edge of the world (keep x between {WorldEdge} and {Main.maxTilesX - WorldEdge - 1}, y between {WorldEdge} and {Main.maxTilesY - WorldEdge - 1})");
			if (bounds.Width > MaxWidth || bounds.Height > MaxHeight)
				return CommandResult.Fail($"refused, nothing changed: the build is {bounds.Width} x {bounds.Height} tiles; the limit is {MaxWidth} x {MaxHeight} per call");

			string problem = SafetyCheck(ops, bounds);
			if (problem != null)
				return CommandResult.Fail(problem);

			TileRect region = Expand(bounds, SnapshotMargin);
			Snapshot snapshot = Snapshot.Take(region, label);
			ItemSweep sweep = ItemSweep.Begin();

			int changed = 0, unchanged = 0;
			var failures = new JsonArray();
			int failed = 0;

			foreach (EditOp op in ops) {
				switch (Run(op)) {
					case Outcome.Changed:
						changed++;
						break;
					case Outcome.Unchanged:
						unchanged++;
						break;
					default:
						failed++;
						if (failures.Count < MaxReported)
							failures.Add(new JsonObject { ["x"] = op.X, ["y"] = op.Y, ["what"] = op.Kind.ToString() });
						break;
				}
			}

			int itemsRemoved = sweep.End(region);

			var result = new JsonObject {
				["changed"] = changed,
				["already_that_way"] = unchanged,
				["failed"] = failed,
				["failures"] = failures.Count > 0 ? failures : null,
				["area"] = bounds.ToAreaJson(),
				["loose_items_removed"] = itemsRemoved,
			};

			if (changed == 0) {
				result["undo_id"] = null;
				result["note"] = "nothing changed, so no undo step was saved";
			}
			else {
				result["undo_id"] = UndoStack.Push(snapshot);
				result["note"] = "undo_last (or /mcp undo in game chat) reverses this whole call";
			}
			return CommandResult.Success(result);
		}

		// Returns null if the edits are safe, or a description of what's in the way.
		private static string SafetyCheck(List<EditOp> ops, TileRect bounds)
		{
			Dictionary<long, string> guarded = Protection.Scan(Expand(bounds, 1));
			TileRect body = TileRect.OfPlayer(Main.LocalPlayer);
			var problems = new List<string>();
			var seen = new HashSet<long>();

			void Report(int x, int y, string message)
			{
				if (problems.Count < MaxReported && seen.Add(Protection.Key(x, y)))
					problems.Add(message);
			}

			foreach (EditOp op in ops) {
				if (guarded.TryGetValue(Protection.Key(op.X, op.Y), out string what))
					Report(op.X, op.Y, $"({op.X}, {op.Y}) is part of a {what}");

				if (op.TouchesBlock) {
					// Removing or replacing the block under a protected object would break it.
					if (guarded.TryGetValue(Protection.Key(op.X, op.Y - 1), out string above))
						Report(op.X, op.Y, $"({op.X}, {op.Y}) holds up a {above} at ({op.X}, {op.Y - 1})");
					// Signs can hang from any side.
					foreach ((int dx, int dy) in new[] { (-1, 0), (1, 0), (0, 1) }) {
						Tile n = Main.tile[op.X + dx, op.Y + dy];
						if (n.HasTile && Main.tileSign[n.TileType])
							Report(op.X, op.Y, $"({op.X}, {op.Y}) holds a sign at ({op.X + dx}, {op.Y + dy})");
					}
				}

				if (op.Kind == OpKind.PlaceBlock && body.Contains(op.X, op.Y) && Main.tileSolid[op.Type] && !Main.tileSolidTop[op.Type])
					Report(op.X, op.Y, $"({op.X}, {op.Y}) is inside the player (body covers x {body.Left}-{body.Right}, y {body.Top}-{body.Bottom})");

				if (problems.Count >= MaxReported)
					break;
			}

			if (problems.Count == 0)
				return null;
			return "refused, nothing changed. In the way: " + string.Join("; ", problems) +
				". Move the build, or leave those tiles out.";
		}

		private enum Outcome { Changed, Unchanged, Failed }

		private static Outcome Run(EditOp op)
		{
			Tile t = Main.tile[op.X, op.Y];
			switch (op.Kind) {
				case OpKind.PlaceBlock: {
					if (t.HasTile && t.TileType == op.Type && !t.IsActuated && !t.IsHalfBlock && t.Slope == SlopeType.Solid)
						return Outcome.Unchanged;
					if (t.HasTile) {
						WorldGen.KillTile(op.X, op.Y, fail: false, effectOnly: false, noItem: true);
						if (t.HasTile)
							return Outcome.Failed;
					}
					bool placed = WorldGen.PlaceTile(op.X, op.Y, op.Type, mute: true, forced: true);
					return placed && t.HasTile && t.TileType == op.Type ? Outcome.Changed : Outcome.Failed;
				}

				case OpKind.RemoveBlock:
					if (!t.HasTile)
						return Outcome.Unchanged;
					WorldGen.KillTile(op.X, op.Y, fail: false, effectOnly: false, noItem: true);
					return t.HasTile ? Outcome.Failed : Outcome.Changed;

				case OpKind.SetWall:
					if (t.WallType == op.Type)
						return Outcome.Unchanged;
					t.WallType = (ushort)op.Type;
					WorldGen.SquareWallFrame(op.X, op.Y, true);
					return Outcome.Changed;

				case OpKind.RemoveWall:
					if (t.WallType == WallID.None)
						return Outcome.Unchanged;
					t.WallType = WallID.None;
					WorldGen.SquareWallFrame(op.X, op.Y, true);
					return Outcome.Changed;

				case OpKind.RemoveLiquid:
					if (t.LiquidAmount == 0)
						return Outcome.Unchanged;
					t.LiquidAmount = 0;
					WorldGen.SquareTileFrame(op.X, op.Y, true);
					return Outcome.Changed;

				default:
					return Outcome.Failed;
			}
		}

		// Undoes the most recent build. Main thread.
		public static CommandResult UndoLast()
		{
			if (Main.gameMenu)
				return CommandResult.Fail(WorldQuery.NotInWorld);
			Snapshot s = UndoStack.Latest;
			if (s == null)
				return CommandResult.Fail("nothing to undo (undo history covers builds since you entered this world)");

			// Protected objects added or removed since the build: restoring would destroy or corrupt them.
			Dictionary<long, string> now = Protection.Scan(s.Area);
			foreach (var kv in now) {
				if (!s.ProtectedAtTime.ContainsKey(kv.Key))
					return CommandResult.Fail($"a {kv.Value} was placed at ({(int)(kv.Key >> 32)}, {(int)kv.Key}) after that build; undoing would destroy it. Move it first.");
			}
			foreach (var kv in s.ProtectedAtTime) {
				if (!now.ContainsKey(kv.Key))
					return CommandResult.Fail($"the {kv.Value} at ({(int)(kv.Key >> 32)}, {(int)kv.Key}) was removed after that build; undoing would bring back a broken copy. Undo isn't safe here.");
			}

			// Only a problem where a solid block would appear in open space the player is in;
			// a block that's there now and was there before doesn't move.
			TileRect body = TileRect.OfPlayer(Main.LocalPlayer);
			for (int y = body.Top; y <= body.Bottom; y++) {
				for (int x = body.Left; x <= body.Right; x++) {
					if (s.WasSolidAt(x, y) && !IsSolid(Main.tile[x, y]))
						return CommandResult.Fail($"you're standing where blocks would come back (around {x}, {y}); step out of the build area and try again.");
				}
			}

			ItemSweep sweep = ItemSweep.Begin();
			s.Restore();
			int itemsRemoved = sweep.End(s.Area);
			UndoStack.Pop();

			return CommandResult.Success(new JsonObject {
				["undone"] = s.Label,
				["undo_id"] = s.Id,
				["area_restored"] = s.Area.ToAreaJson(),
				["loose_items_removed"] = itemsRemoved,
				["undo_steps_left"] = UndoStack.Count,
			});
		}

		private static bool IsSolid(Tile t) =>
			t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];

		private static TileRect Expand(TileRect r, int by)
		{
			TileRect.TryClipToWorld(r.Left - by, r.Top - by, r.Width + 2 * by, r.Height + 2 * by, out TileRect expanded);
			return expanded;
		}
	}
}
