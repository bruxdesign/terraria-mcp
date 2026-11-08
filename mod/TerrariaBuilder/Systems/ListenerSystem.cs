using Terraria;
using Terraria.ModLoader;
using TerrariaBuilder.Bridge;

namespace TerrariaBuilder.Systems
{
	// Owns the command listener's lifetime. Unload runs on every Build + Reload,
	// so the port is always released before the new copy of the mod starts.
	public class ListenerSystem : ModSystem
	{
		public override void Load()
		{
			// Single-player only for now: never open a port on a dedicated server.
			if (Main.dedServ)
				return;
			CommandListener.Start(Mod.Logger);
		}

		public override void Unload()
		{
			CommandListener.Stop();
		}
	}
}
