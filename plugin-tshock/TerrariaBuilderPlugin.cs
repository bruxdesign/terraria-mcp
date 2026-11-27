using System;
using System.Reflection;
using Terraria;
using TerrariaApi.Server;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;
using TerrariaBuilder.Compat;
using TerrariaBuilder.World;

namespace TerrariaBuilder
{
	// The plugin's entry point. It owns the command listener's lifetime and feeds the
	// main-thread queue from the server's update loop.
	[ApiVersion(2, 1)]
	public class TerrariaBuilderPlugin : TerrariaPlugin
	{
		public override string Name => "Terraria Builder";
		public override string Author => "bruxdesign";
		public override string Description => "Lets Claude build in the world through the Terraria Builder MCP server.";
		public override Version Version => Assembly.GetExecutingAssembly().GetName().Version;

		public TerrariaBuilderPlugin(Main game) : base(game)
		{
		}

		public override void Initialize()
		{
			ServerApi.Hooks.GamePostInitialize.Register(this, OnWorldReady);
			// Not ServerApi's GameUpdate: the server skips its update while nobody is
			// connected, and the builder must answer then too. This vanilla hook for server
			// software runs every tick either way, on the main thread.
			Main.OnTickForThirdPartySoftwareOnly += OnTick;

			// Commands answer "not in a world" until the world has loaded.
			CommandListener.Start(ListenerPort());
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing) {
				ServerApi.Hooks.GamePostInitialize.Deregister(this, OnWorldReady);
				Main.OnTickForThirdPartySoftwareOnly -= OnTick;
				CommandListener.Stop();
				Host.OnWorldClosed();
				// Undo history belongs to one world: never write snapshots into another.
				UndoStack.Clear();
				Names.Reset();
			}
			base.Dispose(disposing);
		}

		private static void OnWorldReady(EventArgs _) => Host.OnWorldReady();

		private static void OnTick() => Host.RunQueuedWork();

		// The same variable the MCP server reads, so both ends can move off the default port
		// together (for example to run this server next to the tModLoader mod).
		private static int ListenerPort() =>
			int.TryParse(Environment.GetEnvironmentVariable("TERRARIA_BUILDER_PORT"), out int port) && port is > 0 and < 65536
				? port
				: CommandListener.DefaultPort;
	}
}
