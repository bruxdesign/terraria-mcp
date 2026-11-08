using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ModLoader;
using TerrariaBuilder.Building;
using TerrariaBuilder.World;

namespace TerrariaBuilder.Bridge
{
	// Turns one request line into one response line.
	internal static class CommandRouter
	{
		public static string Handle(string line)
		{
			JsonObject request;
			try {
				request = JsonNode.Parse(line) as JsonObject;
			}
			catch (JsonException) {
				return Respond(null, CommandResult.Fail("request isn't valid JSON"));
			}
			if (request == null)
				return Respond(null, CommandResult.Fail("request must be a JSON object"));

			JsonNode id = request["id"]?.DeepClone();
			string cmd = request["cmd"] is JsonValue v && v.TryGetValue(out string s) ? s : null;
			if (cmd == null)
				return Respond(id, CommandResult.Fail("missing \"cmd\""));

			var args = new Args(request["args"] as JsonObject);

			CommandResult result = cmd switch {
				// Doesn't touch the game, so it answers even from the main menu.
				"ping" => CommandResult.Success("pong"),
				"status" => OnMain(Status),
				"say" => Say(args),
				"get_context" => OnMain(ContextCommand.Run),
				"read_area" => AreaReader.Run(args),
				"render_area" => AreaRenderer.Run(args),
				"set_tiles" => BuildCommands.SetTiles(args),
				"clear_area" => BuildCommands.ClearArea(args),
				"place_walls" => BuildCommands.PlaceWalls(args),
				"paint_area" => BuildCommands.PaintArea(args),
				"place_blueprint" => BuildCommands.PlaceBlueprint(args),
				"lookup_items" => LookupCommand.Run(args),
				"place_furniture" => BuildCommands.PlaceFurniture(args),
				"check_housing" => HousingCommand.Run(args),
				"place_liquid" => BuildCommands.PlaceLiquid(args),
				"undo_last" => BuildCommands.UndoLast(),
				_ => CommandResult.Fail($"unknown command \"{cmd}\""),
			};
			return Respond(id, result);
		}

		// Runs a command on the game's main thread.
		public static CommandResult OnMain(Func<CommandResult> work) =>
			MainThread.TryRun(work, out CommandResult result, out string error) ? result : CommandResult.Fail(error);

		private static string Respond(JsonNode id, CommandResult result)
		{
			var response = new JsonObject { ["id"] = id, ["ok"] = result.Ok };
			if (result.Ok)
				response["result"] = result.Value;
			else
				response["error"] = result.Error;
			return response.ToJsonString();
		}

		private static CommandResult Status() => CommandResult.Success(new JsonObject {
			["in_world"] = !Main.gameMenu,
			["world"] = Main.gameMenu ? null : Main.worldName,
			["paused"] = Main.gamePaused,
			["undo_steps"] = UndoStack.Count,
			["mod_version"] = ModContent.GetInstance<TerrariaBuilder>().Version.ToString(),
		});

		private static CommandResult Say(Args args)
		{
			string text = args.Str("text");
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (string.IsNullOrWhiteSpace(text))
				return CommandResult.Fail("\"text\" is empty");
			if (text.Length > 500)
				text = text[..500];

			return OnMain(() => {
				if (Main.gameMenu)
					return CommandResult.Fail(WorldQuery.NotInWorld);
				Main.NewText($"[Claude] {text}", ChatColors.Claude);
				return CommandResult.Success("ok");
			});
		}
	}
}
