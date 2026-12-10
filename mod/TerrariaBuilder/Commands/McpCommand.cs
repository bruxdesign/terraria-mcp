using Terraria.ModLoader;
using TerrariaBuilder.Chat;

namespace TerrariaBuilder.Commands
{
	// The /mcp chat command. Chat commands run on the game's main thread. What each /mcp does
	// lives in Chat/McpChat.cs, shared with the TShock plugin.
	public class McpCommand : ModCommand
	{
		public override CommandType Type => CommandType.Chat;
		public override string Command => "mcp";
		public override string Usage => McpChat.Usage;
		public override string Description => "Ask Claude to build something.";

		// Requests for Claude are refused outside single player (Host.CantAskClaudeReason).
		public override void Action(CommandCaller caller, string input, string[] args) =>
			McpChat.Handle(args, caller.Reply, "You");
	}
}
