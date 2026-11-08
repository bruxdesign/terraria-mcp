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

	// The last few builds, newest last. Cleared when you leave the world.
	internal static class UndoStack
	{
		private const int Capacity = 10;
		private static readonly LinkedList<Snapshot> Stack = new();
		private static int _nextId = 1;

		public static int Count => Stack.Count;
		public static Snapshot Latest => Stack.Last?.Value;

		public static int Push(Snapshot s)
		{
			s.Id = _nextId++;
			Stack.AddLast(s);
			while (Stack.Count > Capacity)
				Stack.RemoveFirst();
			return s.Id;
		}

		public static void Pop() => Stack.RemoveLast();

		public static void Clear()
		{
			Stack.Clear();
			_nextId = 1;
		}
	}
}
