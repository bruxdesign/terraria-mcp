using Terraria.ModLoader;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;

namespace TerrariaBuilder.Commands
{
	// The /mcp chat command. Chat commands run on the game's main thread.
	public class McpCommand : ModCommand
	{
		public override CommandType Type => CommandType.Chat;
		public override string Command => "mcp";
		public override string Usage => "/mcp <what to build>   or   /mcp ping | status | undo | stop | new";
		public override string Description => "Ask Claude to build something.";

		public override void Action(CommandCaller caller, string input, string[] args)
		{
			string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "";

			switch (sub) {
				case "":
					caller.Reply(Usage, ChatColors.Info);
					break;

				case "ping":
					caller.Reply("pong", ChatColors.Ok);
					break;

				case "status":
					if (CommandListener.IsRunning)
						caller.Reply($"Listener running on 127.0.0.1:{CommandListener.Port}. Undo steps: {UndoStack.Count}. Claude chat: not set up yet (phase 6).", ChatColors.Ok);
					else
						caller.Reply($"Listener not running: {CommandListener.LastError ?? "unknown error"}. Check client.log.", ChatColors.Error);
					break;

				case "undo": {
					CommandResult r = EditEngine.UndoLast();
					if (r.Ok)
						caller.Reply($"Undid: {r.Value["undone"]}. Undo steps left: {r.Value["undo_steps_left"]}.", ChatColors.Ok);
					else
						caller.Reply($"Can't undo: {r.Error}", ChatColors.Warn);
					break;
				}

				case "stop":
				case "new":
					caller.Reply($"/mcp {sub} isn't built yet.", ChatColors.Warn);
					break;

				default:
					caller.Reply("Talking to Claude from chat comes in phase 6. For now, try /mcp ping, /mcp status or /mcp undo.", ChatColors.Warn);
					break;
			}
		}
	}
}
