using System;
using Microsoft.Xna.Framework;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Chat
{
	// What /mcp does, for both hosts: the mod's chat command and the TShock plugin's command (in
	// chat or the server console) parse nothing themselves and call Handle. Main thread.
	// A single word from the list below is a command; anything else is a request for Claude.
	internal static class McpChat
	{
		public const string Usage = "/mcp <what to build>   or   /mcp undo | stop | new | status | ping";

		// `reply` answers whoever typed it; `asker` names them in chat ("You" in single player).
		public static void Handle(string[] args, Action<string, Color> reply, string asker)
		{
			string sub = args.Length == 1 ? args[0].ToLowerInvariant() : (args.Length == 0 ? "" : null);
			if (args.Length == 2 && args[0].ToLowerInvariant() == "undo" && args[1].ToLowerInvariant() == "step")
				sub = "undo step";

			switch (sub) {
				case "":
					// The mod opens its request editor; a host without one shows help.
					if (!Host.OpenRequestEditor(reply))
						Help(reply);
					return;

				case "help":
					Help(reply);
					return;

				case "ping":
					reply("pong", ChatColors.Ok);
					return;

				case "status":
					Status(reply);
					return;

				case "undo step": {
					CommandResult r = EditEngine.UndoLast();
					if (r.Ok)
						reply($"Undid: {r.Value["undone"]}. Undo steps left: {r.Value["undo_steps_left"]}.", ChatColors.Ok);
					else
						reply($"Can't undo: {r.Error}", ChatColors.Warn);
					return;
				}

				case "undo": {
					CommandResult r = EditEngine.UndoLatestRequest();
					Host.LogInfo($"/mcp undo: {(r.Ok ? r.Value.ToJsonString() : "refused: " + r.Error)}");
					if (!r.Ok) {
						reply($"Can't undo: {r.Error}", ChatColors.Warn);
						return;
					}
					if (r.Value["request_steps"] is null) {
						reply($"Undid: {r.Value["undone"]}. Undo steps left: {r.Value["undo_steps_left"]}.", ChatColors.Ok);
						return;
					}
					int steps = (int)r.Value["request_steps"];
					int tooOld = (int)r.Value["too_old_to_undo"];
					string stopped = (string)r.Value["stopped_because"];
					if (steps > 0)
						reply($"Undid Claude's last request ({steps} build{(steps == 1 ? "" : "s")}). Undo steps left: {r.Value["undo_steps_left"]}.", ChatColors.Ok);
					if (stopped != null)
						reply($"Stopped{(steps > 0 ? " partway" : "")}: {stopped}", ChatColors.Warn);
					if (tooOld > 0)
						reply($"The first {tooOld} build{(tooOld == 1 ? "" : "s")} of that request {(tooOld == 1 ? "was" : "were")} too old to undo (the undo history keeps the last {UndoStack.Capacity}).", ChatColors.Warn);
					return;
				}

				case "stop":
					if (!ClaudeBridge.Stop())
						reply("Claude isn't working on anything.", ChatColors.Info);
					return;

				case "new": {
					string why = ClaudeBridge.NewConversation();
					reply(why ?? "Starting fresh: the next /mcp is a new conversation.", why == null ? ChatColors.Ok : ChatColors.Warn);
					return;
				}
			}

			string error = AskClaude.Send(string.Join(" ", args), asker);
			if (error != null)
				reply($"Can't ask Claude: {error}.", ChatColors.Warn);
		}

		private static void Help(Action<string, Color> reply)
		{
			reply($"Ask Claude to build: /mcp build me a small wooden house to my right{Host.EditorHint}", ChatColors.Info);
			reply("  /mcp undo  take back Claude's last request (/mcp undo step: one build)     /mcp stop  stop Claude mid-request", ChatColors.Info);
			reply("  /mcp new  start a fresh conversation     /mcp status  what's running", ChatColors.Info);
		}

		private static void Status(Action<string, Color> reply)
		{
			if (CommandListener.IsRunning)
				reply($"Listener running on 127.0.0.1:{CommandListener.Port}. Undo steps: {UndoStack.Count}.", ChatColors.Ok);
			else
				reply($"Listener not running: {CommandListener.LastError ?? "unknown error"}. Check {Host.LogWhere}.", ChatColors.Error);

			if (ClaudeBridge.IsRunning)
				reply($"Claude: working ({ClaudeBridge.RunningSeconds:0} s so far). /mcp stop stops it.", ChatColors.Info);
			else
				reply($"Claude: idle, {(ClaudeBridge.HasConversation ? "a conversation is open (/mcp new starts fresh)" : "no conversation yet")}.", ChatColors.Info);
		}
	}
}
