using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;
using TerrariaBuilder.Chat;

namespace TerrariaBuilder.Commands
{
	// The /mcp chat command. Chat commands run on the game's main thread.
	// A single word from the list below is a command; anything else is a request for Claude.
	public class McpCommand : ModCommand
	{
		public override CommandType Type => CommandType.Chat;
		public override string Command => "mcp";
		public override string Usage => "/mcp <what to build>   or   /mcp undo | stop | new | status | ping";
		public override string Description => "Ask Claude to build something.";

		public override void Action(CommandCaller caller, string input, string[] args)
		{
			string sub = args.Length == 1 ? args[0].ToLowerInvariant() : (args.Length == 0 ? "" : null);
			if (args.Length == 2 && args[0].ToLowerInvariant() == "undo" && args[1].ToLowerInvariant() == "step")
				sub = "undo step";

			switch (sub) {
				case "":
					if (Main.netMode != NetmodeID.SinglePlayer) {
						caller.Reply("Asking Claude from chat only works in single-player for now.", ChatColors.Warn);
						return;
					}
					UI.EditorSystem.Open();
					return;

				case "help":
					caller.Reply("Ask Claude to build: /mcp build me a small wooden house to my right   (/mcp alone opens a bigger text box)", ChatColors.Info);
					caller.Reply("  /mcp undo  take back Claude's last request (/mcp undo step: one build)     /mcp stop  stop Claude mid-request", ChatColors.Info);
					caller.Reply("  /mcp new  start a fresh conversation     /mcp status  what's running", ChatColors.Info);
					return;

				case "ping":
					caller.Reply("pong", ChatColors.Ok);
					return;

				case "status":
					Status(caller);
					return;

				case "undo step": {
					CommandResult r = EditEngine.UndoLast();
					if (r.Ok)
						caller.Reply($"Undid: {r.Value["undone"]}. Undo steps left: {r.Value["undo_steps_left"]}.", ChatColors.Ok);
					else
						caller.Reply($"Can't undo: {r.Error}", ChatColors.Warn);
					return;
				}

				case "undo": {
					CommandResult r = EditEngine.UndoLatestRequest();
					Mod.Logger.Info($"/mcp undo: {(r.Ok ? r.Value.ToJsonString() : "refused: " + r.Error)}");
					if (!r.Ok) {
						caller.Reply($"Can't undo: {r.Error}", ChatColors.Warn);
						return;
					}
					if (r.Value["request_steps"] is null) {
						caller.Reply($"Undid: {r.Value["undone"]}. Undo steps left: {r.Value["undo_steps_left"]}.", ChatColors.Ok);
						return;
					}
					int steps = (int)r.Value["request_steps"];
					int tooOld = (int)r.Value["too_old_to_undo"];
					string stopped = (string)r.Value["stopped_because"];
					if (steps > 0)
						caller.Reply($"Undid Claude's last request ({steps} build{(steps == 1 ? "" : "s")}). Undo steps left: {r.Value["undo_steps_left"]}.", ChatColors.Ok);
					if (stopped != null)
						caller.Reply($"Stopped{(steps > 0 ? " partway" : "")}: {stopped}", ChatColors.Warn);
					if (tooOld > 0)
						caller.Reply($"The first {tooOld} build{(tooOld == 1 ? "" : "s")} of that request {(tooOld == 1 ? "was" : "were")} too old to undo (the undo history keeps the last {UndoStack.Capacity}).", ChatColors.Warn);
					return;
				}

				case "stop":
					if (!ClaudeBridge.Stop())
						caller.Reply("Claude isn't working on anything.", ChatColors.Info);
					return;

				case "new": {
					string why = ClaudeBridge.NewConversation();
					caller.Reply(why ?? "Starting fresh: the next /mcp is a new conversation.", why == null ? ChatColors.Ok : ChatColors.Warn);
					return;
				}
			}

			// Anything else goes to Claude, but only from this player in single-player.
			if (Main.netMode != NetmodeID.SinglePlayer) {
				caller.Reply("Asking Claude from chat only works in single-player for now.", ChatColors.Warn);
				return;
			}
			if (caller.Player == null || caller.Player.whoAmI != Main.myPlayer)
				return;
			if (!CommandListener.IsRunning) {
				caller.Reply($"The mod's listener isn't running, so Claude can't reach the world: {CommandListener.LastError ?? "unknown error"}.", ChatColors.Error);
				return;
			}

			string request = string.Join(" ", args).Trim();
			if (request.Length > 2000) {
				caller.Reply("That request is too long (2000 characters at most).", ChatColors.Warn);
				return;
			}
			bool followUp = ClaudeBridge.HasConversation;
			string error = ClaudeBridge.Start(request);
			if (error != null)
				caller.Reply($"Can't ask Claude: {error}", ChatColors.Warn);
			else
				caller.Reply(followUp ? "Claude is on it (continuing the conversation; /mcp new starts fresh)..." : "Claude is on it...", ChatColors.Info);
		}

		private static void Status(CommandCaller caller)
		{
			if (CommandListener.IsRunning)
				caller.Reply($"Listener running on 127.0.0.1:{CommandListener.Port}. Undo steps: {UndoStack.Count}.", ChatColors.Ok);
			else
				caller.Reply($"Listener not running: {CommandListener.LastError ?? "unknown error"}. Check client.log.", ChatColors.Error);

			if (ClaudeBridge.IsRunning)
				caller.Reply($"Claude: working ({ClaudeBridge.RunningSeconds:0} s so far). /mcp stop stops it.", ChatColors.Info);
			else
				caller.Reply($"Claude: idle, {(ClaudeBridge.HasConversation ? "a conversation is open (/mcp new starts fresh)" : "no conversation yet")}.", ChatColors.Info);
		}
	}
}
