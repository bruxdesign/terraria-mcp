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

		[DefaultValue(true)]
		public bool ShowSteps;

		[Range(1, 30)]
		[DefaultValue(10)]
		public int TimeoutMinutes;
	}
}
