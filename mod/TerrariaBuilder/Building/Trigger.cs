using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using Terraria;
using Terraria.ID;
using Terraria.ObjectData;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.World;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Building
{
	// trigger: flip a switch or lever, step on a pressure plate, or start/stop a timer, so Claude
	// can test a circuit it built, and report what changed. Undoable like a build.
	//
	// Before anything happens, the circuit is traced: every wire colour on the input, tile to tile,
	// and through logic gates (a lamp on the circuit can make its gate signal the gate's own wires,
	// so those count too). It's refused if the circuit reaches anything whose effect undo can't
	// take back or that could hurt a player (traps, explosives, statues, teleporters, pumps...),
	// if an actuated block would turn solid inside any player, or if it's too big to snapshot.
	// Then: snapshot of the circuit's area, the game's own Wiring.HitSwitch, and a moment later a
	// tile-by-tile comparison. On a server the circuit's area is then sent again to every player
	// (Host.SyncArea), like a build, so they see the switched doors, lamps and blocks.
	internal static class Trigger
	{
		private static readonly HashSet<int> Inputs = new() {
			TileID.Switches, TileID.Lever, TileID.PressurePlates, TileID.Timers, TileID.ProjectilePressurePad, TileID.Detonator,
		};

		private static readonly Dictionary<int, string> Dangerous = new() {
			[TileID.Traps] = "a trap (it fires darts, flames or spears)",
			[TileID.Explosives] = "explosives (they destroy blocks undo can't bring back)",
			[TileID.LandMine] = "a land mine (it explodes)",
			[TileID.GeyserTrap] = "a geyser trap (it burns)",
			[TileID.Cannon] = "a cannon (it fires)",
			[TileID.SnowballLauncher] = "a snowball launcher (it fires)",
			[TileID.Statues] = "a statue (many spawn creatures or items)",
			[TileID.Teleporter] = "a teleporter (it moves whoever stands on it)",
			[TileID.InletPump] = "a pump (it moves liquid, which undo can't bring back)",
			[TileID.OutletPump] = "a pump (it moves liquid, which undo can't bring back)",
			[TileID.Grate] = "a grate (it lets liquid through)",
			[TileID.GrateClosed] = "a grate (it lets liquid through)",
			[TileID.Sundial] = "a sundial (it changes the time of day)",
			[TileID.Moondial] = "a moondial (it changes the time of day)",
		};

		private const int MaxReach = 20000;
		private const int WaitMs = 150;   // let the signal settle (gates, doors) before comparing

		private sealed class State
		{
			public TileRect Region;
			public Snapshot Snapshot;
			public (bool Has, ushort Type, short FX, short FY, bool Off)[] Before;
			public string Input;
			public int Reached;
			public int GatesFollowed;
			public int Colors;
		}

		public static CommandResult Run(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (!MainThread.TryRun(() => Begin(x, y, out string why) is { } s ? (s, (string)null) : (null, why), out var begun, out string error))
				return CommandResult.Fail(error);
			if (begun.Item1 == null)
				return CommandResult.Fail(begun.Item2);
			Thread.Sleep(WaitMs);
			return CommandRouter.OnMain(() => Finish(begun.Item1));
		}

		private static State Begin(int x, int y, out string why)
		{
			why = null;
			if (!Host.InWorld) {
				why = WorldQuery.NotInWorld;
				return null;
			}
			if (!WorldGen.InWorld(x, y, 2)) {
				why = "that point is outside the world";
				return null;
			}
			GameTile t = Tiles.At(x, y);
			if (!t.HasTile || !Inputs.Contains(t.TileType)) {
				why = $"nothing at ({x}, {y}) can be triggered ({(t.HasTile ? WorldQuery.TileName(t.TileType) : "empty")}); point at a switch, lever, pressure plate or timer";
				return null;
			}

			// The input's whole footprint (a lever is 2x2) seeds the trace.
			(int ox, int oy, int w, int h) = Footprint(x, y, t);
			var seeds = new List<(int, int)>();
			for (int j = oy; j < oy + h; j++)
				for (int i = ox; i < ox + w; i++)
					seeds.Add((i, j));

			if (!TraceCircuit(seeds, out HashSet<long> reached, out int colors, out int gates, out why))
				return null;

			// Refusals.
			var bodies = TileRect.OfEveryone();
			int minX = x, minY = y, maxX = x, maxY = y;
			foreach (long k in reached) {
				int i = (int)(k >> 32), j = (int)k;
				minX = System.Math.Min(minX, i); maxX = System.Math.Max(maxX, i);
				minY = System.Math.Min(minY, j); maxY = System.Math.Max(maxY, j);
				GameTile r = Tiles.At(i, j);
				if (r.HasTile && Dangerous.TryGetValue(r.TileType, out string what)) {
					why = $"refused, nothing changed: the circuit reaches {what} at ({i}, {j}). Effects like that can't be undone or could hurt a player, so trigger it in game yourself, or rewire it to test without it";
					return null;
				}
				if (r.HasTile && r.HasActuator && r.IsActuated) {
					foreach ((TileRect body, string who) in bodies) {
						if (body.Contains(i, j)) {
							why = $"refused, nothing changed: an actuated block at ({i}, {j}) would turn solid inside {who}; ask them to step away";
							return null;
						}
					}
				}
			}
			if (!TileRect.TryClipToWorld(minX - 2, minY - 2, maxX - minX + 5, maxY - minY + 5, out TileRect region))
				region = new TileRect(minX, minY, maxX, maxY);
			if (region.Width > EditEngine.MaxWidth || region.Height > EditEngine.MaxHeight) {
				why = $"refused, nothing changed: the circuit spans {region.Width} x {region.Height} tiles, more than can be saved for undo ({EditEngine.MaxWidth} x {EditEngine.MaxHeight})";
				return null;
			}

			var state = new State {
				Region = region,
				Input = $"{WorldQuery.TileName(t.TileType)} at ({x}, {y})",
				Reached = reached.Count,
				GatesFollowed = gates,
				Colors = colors,
				Snapshot = Snapshot.Take(region, $"trigger {WorldQuery.TileName(t.TileType)} at ({x}, {y})"),
				Before = Capture(region),
			};
			Wiring.HitSwitch(x, y);
			return state;
		}

		// Follows every wire colour from the seeds, tile to tile; a logic gate lamp on the circuit
		// adds its gate's own wires (the gate signals them when its result changes).
		private static bool TraceCircuit(List<(int x, int y)> seeds, out HashSet<long> reachedOut, out int colorsSeen, out int gatesFollowed, out string why)
		{
			var reached = new HashSet<long>();
			reachedOut = reached;
			colorsSeen = 0;
			gatesFollowed = 0;
			why = null;
			var visited = new HashSet<(long, int)>();
			var gates = new HashSet<long>();
			var queue = new Queue<(int x, int y, int bit)>();

			void Source(int x, int y)
			{
				int mask = Wires.Get(Tiles.At(x, y));
				reached.Add(Protection.Key(x, y));
				foreach (int bit in new[] { Wires.Red, Wires.Blue, Wires.Green, Wires.Yellow }) {
					if ((mask & bit) != 0 && visited.Add((Protection.Key(x, y), bit)))
						queue.Enqueue((x, y, bit));
				}
			}

			foreach ((int x, int y) in seeds)
				Source(x, y);

			while (queue.Count > 0) {
				(int x, int y, int bit) = queue.Dequeue();
				colorsSeen |= bit;
				reached.Add(Protection.Key(x, y));
				if (reached.Count > MaxReach) {
					why = $"refused, nothing changed: the circuit is bigger than {MaxReach:N0} tiles";
					return false;
				}
				GameTile t = Tiles.At(x, y);
				if (t.HasTile && t.TileType == TileID.LogicGateLamp) {
					int gy = y;
					while (WorldGen.InWorld(x, gy + 1, 2) && Tiles.At(x, gy + 1).HasTile && Tiles.At(x, gy + 1).TileType == TileID.LogicGateLamp)
						gy++;
					GameTile below = Tiles.At(x, gy + 1);
					if (below.HasTile && below.TileType == TileID.LogicGate && gates.Add(Protection.Key(x, gy + 1))) {
						gatesFollowed++;
						Source(x, gy + 1);
					}
				}
				foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) {
					int nx = x + dx, ny = y + dy;
					if (!WorldGen.InWorld(nx, ny, 2))
						continue;
					if ((Wires.Get(Tiles.At(nx, ny)) & bit) != 0 && visited.Add((Protection.Key(nx, ny), bit)))
						queue.Enqueue((nx, ny, bit));
				}
			}
			return true;
		}

		private static (int X, int Y, int W, int H) Footprint(int x, int y, GameTile t)
		{
			TileObjectData data = Tiles.ObjectData(t);
			int w = data?.Width ?? 1, h = data?.Height ?? 1;
			int col = w > 1 ? t.TileFrameX / 18 % w : 0;
			int row = h > 1 ? t.TileFrameY / 18 % h : 0;
			return (x - col, y - row, w, h);
		}

		private static (bool, ushort, short, short, bool)[] Capture(TileRect r)
		{
			var a = new (bool, ushort, short, short, bool)[r.Width * r.Height];
			for (int j = r.Top; j <= r.Bottom; j++) {
				for (int i = r.Left; i <= r.Right; i++) {
					GameTile t = Tiles.At(i, j);
					a[(j - r.Top) * r.Width + (i - r.Left)] = (t.HasTile, t.TileType, t.TileFrameX, t.TileFrameY, t.IsActuated);
				}
			}
			return a;
		}

		private static CommandResult Finish(State s)
		{
			TileRect r = s.Region;
			var after = Capture(r);
			var groups = new Dictionary<string, (int X, int Y, string Text)>();
			int changedTiles = 0;
			for (int j = r.Top; j <= r.Bottom; j++) {
				for (int i = r.Left; i <= r.Right; i++) {
					int k = (j - r.Top) * r.Width + (i - r.Left);
					var b = s.Before[k];
					var a = after[k];
					if (b == a)
						continue;
					changedTiles++;
					(string key, string text) = Describe(i, j, b, a);
					groups.TryAdd(key, (i, j, text));
				}
			}

			var changes = new JsonArray();
			foreach (var g in groups.Values.OrderBy(g => g.Y).ThenBy(g => g.X).Take(30))
				changes.Add(new JsonObject { ["x"] = g.X, ["y"] = g.Y, ["change"] = g.Text });

			object undoId = null;
			if (changedTiles > 0) {
				undoId = UndoStack.Push(s.Snapshot, changedTiles);
				Host.SyncArea(r);
			}

			return CommandResult.Success(new JsonObject {
				["triggered"] = s.Input,
				["circuit"] = new JsonObject {
					["wired_tiles"] = s.Reached,
					["colors"] = Wires.Name(s.Colors),
					["logic_gates_followed"] = s.GatesFollowed,
					["area"] = r.ToAreaJson(),
				},
				["changes"] = changes,
				["changed_tiles"] = changedTiles,
				["more_changes_not_listed"] = groups.Count > 30 ? groups.Count - 30 : null,
				["undo_id"] = undoId is int id ? id : null,
				["note"] = changedTiles == 0
					? "nothing on the circuit changed (is it wired to anything?)"
					: "undo_last puts every tile this trigger changed back. Timers keep running until triggered again or undone.",
			});
		}

		// One line per changed object (multi-tile objects are grouped by their top-left tile).
		private static (string Key, string Text) Describe(int x, int y, (bool Has, ushort Type, short FX, short FY, bool Off) b,
			(bool Has, ushort Type, short FX, short FY, bool Off) a)
		{
			string name = WorldQuery.TileName(a.Has ? a.Type : b.Type);
			if (b.Off != a.Off && b.Type == a.Type)
				return ($"act {x},{y}", $"{name} block: {(a.Off ? "switched off (non-solid)" : "switched on (solid)")}");
			if (b.Has && a.Has && b.Type != a.Type) {
				string from = WorldQuery.TileName(b.Type), to = WorldQuery.TileName(a.Type);
				string text = (b.Type, a.Type) switch {
					(TileID.ClosedDoor, TileID.OpenDoor) => "door: opened",
					(TileID.OpenDoor, TileID.ClosedDoor) => "door: closed",
					(TileID.TrapdoorClosed, TileID.TrapdoorOpen) => "trapdoor: opened",
					(TileID.TrapdoorOpen, TileID.TrapdoorClosed) => "trapdoor: closed",
					(TileID.TallGateClosed, TileID.TallGateOpen) => "tall gate: opened",
					(TileID.TallGateOpen, TileID.TallGateClosed) => "tall gate: closed",
					_ => $"{from} became {to}",
				};
				return ($"type {b.Type}>{a.Type} near {x / 4},{y / 4}", text);
			}
			if (b.Has != a.Has)
				return ($"exist {x},{y}", a.Has ? $"{name} appeared" : $"{name} disappeared");
			if (a.Type == TileID.LogicGateLamp)
				return ($"lamp {x},{y}", $"logic gate lamp: {LampState(b.FX)} -> {LampState(a.FX)}");
			if (a.Type == TileID.LogicGate)   // the gate's type is in frameY; on/off is in frameX
				return ($"gate {x},{y}", $"logic gate: output {(a.FX > b.FX ? "on" : "off")}");
			// Other objects switch by frame (torches, lamps, switches, timers...): group by object.
			GameTile t = Tiles.At(x, y);
			(int ox, int oy, _, _) = t.HasTile ? Footprint(x, y, t) : (x, y, 1, 1);
			return ($"obj {ox},{oy}", $"{name}: switched");
		}

		private static string LampState(short frameX) => frameX switch { 0 => "off", 18 => "on", _ => "faulty" };
	}
}
