using Terraria.ModLoader;
using TerrariaBuilder.Building;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Systems
{
	// Undo history belongs to one world visit: snapshots from one world must never be
	// written into another.
	public class BuildSystem : ModSystem
	{
		public override void OnWorldUnload() => UndoStack.Clear();

		public override void Unload()
		{
			UndoStack.Clear();
			Names.Reset();
		}
	}
}
