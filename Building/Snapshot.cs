using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Building
{
	// An exact copy of every tile in an area (blocks, walls, liquids, paint, slopes, wires,
	// frames, coatings), taken before a build so undo can put it all back.
	internal sealed class Snapshot
	{
		public readonly TileRect Area;
		public readonly string Label;
		public readonly DateTime Taken = DateTime.Now;
		public int Id;
		public int Group;          // the /mcp request that made it (0 = none)
		public int Cells => Area.Width * Area.Height;

		private readonly TileTypeData[] _type;
		private readonly WallTypeData[] _wall;
		private readonly LiquidData[] _liquid;
		private readonly TileWallWireStateData[] _state;
		private readonly TileWallBrightnessInvisibilityData[] _coating;
		private readonly bool[] _solid;
		public readonly Dictionary<long, string> ProtectedAtTime;

		private Snapshot(TileRect area, string label)
		{
			Area = area;
			Label = label;
			int n = area.Width * area.Height;
			_type = new TileTypeData[n];
			_wall = new WallTypeData[n];
			_liquid = new LiquidData[n];
			_state = new TileWallWireStateData[n];
			_coating = new TileWallBrightnessInvisibilityData[n];
			_solid = new bool[n];
			ProtectedAtTime = Protection.Scan(area);
		}

		private int Index(int x, int y) => (y - Area.Top) * Area.Width + (x - Area.Left);

		public static Snapshot Take(TileRect area, string label)
		{
			var s = new Snapshot(area, label);
			for (int j = area.Top; j <= area.Bottom; j++) {
				for (int i = area.Left; i <= area.Right; i++) {
					Tile t = Main.tile[i, j];
					int k = s.Index(i, j);
					s._type[k] = t.Get<TileTypeData>();
					s._wall[k] = t.Get<WallTypeData>();
					s._liquid[k] = t.Get<LiquidData>();
					s._state[k] = t.Get<TileWallWireStateData>();
					s._coating[k] = t.Get<TileWallBrightnessInvisibilityData>();
					s._solid[k] = t.HasTile && !t.IsActuated && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
				}
			}
			return s;
		}

		public bool WasSolidAt(int x, int y) => Area.Contains(x, y) && _solid[Index(x, y)];

		public void Restore()
		{
			for (int j = Area.Top; j <= Area.Bottom; j++) {
				for (int i = Area.Left; i <= Area.Right; i++) {
					Tile t = Main.tile[i, j];
					int k = Index(i, j);
					t.Get<TileTypeData>() = _type[k];
					t.Get<WallTypeData>() = _wall[k];
					t.Get<LiquidData>() = _liquid[k];
					t.Get<TileWallWireStateData>() = _state[k];
					t.Get<TileWallBrightnessInvisibilityData>() = _coating[k];
				}
			}

			// The inside is now exactly as it was; re-frame the ring just outside so
			// neighbouring blocks connect to it properly again.
			for (int i = Area.Left - 1; i <= Area.Right + 1; i++) {
				Reframe(i, Area.Top - 1);
				Reframe(i, Area.Bottom + 1);
			}
			for (int j = Area.Top; j <= Area.Bottom; j++) {
				Reframe(Area.Left - 1, j);
				Reframe(Area.Right + 1, j);
			}

			// Wake restored liquids so they settle (and drain, if the restore opened a gap).
			for (int j = Area.Top; j <= Area.Bottom; j++) {
				for (int i = Area.Left; i <= Area.Right; i++) {
					if (Main.tile[i, j].LiquidAmount > 0)
						Liquid.AddWater(i, j);
				}
			}
		}

		private static void Reframe(int x, int y)
		{
			if (x < 1 || y < 1 || x >= Main.maxTilesX - 1 || y >= Main.maxTilesY - 1)
				return;
			WorldGen.SquareTileFrame(x, y, true);
			WorldGen.SquareWallFrame(x, y, true);
		}
	}

	// Removes items that pop out of the world while a build or undo runs (for example
	// a torch or plant that breaks when the block holding it is replaced).
	internal sealed class ItemSweep
	{
		private readonly bool[] _wasActive;

		private ItemSweep()
		{
			_wasActive = new bool[Main.maxItems];
			for (int i = 0; i < Main.maxItems; i++)
				_wasActive[i] = Main.item[i].active;
		}

		public static ItemSweep Begin() => new();

		public int End(TileRect area)
		{
			const int pad = 4;
			var bounds = new Rectangle((area.Left - pad) * 16, (area.Top - pad) * 16, (area.Width + 2 * pad) * 16, (area.Height + 2 * pad) * 16);
			int removed = 0;
			for (int i = 0; i < Main.maxItems; i++) {
				Item item = Main.item[i];
				if (item.active && !_wasActive[i] && item.Hitbox.Intersects(bounds)) {
					item.TurnToAir();
					item.active = false;
					removed++;
				}
			}
			return removed;
		}
	}

	// The last builds, newest last. Cleared when you leave the world.
	// Builds made while a /mcp request runs share that request's group, so the whole request
	// can be undone at once. The oldest builds are dropped past 50 steps or about 2 million
	// saved tiles (roughly 40 MB).
	internal static class UndoStack
	{
		public const int Capacity = 50;
		private const long MaxCells = 2_000_000;
		private static readonly LinkedList<Snapshot> Stack = new();
		private static readonly Dictionary<int, int> Dropped = new();     // group -> steps dropped for space
		private static readonly Dictionary<int, long> Changed = new();    // group -> tiles changed so far
		private static long _cells;
		private static int _nextId = 1;
		private static int _nextGroup = 1;

		public static int Count => Stack.Count;
		public static Snapshot Latest => Stack.Last?.Value;

		// The group new builds join; set by the chat bridge while a request runs.
		public static int CurrentGroup { get; private set; }

		public static int BeginGroup() => CurrentGroup = _nextGroup++;
		public static void EndGroup() => CurrentGroup = 0;

		public static long ChangedInGroup(int group) => Changed.TryGetValue(group, out long n) ? n : 0;
		public static int DroppedFromGroup(int group) => Dropped.TryGetValue(group, out int n) ? n : 0;

		public static int Push(Snapshot s, int changedTiles)
		{
			s.Id = _nextId++;
			s.Group = CurrentGroup;
			Stack.AddLast(s);
			_cells += s.Cells;
			if (s.Group != 0)
				Changed[s.Group] = ChangedInGroup(s.Group) + changedTiles;
			while (Stack.Count > 1 && (Stack.Count > Capacity || _cells > MaxCells)) {
				Snapshot old = Stack.First.Value;
				Stack.RemoveFirst();
				_cells -= old.Cells;
				if (old.Group != 0)
					Dropped[old.Group] = DroppedFromGroup(old.Group) + 1;
			}
			return s.Id;
		}

		public static void Pop()
		{
			_cells -= Stack.Last.Value.Cells;
			Stack.RemoveLast();
		}

		public static void Clear()
		{
			Stack.Clear();
			Dropped.Clear();
			Changed.Clear();
			_cells = 0;
			_nextId = 1;
			CurrentGroup = 0;
		}
	}
}
