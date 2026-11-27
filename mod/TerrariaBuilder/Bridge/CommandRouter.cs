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
				"set_wires" => BuildCommands.SetWires(args),
				"trigger" => Trigger.Run(args),
				"give_items" => GiveItems.Run(args),
				// Request editor checks (not MCP tools): open it with text, read back its state.
				"editor_open" => OnMain(() => {
					UI.EditorSystem.Open(args.Str("text"));
					return CommandResult.Success(UI.EditorSystem.IsOpen ? "opened" : "not available");
				}),
				"editor_state" => OnMain(EditorState),
				// Test helper (not an MCP tool): tile entities in an area, e.g. logic sensors.
				"tile_entities" => OnMain(() => TileEntitiesIn(args)),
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

		private static CommandResult TileEntitiesIn(Args args)
		{
			int x = args.Int("x"), y = args.Int("y"), w = args.Int("width", 1, 1000), h = args.Int("height", 1, 1000);
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			var list = new JsonArray();
			foreach (var kv in Terraria.DataStructures.TileEntity.ByPosition) {
				if (kv.Key.X < x || kv.Key.X >= x + w || kv.Key.Y < y || kv.Key.Y >= y + h)
					continue;
				var entry = new JsonObject { ["x"] = kv.Key.X, ["y"] = kv.Key.Y, ["type"] = kv.Value.GetType().Name, ["id"] = kv.Value.ID };
				if (kv.Value is Terraria.GameContent.Tile_Entities.TELogicSensor sensor) {
					entry["check"] = sensor.logicCheck.ToString();
					entry["on"] = sensor.On;
				}
				list.Add(entry);
			}
			return CommandResult.Success(new JsonObject { ["entities"] = list });
		}

		private static CommandResult EditorState()
		{
			var s = UI.EditorSystem.State;
			if (s == null)
				return CommandResult.Fail("the editor isn't available");
			var events = new JsonArray();
			foreach (string e in s.Events)
				events.Add(e);
			var b = s.Buffer;
			return CommandResult.Success(new JsonObject {
				["open"] = UI.EditorSystem.IsOpen,
				["cursor"] = b.Cursor,
				["selection"] = b.HasSelection ? $"{b.SelectionStart}-{b.SelectionEnd}" : null,
				["length"] = b.Length,
				["text"] = b.Text,
				["can_undo"] = b.CanUndo,
				["can_redo"] = b.CanRedo,
				["events"] = events,
				["draw_calls"] = UI.EditorTextArea.DrawCalls,
				["keyboard_calls"] = UI.EditorTextArea.KeyboardCalls,
				["update_calls"] = UI.RequestEditorState.UpdateCalls,
				["last_path"] = UI.EditorTextArea.LastPath,
				["ime"] = UI.EditorTextArea.ImeState,
				["has_focus"] = Main.hasFocus,
				["wait_for_release"] = s.WaitForRelease,
				["writing_text"] = Terraria.GameInput.PlayerInput.WritingText,
				["chat_open"] = Main.drawingPlayerChat,
				["inventory_open"] = Main.playerInventory,
				["in_menu"] = Main.ingameOptionsWindow,
				["player_velocity"] = $"{Main.LocalPlayer.velocity.X:0.0}, {Main.LocalPlayer.velocity.Y:0.0}",
				["selected_slot"] = Main.LocalPlayer.selectedItem,
			});
		}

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
