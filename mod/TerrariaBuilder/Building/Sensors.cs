using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Tile_Entities;
using Terraria.ID;
using TerrariaBuilder.World;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Building
{
	// Logic sensors (day, night, player above, liquid...) are a tile plus a tile entity that
	// remembers what the sensor checks and whether it's on. The builder handles the entity itself:
	//
	// - Placing: WorldGen.PlaceObject only puts the tile down; the entity is made by the same hook
	//   the game runs when a player places one (TELogicSensor.Hook_AfterPlacement).
	// - Undo: a snapshot restores tiles only. Afterwards, entities whose sensor tile is gone are
	//   removed, and sensor tiles without one get a new one. Removal is done quietly, straight from
	//   the game's lists: TELogicSensor.Kill sends a signal down the wire for some sensor types
	//   that are on, which could set off whatever is wired to them.
	internal static class Sensors
	{
		public static bool IsSensor(int type) => type == TileID.LogicSensor;

		// After a sensor tile was placed at (x, y): make its entity, as player placement would.
		public static void AfterPlaced(int x, int y, int style, int direction)
		{
			if (TileEntity.ByPosition.TryGetValue(new Point16(x, y), out TileEntity existing) && existing is TELogicSensor)
				return;
			TELogicSensor.Hook_AfterPlacement(x, y, TileID.LogicSensor, style, direction, 0);
		}

		// After a snapshot was restored over `area`: make entities match the sensor tiles.
		// Returns (removed, created) for the undo report.
		public static (int Removed, int Created) Reconcile(TileRect area)
		{
			int removed = 0, created = 0;

			List<TileEntity> stale = TileEntity.ByPosition
				.Where(kv => kv.Value is TELogicSensor && area.Contains(kv.Key.X, kv.Key.Y))
				.Where(kv => {
					GameTile t = Tiles.At(kv.Key.X, kv.Key.Y);
					return !t.HasTile || !IsSensor(t.TileType);
				})
				.Select(kv => kv.Value)
				.ToList();
			foreach (TileEntity te in stale) {
				lock (TileEntity.EntityCreationLock) {
					TileEntity.ByPosition.Remove(te.Position);
					TileEntity.ByID.Remove(te.ID);
				}
				removed++;
			}

			for (int j = area.Top; j <= area.Bottom; j++) {
				for (int i = area.Left; i <= area.Right; i++) {
					GameTile t = Tiles.At(i, j);
					if (!t.HasTile || !IsSensor(t.TileType))
						continue;
					if (TileEntity.ByPosition.TryGetValue(new Point16(i, j), out TileEntity te) && te is TELogicSensor)
						continue;
					int id = TELogicSensor.Place(i, j);
					if (TileEntity.ByID.TryGetValue(id, out TileEntity made) && made is TELogicSensor sensor)
						sensor.FigureCheckState();
					created++;
				}
			}
			return (removed, created);
		}
	}
}
