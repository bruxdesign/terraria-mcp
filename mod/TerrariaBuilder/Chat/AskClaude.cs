using Terraria;
using Terraria.ID;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.UI.Text;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Chat
{
	// Sends a request to Claude: the one path for both "/mcp <request>" in chat and the request
	// editor's Send. Checks, starts the bridge, and echoes the request in chat. Main thread.
	internal static class AskClaude
	{
		public const int MaxLength = TextBuffer.DefaultMaxLength;   // 8,000 characters

		// Returns null if Claude started, otherwise the reason it didn't (nothing is posted then).
		public static string Send(string request)
		{
			request = (request ?? "").Trim();
			if (request.Length == 0)
				return "there's nothing to send";
			if (request.Length > MaxLength)
				return $"that request is {request.Length:N0} characters; the limit is {MaxLength:N0}";
			if (!Host.IsSinglePlayer)
				return "asking Claude from the game only works in single-player for now";
			if (!CommandListener.IsRunning)
				return $"the mod's listener isn't running, so Claude can't reach the world ({CommandListener.LastError ?? "unknown error"})";

			bool followUp = ClaudeBridge.HasConversation;
			string error = ClaudeBridge.Start(request);
			if (error != null)
				return error;

			Host.Post($"You asked Claude: {Echo(request)}", ChatColors.Dim);
			Host.Post(followUp ? "Claude is on it (continuing the conversation; /mcp new starts fresh)..." : "Claude is on it...", ChatColors.Info);
			return null;
		}

		// The first line, shortened, plus the length when there's more.
		private static string Echo(string request)
		{
			int nl = request.IndexOf('\n');
			string first = nl < 0 ? request : request[..nl].TrimEnd();
			bool more = nl >= 0 || first.Length > 90;
			if (first.Length > 90)
				first = first[..87].TrimEnd() + "...";
			else if (more)
				first += " ...";
			return more ? $"{first} ({request.Length:N0} characters)" : first;
		}
	}
}
