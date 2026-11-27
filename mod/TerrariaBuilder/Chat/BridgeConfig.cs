using System.ComponentModel;
using Terraria.ModLoader.Config;

namespace TerrariaBuilder.Chat
{
	// Settings for the /mcp chat bridge (Settings -> Mod Configuration -> Terraria Builder).
	// Saved by tModLoader in ModConfigs\TerrariaBuilder_BridgeConfig.json.
	public class BridgeConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		// Empty: use %USERPROFILE%\.local\bin\claude.exe, then claude.exe on PATH.
		[DefaultValue("")]
		public string ClaudePath;

		[DefaultValue(@"C:\projects\terraria-builder\mcp-server\.venv\Scripts\python.exe")]
		public string McpServerPython;

		// Empty: Claude Code's default model for this account.
		[DefaultValue("")]
		public string Model;

		// Empty: Claude Code's default. Otherwise low, medium, high, xhigh or max.
		// Medium: in the phase 7 speed pass, a watchtower took 60 s at medium vs 100 s at the
		// default, with similar quality; Sonnet took 24 s but built plainer and didn't check its work.
		[DefaultValue("medium")]
		public string Effort;

		[DefaultValue(DefaultStyle)]
		public string BuildStyle;

		[DefaultValue(true)]
		public bool ShowSteps;

		public const string DefaultStyle =
			"medieval: gray or stone brick walls with dark wood trim and beams, steep sloped roofs in red " +
			"or dark brick, glass windows, wooden doors, platforms for upper floors, and torches or lanterns inside.";

		[Range(1, 30)]
		[DefaultValue(10)]
		public int TimeoutMinutes;

		// give_items: off unless the player turns it on, since it's a cheat and can't be undone.
		[DefaultValue(false)]
		public bool AllowGiveItems;
	}
}
