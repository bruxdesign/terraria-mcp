using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using Terraria.ObjectData;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.World;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Building
{
	internal enum OpKind { PlaceBlock, RemoveBlock, ModifyBlock, SetWall, RemoveWall, PaintWall, RemoveLiquid, PlaceObject, PlaceLiquid,
		AddWire, RemoveWire, AddActuator, RemoveActuator }

	// One change to one tile (or, for PlaceObject, one piece of furniture whose bottom-left tile is X, Y).
	//   Paint: -1 = leave as is (PlaceBlock/SetWall then mean "unpainted"), 0 = remove paint, 1+ = a paint.
	//   Shape: Keep = leave as is (PlaceBlock then means "full").
	//   Style: which variant, e.g. which wood a platform or chair is made of.
	//   Dir:   which way furniture faces: -1 left, 1 right.
	//   Type:  the block, wall or furniture tile; for PlaceLiquid, the LiquidID; for AddWire and
	//          RemoveWire, the wire colours as a Wires mask.
	internal readonly record struct EditOp(int X, int Y, OpKind Kind, int Type = 0, int Style = 0, int Paint = -1, Shape Shape = Shape.Keep, int Dir = 1)
	{
		public bool TouchesBlock => Kind is OpKind.PlaceBlock or OpKind.RemoveBlock;

		public TileRect Footprint => Kind == OpKind.PlaceObject
			? Furniture.Footprint(X, Y, Type, Style)
			: new TileRect(X, Y, X, Y);
	}

	// Applies a list of edits as one build: safety checks first (all or nothing), then an
	// undo snapshot, then the edits, then cleanup of any items knocked loose.
	// Everything here runs on the game's main thread.
	internal static class EditEngine
	{
		public const int MaxWidth = 200, MaxHeight = 150, MaxOps = 40000;
		public const int RequestBudget = 60000;  // tiles one /mcp request may change in total
		private const int SnapshotMargin = 4;   // extra tiles saved around a build, for knock-on effects
		private const int WorldEdge = 42;        // Terraria's unreachable border is about 41 tiles
		private const int MaxReported = 8;

		public static CommandResult Apply(string label, List<EditOp> ops)
		{
			if (!Host.InWorld)
				return CommandResult.Fail(WorldQuery.NotInWorld);
			if (ops.Count == 0)
				return CommandResult.Fail("nothing to do");
			if (ops.Count > MaxOps)
				return CommandResult.Fail($"too many changes in one call ({ops.Count}; limit {MaxOps})");

			int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
			foreach (EditOp op in ops) {
				TileRect fp = op.Footprint;
				minX = Math.Min(minX, fp.Left);
				minY = Math.Min(minY, fp.Top);
				maxX = Math.Max(maxX, fp.Right);
				maxY = Math.Max(maxY, fp.Bottom);
			}
			var bounds = new TileRect(minX, minY, maxX, maxY);

			if (bounds.Left < WorldEdge || bounds.Top < WorldEdge || bounds.Right >= Main.maxTilesX - WorldEdge || bounds.Bottom >= Main.maxTilesY - WorldEdge)
				return CommandResult.Fail($"refused, nothing changed: the build reaches the edge of the world (keep x between {WorldEdge} and {Main.maxTilesX - WorldEdge - 1}, y between {WorldEdge} and {Main.maxTilesY - WorldEdge - 1})");
			if (bounds.Width > MaxWidth || bounds.Height > MaxHeight)
				return CommandResult.Fail($"refused, nothing changed: the build is {bounds.Width} x {bounds.Height} tiles; the limit is {MaxWidth} x {MaxHeight} per call");
			int group = UndoStack.CurrentGroup;
			if (group != 0 && UndoStack.ChangedInGroup(group) >= RequestBudget)
				return CommandResult.Fail($"refused, nothing changed: this request has already changed {UndoStack.ChangedInGroup(group):N0} tiles, " +
					$"the limit for one /mcp request ({RequestBudget:N0}). Stop building and tell the player what's done; they can ask for more in a new request.");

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
				switch (Run(op, out string why)) {
					case Outcome.Changed:
						changed++;
						break;
					case Outcome.Unchanged:
						unchanged++;
						break;
					default:
						failed++;
						if (failures.Count < MaxReported)
							failures.Add(new JsonObject { ["x"] = op.X, ["y"] = op.Y, ["what"] = op.Kind.ToString(), ["why"] = why });
						break;
				}
			}

			int itemsRemoved = sweep.End(region);
			if (changed > 0)
				Host.SyncArea(region);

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
				result["undo_id"] = UndoStack.Push(snapshot, changed);
				result["note"] = "undo_last (or /mcp undo in game chat) reverses this whole call";
			}
			return CommandResult.Success(result);
		}

		// Returns null if the edits are safe, or a description of what's in the way.
		private static string SafetyCheck(List<EditOp> ops, TileRect bounds)
		{
			Dictionary<long, string> guarded = Protection.Scan(Expand(bounds, 1));
			List<(TileRect Body, string Who)> bodies = TileRect.OfEveryone();
			var problems = new List<string>();
			var seen = new HashSet<long>();

			void Report(int x, int y, string message)
			{
				if (problems.Count < MaxReported && seen.Add(Protection.Key(x, y)))
					problems.Add(message);
			}

			foreach (EditOp op in ops) {
				// Painting and wiring can't break anything, so they're allowed on protected objects too.
				bool harmless = op.Kind is OpKind.PaintWall or OpKind.AddWire or OpKind.RemoveWire
					|| (op.Kind == OpKind.ModifyBlock && op.Shape == Shape.Keep);
				if (!harmless && guarded.TryGetValue(Protection.Key(op.X, op.Y), out string what))
					Report(op.X, op.Y, $"({op.X}, {op.Y}) is part of a {what}");

				// An actuator can switch its block off, so it follows the same rules as changing the
				// block: not under a protected object, not holding a sign.
				if (op.TouchesBlock || op.Kind == OpKind.AddActuator) {
					// Removing or replacing the block under a protected object would break it.
					if (guarded.TryGetValue(Protection.Key(op.X, op.Y - 1), out string above))
						Report(op.X, op.Y, $"({op.X}, {op.Y}) holds up a {above} at ({op.X}, {op.Y - 1})");
					// Signs can hang from any side.
					foreach ((int dx, int dy) in new[] { (-1, 0), (1, 0), (0, 1) }) {
						GameTile n = Tiles.At(op.X + dx, op.Y + dy);
						if (n.HasTile && Main.tileSign[n.TileType])
							Report(op.X, op.Y, $"({op.X}, {op.Y}) holds a sign at ({op.X + dx}, {op.Y + dy})");
					}
				}

				if (op.Kind == OpKind.PlaceBlock && Main.tileSolid[op.Type] && !Main.tileSolidTop[op.Type]) {
					foreach ((TileRect body, string who) in bodies) {
						if (body.Contains(op.X, op.Y))
							Report(op.X, op.Y, $"({op.X}, {op.Y}) is inside {who} (body covers x {body.Left}-{body.Right}, y {body.Top}-{body.Bottom})");
					}
				}

				if (op.Kind == OpKind.PlaceObject) {
					TileRect fp = op.Footprint;
					for (int y = fp.Top; y <= fp.Bottom; y++) {
						for (int x = fp.Left; x <= fp.Right; x++) {
							if (guarded.TryGetValue(Protection.Key(x, y), out string inTheWay))
								Report(x, y, $"({x}, {y}) is part of a {inTheWay}");
						}
					}
					// Closed doors and similar furniture are solid.
					foreach ((TileRect body, string who) in bodies) {
						if (Main.tileSolid[op.Type] && fp.Intersects(body))
							Report(op.X, op.Y, $"the {WorldQuery.TileName(op.Type)} at ({op.X}, {op.Y}) would be inside {who}");
					}
				}

				if (problems.Count >= MaxReported)
					break;
			}

			if (problems.Count < MaxReported)
				CheckLiquids(ops, bodies, Report);

			if (problems.Count == 0)
				return null;
			return "refused, nothing changed. In the way: " + string.Join("; ", problems) +
				". Move the build, or leave those tiles out.";
		}

		// Liquids flow, and undo can only put back what stays inside the area it saved. So no build
		// may let liquid run off: new liquid must be held in on the left, right and below (by full
		// blocks or more of the same liquid), and a block holding liquid back can't be opened up.
		// Different liquids may not touch (they'd turn into obsidian, honey blocks...), and lava
		// stays at least 3 tiles from every player.
		private static void CheckLiquids(List<EditOp> ops, List<(TileRect Body, string Who)> bodies, Action<int, int, string> report)
		{
			var solidAfter = new Dictionary<long, bool>();
			var cleared = new HashSet<long>();
			var added = new Dictionary<long, int>();
			foreach (EditOp op in ops) {
				long k = Protection.Key(op.X, op.Y);
				switch (op.Kind) {
					case OpKind.PlaceBlock:
						solidAfter[k] = Main.tileSolid[op.Type] && !Main.tileSolidTop[op.Type] && op.Shape is Shape.Keep or Shape.Full;
						break;
					case OpKind.RemoveBlock:
						solidAfter[k] = false;
						break;
					case OpKind.ModifyBlock when op.Shape != Shape.Keep:
						solidAfter[k] = op.Shape == Shape.Full && IsFullSolid(Tiles.At(op.X, op.Y));
						break;
					case OpKind.RemoveLiquid:
						cleared.Add(k);
						break;
					case OpKind.PlaceLiquid:
						added[k] = op.Type;
						break;
				}
			}
			if (added.Count == 0 && cleared.Count == 0 && !solidAfter.ContainsValue(false))
				return;

			bool Solid(int x, int y) =>
				solidAfter.TryGetValue(Protection.Key(x, y), out bool s) ? s : IsFullSolid(Tiles.At(x, y));

			// Liquid in a tile after this build: -1 for none, otherwise its LiquidID; full = 255.
			int LiquidAfter(int x, int y, out bool full)
			{
				long k = Protection.Key(x, y);
				full = true;
				if (added.TryGetValue(k, out int type))
					return type;
				GameTile t = Tiles.At(x, y);
				if (cleared.Contains(k) || t.LiquidAmount == 0 || Solid(x, y))
					return -1;
				full = t.LiquidAmount == 255;
				return t.LiquidType;
			}

			var sides = new[] { (-1, 0), (1, 0), (0, -1) };   // where liquid can flow in from
			var holds = new[] { (-1, 0), (1, 0), (0, 1) };    // what must hold new liquid in

			// Tiles that become open (a block removed, sloped or replaced by a non-solid one, or
			// liquid drained): liquid next to them would flow in.
			foreach (EditOp op in ops) {
				bool opens = (solidAfter.TryGetValue(Protection.Key(op.X, op.Y), out bool s) && !s && IsFullSolid(Tiles.At(op.X, op.Y)))
					|| (op.Kind == OpKind.RemoveLiquid && Tiles.At(op.X, op.Y).LiquidAmount > 0);
				if (!opens)
					continue;
				foreach ((int dx, int dy) in sides) {
					int nx = op.X + dx, ny = op.Y + dy;
					if (added.ContainsKey(Protection.Key(nx, ny)) || cleared.Contains(Protection.Key(nx, ny)))
						continue;
					int liquid = LiquidAfter(nx, ny, out _);
					if (liquid >= 0) {
						report(op.X, op.Y, op.Kind == OpKind.RemoveLiquid
							? $"draining ({op.X}, {op.Y}) would let the {WorldQuery.LiquidName(liquid)} at ({nx}, {ny}) flow in, and undo can't bring flowed liquid back; clear the whole pool, or wall it off first"
							: $"opening ({op.X}, {op.Y}) would let the {WorldQuery.LiquidName(liquid)} at ({nx}, {ny}) flow out, and undo can't bring flowed liquid back; remove that liquid first (clear_area with liquids) or keep the block");
						break;
					}
				}
			}

			foreach (var (k, type) in added) {
				int x = (int)(k >> 32), y = (int)k;
				string name = WorldQuery.LiquidName(type);
				string nearLava = null;
				if (type == LiquidID.Lava) {
					foreach ((TileRect body, string who) in bodies) {
						if (x >= body.Left - 3 && x <= body.Right + 3 && y >= body.Top - 3 && y <= body.Bottom + 3) {
							nearLava = who;
							break;
						}
					}
				}
				if (nearLava != null) {
					report(x, y, $"lava at ({x}, {y}) would be within 3 tiles of {nearLava}");
					continue;
				}
				if (Solid(x, y)) {
					report(x, y, $"({x}, {y}) is a solid block, so {name} can't go there");
					continue;
				}
				// Mixing first: it's the more specific reason when the neighbour is another liquid.
				bool mixes = false;
				foreach ((int dx, int dy) in new[] { (-1, 0), (1, 0), (0, 1), (0, -1) }) {
					int other = LiquidAfter(x + dx, y + dy, out _);
					if (other >= 0 && other != type) {
						report(x, y, $"{name} at ({x}, {y}) would touch {WorldQuery.LiquidName(other)} at ({x + dx}, {y + dy}); different liquids mix into solid blocks");
						mixes = true;
						break;
					}
				}
				if (mixes)
					continue;
				foreach ((int dx, int dy) in holds) {
					int nx = x + dx, ny = y + dy;
					if (Solid(nx, ny))
						continue;
					int there = LiquidAfter(nx, ny, out bool full);
					if (there != type || !full) {
						report(x, y, $"{name} at ({x}, {y}) would spill into ({nx}, {ny}); liquid needs full blocks (not slopes, half blocks or platforms) " +
							"on its left, right and below, so build a basin first");
						break;
					}
				}
			}
		}

		private static bool IsFullSolid(GameTile t) => IsSolid(t) && !t.IsHalfBlock && t.Slope == SlopeType.Solid;

		private enum Outcome { Changed, Unchanged, Failed }

		private static Outcome Run(EditOp op, out string why)
		{
			why = null;
			GameTile t = Tiles.At(op.X, op.Y);
			switch (op.Kind) {
				case OpKind.PlaceBlock: {
					Shape shape = op.Shape == Shape.Keep ? Shape.Full : op.Shape;
					int paint = op.Paint < 0 ? PaintID.None : op.Paint;
					bool sameStyle = !TileID.Sets.Platforms[op.Type] || t.TileFrameY / 18 == op.Style;
					if (t.HasTile && t.TileType == op.Type && sameStyle && !t.IsActuated && Shapes.Of(t) == shape && t.TileColor == paint)
						return Outcome.Unchanged;

					if (t.HasTile) {
						WorldGen.KillTile(op.X, op.Y, fail: false, effectOnly: false, noItem: true);
						if (t.HasTile) {
							why = "the block there couldn't be removed";
							return Outcome.Failed;
						}
					}
					bool placed = WorldGen.PlaceTile(op.X, op.Y, op.Type, mute: true, forced: true, style: op.Style);
					if (!placed || !t.HasTile || t.TileType != op.Type) {
						why = "the game refused to place it here";
						return Outcome.Failed;
					}
					Shapes.Apply(t, shape);
					t.TileColor = (byte)paint;
					WorldGen.SquareTileFrame(op.X, op.Y, true);
					return Outcome.Changed;
				}

				case OpKind.RemoveBlock:
					if (!t.HasTile)
						return Outcome.Unchanged;
					WorldGen.KillTile(op.X, op.Y, fail: false, effectOnly: false, noItem: true);
					if (t.HasTile) {
						why = "the block couldn't be removed";
						return Outcome.Failed;
					}
					return Outcome.Changed;

				case OpKind.ModifyBlock: {
					if (!t.HasTile) {
						why = "there's no block here to paint or reshape";
						return Outcome.Failed;
					}
					bool shapeSame = op.Shape == Shape.Keep || Shapes.Of(t) == op.Shape;
					bool paintSame = op.Paint < 0 || t.TileColor == op.Paint;
					if (shapeSame && paintSame)
						return Outcome.Unchanged;
					if (op.Shape != Shape.Keep && !Names.IsBuildableBlock(t.TileType)) {
						why = $"{WorldQuery.TileName(t.TileType)} can't be sloped";
						return Outcome.Failed;
					}
					string notAllowed = op.Shape == Shape.Keep ? null : Shapes.CheckAllowed(t.TileType, op.Shape);
					if (notAllowed != null) {
						why = notAllowed;
						return Outcome.Failed;
					}
					Shapes.Apply(t, op.Shape);
					if (op.Paint >= 0)
						t.TileColor = (byte)op.Paint;
					WorldGen.SquareTileFrame(op.X, op.Y, true);
					return Outcome.Changed;
				}

				case OpKind.SetWall: {
					int paint = op.Paint < 0 ? PaintID.None : op.Paint;
					if (t.WallType == op.Type && t.WallColor == paint)
						return Outcome.Unchanged;
					t.WallType = (ushort)op.Type;
					t.WallColor = (byte)paint;
					WorldGen.SquareWallFrame(op.X, op.Y, true);
					return Outcome.Changed;
				}

				case OpKind.RemoveWall:
					if (t.WallType == WallID.None)
						return Outcome.Unchanged;
					t.WallType = WallID.None;
					t.WallColor = PaintID.None;
					WorldGen.SquareWallFrame(op.X, op.Y, true);
					return Outcome.Changed;

				case OpKind.PaintWall:
					if (t.WallType == WallID.None) {
						why = "there's no wall here to paint";
						return Outcome.Failed;
					}
					if (t.WallColor == op.Paint)
						return Outcome.Unchanged;
					t.WallColor = (byte)op.Paint;
					return Outcome.Changed;

				case OpKind.RemoveLiquid:
					if (t.LiquidAmount == 0)
						return Outcome.Unchanged;
					t.LiquidAmount = 0;
					WorldGen.SquareTileFrame(op.X, op.Y, true);
					return Outcome.Changed;

				case OpKind.PlaceObject:
					return PlaceObject(op, out why);

				case OpKind.AddWire:
				case OpKind.RemoveWire:
					return Wires.Change(t, op.Type, add: op.Kind == OpKind.AddWire) ? Outcome.Changed : Outcome.Unchanged;

				case OpKind.AddActuator:
					if (!t.HasTile) {
						why = "actuators go on blocks, and there's no block here";
						return Outcome.Failed;
					}
					if (t.HasActuator)
						return Outcome.Unchanged;
					t.HasActuator = true;
					return Outcome.Changed;

				case OpKind.RemoveActuator:
					if (!t.HasActuator)
						return Outcome.Unchanged;
					t.HasActuator = false;
					t.IsActuated = false;   // a block switched off by its actuator would otherwise stay off
					WorldGen.SquareTileFrame(op.X, op.Y, true);
					return Outcome.Changed;

				case OpKind.PlaceLiquid:
					if (IsSolid(t)) {
						why = "a solid block is there";
						return Outcome.Failed;
					}
					if (t.LiquidAmount == 255 && t.LiquidType == op.Type)
						return Outcome.Unchanged;
					t.LiquidType = op.Type;
					t.LiquidAmount = 255;
					Liquid.AddWater(op.X, op.Y);
					return Outcome.Changed;

				default:
					why = "unknown edit";
					return Outcome.Failed;
			}
		}

		private static Outcome PlaceObject(EditOp op, out string why)
		{
			why = null;
			TileRect fp = op.Footprint;

			// Grass, flowers and other things you can walk through would block placement; clear them.
			var blockers = new List<string>();
			for (int y = fp.Top; y <= fp.Bottom; y++) {
				for (int x = fp.Left; x <= fp.Right; x++) {
					GameTile t = Tiles.At(x, y);
					if (!t.HasTile)
						continue;
					if (Main.tileCut[t.TileType])
						WorldGen.KillTile(x, y, fail: false, effectOnly: false, noItem: true);
					else if (blockers.Count < 3)
						blockers.Add($"{WorldQuery.TileName(t.TileType)} at ({x}, {y})");
				}
			}

			(int ox, int oy) = Furniture.Origin(fp, op.Type, op.Style);
			GameTile origin = Tiles.At(ox, oy);
			if (origin.HasTile && origin.TileType == op.Type)
				return Outcome.Unchanged;

			bool placed = WorldGen.PlaceObject(ox, oy, op.Type, mute: true, style: op.Style, direction: op.Dir);
			// Some single-tile objects have no placement template (dart traps and other traps):
			// the game places those as plain tiles, so do the same.
			if (!(placed && origin.HasTile && origin.TileType == op.Type)
				&& TileObjectData.GetTileData(op.Type, op.Style) == null && fp.Width == 1 && fp.Height == 1 && !origin.HasTile)
				placed = WorldGen.PlaceTile(ox, oy, op.Type, mute: true, forced: false, style: op.Style);
			if (placed && origin.HasTile && origin.TileType == op.Type) {
				if (Sensors.IsSensor(op.Type))
					Sensors.AfterPlaced(ox, oy, op.Style, op.Dir);
				WorldGen.RangeFrame(fp.Left - 1, fp.Top - 1, fp.Right + 1, fp.Bottom + 1);
				return Outcome.Changed;
			}

			why = $"can't go here (covering x {fp.Left}-{fp.Right}, y {fp.Top}-{fp.Bottom}). It needs: {Furniture.Needs(op.Type, op.Style)}." +
				(blockers.Count > 0 ? $" In the way: {string.Join(", ", blockers)}." : "");
			return Outcome.Failed;
		}

		// Undoes the most recent build. Main thread.
		public static CommandResult UndoLast()
		{
			if (!Host.InWorld)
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

			// On a server: someone else built or mined here since, and undo would wipe that out.
			List<(int X, int Y)> changed = s.ChangedSinceBuild(3, out int changedCount);
			if (changedCount > 0) {
				string examples = string.Join("; ", changed.ConvertAll(p => ChangeCheck.Describe(p.X, p.Y)));
				return CommandResult.Fail($"{changedCount} tile{(changedCount == 1 ? " was" : "s were")} changed in that build's area since it was built " +
					$"({examples}{(changedCount > changed.Count ? "; ..." : "")}). Someone else may have built or mined there, and undoing would wipe their changes out too, so undo is refused.");
			}

			// Only a problem where a solid block would appear in open space a player is in;
			// a block that's there now and was there before doesn't move.
			foreach ((TileRect body, string who) in TileRect.OfEveryone()) {
				for (int y = body.Top; y <= body.Bottom; y++) {
					for (int x = body.Left; x <= body.Right; x++) {
						if (s.WasSolidAt(x, y) && !IsSolid(Tiles.At(x, y)))
							return CommandResult.Fail(Host.IsSinglePlayer
								? $"you're standing where blocks would come back (around {x}, {y}); step out of the build area and try again."
								: $"{who} is standing where blocks would come back (around {x}, {y}); they need to step out of the build area first.");
					}
				}
			}

			ItemSweep sweep = ItemSweep.Begin();
			s.Restore();
			(int sensorsRemoved, int sensorsCreated) = Sensors.Reconcile(s.Area);
			int itemsRemoved = sweep.End(s.Area);
			Host.SyncArea(s.Area);
			UndoStack.Pop();

			return CommandResult.Success(new JsonObject {
				["sensor_entities_fixed"] = sensorsRemoved + sensorsCreated == 0 ? null : $"{sensorsRemoved} removed, {sensorsCreated} recreated",
				["undone"] = s.Label,
				["undo_id"] = s.Id,
				["area_restored"] = s.Area.ToAreaJson(),
				["loose_items_removed"] = itemsRemoved,
				["undo_steps_left"] = UndoStack.Count,
			});
		}

		// /mcp undo: everything the last /mcp request built, newest first. Builds made outside a
		// request (from the desktop chat) are undone one at a time. Main thread.
		public static CommandResult UndoLatestRequest()
		{
			if (!Host.InWorld)
				return CommandResult.Fail(WorldQuery.NotInWorld);
			Snapshot latest = UndoStack.Latest;
			if (latest == null)
				return CommandResult.Fail("nothing to undo (undo history covers builds since you entered this world)");
			int group = latest.Group;
			if (group == 0 || group == UndoStack.CurrentGroup) {
				CommandResult single = UndoLast();
				if (single.Ok)
					single.Value["request_steps"] = null;
				return single;
			}

			int undone = 0;
			string stopped = null;
			while (UndoStack.Latest is { } s && s.Group == group) {
				CommandResult r = UndoLast();
				if (!r.Ok) {
					stopped = r.Error;
					break;
				}
				undone++;
			}
			return CommandResult.Success(new JsonObject {
				["request_steps"] = undone,
				["stopped_because"] = stopped,
				["too_old_to_undo"] = UndoStack.DroppedFromGroup(group),
				["undo_steps_left"] = UndoStack.Count,
			});
		}

		private static bool IsSolid(GameTile t) =>
			t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];

		private static TileRect Expand(TileRect r, int by)
		{
			TileRect.TryClipToWorld(r.Left - by, r.Top - by, r.Width + 2 * by, r.Height + 2 * by, out TileRect expanded);
			return expanded;
		}
	}
}
