using System;
using System.Reflection;
using Terraria;
using TerrariaApi.Server;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;
using TerrariaBuilder.Chat;
using TerrariaBuilder.Compat;
using TerrariaBuilder.World;
using TShockAPI;

namespace TerrariaBuilder
{
	// The plugin's entry point. It owns the command listener's lifetime, feeds the main-thread
	// queue from the server's tick, and adds the /mcp command.
	[ApiVersion(2, 1)]
	public class TerrariaBuilderPlugin : TerrariaPlugin
	{
		// The permission /mcp needs. The server console has every permission; give it to a
		// group with /group addperm <group> terrariabuilder.use.
		public const string UsePermission = "terrariabuilder.use";

		private Command _mcp;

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

			_mcp = new Command(UsePermission, OnMcp, "mcp") { HelpText = "Ask Claude to build something. " + McpChat.Usage };
			Commands.ChatCommands.Add(_mcp);

			// Commands answer "not in a world" until the world has loaded.
			CommandListener.Start(ListenerPort());
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing) {
				ServerApi.Hooks.GamePostInitialize.Deregister(this, OnWorldReady);
				Main.OnTickForThirdPartySoftwareOnly -= OnTick;
				Commands.ChatCommands.Remove(_mcp);
				// Nothing from a Claude run may outlive the plugin.
				ClaudeBridge.Unload();
				CommandListener.Stop();
				Host.OnWorldClosed();
				// Undo history belongs to one world: never write snapshots into another.
				UndoStack.Clear();
				Names.Reset();
			}
			base.Dispose(disposing);
		}

		// /mcp from a player's chat or the server console. TShock may call this off the main
		// thread (console input has its own), so the work is handed to the main thread.
		private static void OnMcp(CommandArgs e)
		{
			string[] args = e.Parameters.ToArray();
			TSPlayer who = e.Player;
			string asker = who == TSPlayer.Server ? "The server" : who.Name;
			Host.RunOnMainThread(() => McpChat.Handle(args, (text, color) => who.SendMessage(text, color), asker));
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
