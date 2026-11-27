namespace TerrariaBuilder.Chat
{
	// Settings for the /mcp chat bridge. Each host fills them in from its own place: the mod from
	// its Mod Configuration (BridgeConfig), the TShock plugin from a JSON file. Host.BridgeSettings
	// gives the current ones; Host.SettingsWhere says where a player can change them.
	internal sealed class BridgeSettings
	{
		public const string DefaultStyle =
			"medieval: gray or stone brick walls with dark wood trim and beams, steep sloped roofs in red " +
			"or dark brick, glass windows, wooden doors, platforms for upper floors, and torches or lanterns inside.";

		public const string DefaultPython = @"C:\projects\terraria-builder\mcp-server\.venv\Scripts\python.exe";

		// Empty: use %USERPROFILE%\.local\bin\claude.exe, then claude.exe on PATH.
		public string ClaudePath { get; set; } = "";

		// The Python that runs the Terraria Builder MCP server (terraria_builder_mcp installed).
		public string McpServerPython { get; set; } = DefaultPython;

		// Empty: Claude Code's default model for this account.
		public string Model { get; set; } = "";

		// Empty: Claude Code's default. Otherwise low, medium, high, xhigh or max.
		public string Effort { get; set; } = "medium";

		public string BuildStyle { get; set; } = DefaultStyle;

		// Post Claude's progress lines in chat while it works.
		public bool ShowSteps { get; set; } = true;

		// 1 to 30.
		public int TimeoutMinutes { get; set; } = 10;
	}
}
