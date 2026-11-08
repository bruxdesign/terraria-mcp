using Terraria.ModLoader;
using TerrariaBuilder.Chat;

namespace TerrariaBuilder.Systems
{
	// A /mcp conversation belongs to one world visit, and no Claude run may outlive the mod.
	public class ChatSystem : ModSystem
	{
		public override void OnWorldUnload() => ClaudeBridge.OnWorldUnload();

		public override void Unload() => ClaudeBridge.Unload();
	}
}
