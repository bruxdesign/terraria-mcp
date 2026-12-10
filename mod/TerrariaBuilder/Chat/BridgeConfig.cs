using System.ComponentModel;
using Terraria.ModLoader.Config;

namespace TerrariaBuilder.Chat
{
	// Settings for the /mcp chat bridge (Settings -> Mod Configuration -> Terraria Builder).
	// Saved by tModLoader in ModConfigs\TerrariaBuilder_BridgeConfig.json. The bridge itself
	// reads them as BridgeSettings, which the TShock plugin fills in from its own file.
	public class BridgeConfig : ModConfig
	{
		public override ConfigScope Mode => ConfigScope.ClientSide;

		// Empty: use %USERPROFILE%\.local\bin\claude.exe, then claude.exe on PATH.
		[DefaultValue("")]
		public string ClaudePath;

		[DefaultValue(BridgeSettings.DefaultPython)]
		public string McpServerPython;

		// Empty: Claude Code's default model for this account.
		[DefaultValue("")]
		public string Model;

		// Empty: Claude Code's default. Otherwise low, medium, high, xhigh or max.
		// Medium: in the phase 7 speed pass, a watchtower took 60 s at medium vs 100 s at the
		// default, with similar quality; Sonnet took 24 s but built plainer and didn't check its work.
		[DefaultValue("medium")]
		public string Effort;

		[DefaultValue(BridgeSettings.DefaultStyle)]
		public string BuildStyle;

		[DefaultValue(true)]
		public bool ShowSteps;

		[Range(1, 30)]
		[DefaultValue(10)]
		public int TimeoutMinutes;

		// give_items: off unless the player turns it on, since it's a cheat and can't be undone.
		[DefaultValue(false)]
		public bool AllowGiveItems;

		internal BridgeSettings ToSettings() => new() {
			ClaudePath = ClaudePath,
			McpServerPython = McpServerPython,
			Model = Model,
			Effort = Effort,
			BuildStyle = BuildStyle,
			ShowSteps = ShowSteps,
			TimeoutMinutes = TimeoutMinutes,
		};
	}
}
