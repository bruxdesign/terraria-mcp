using System.Text.Json.Nodes;
using Terraria;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.UI
{
	// Listener commands for checking the request editor (not MCP tools): open it with text,
	// read back its state. tModLoader only; the TShock plugin has no editor.
	internal static class EditorCommands
	{
		// False if it isn't an editor command.
		public static bool TryHandle(string cmd, Args args, out CommandResult result)
		{
			result = cmd switch {
				"editor_open" => CommandRouter.OnMain(() => {
					EditorSystem.Open(args.Str("text"));
					return CommandResult.Success(EditorSystem.IsOpen ? "opened" : "not available");
				}),
				"editor_state" => CommandRouter.OnMain(EditorState),
				_ => default,
			};
			return cmd is "editor_open" or "editor_state";
		}

		private static CommandResult EditorState()
		{
			var s = EditorSystem.State;
			if (s == null)
				return CommandResult.Fail("the editor isn't available");
			var events = new JsonArray();
			foreach (string e in s.Events)
				events.Add(e);
			var b = s.Buffer;
			return CommandResult.Success(new JsonObject {
				["open"] = EditorSystem.IsOpen,
				["cursor"] = b.Cursor,
				["selection"] = b.HasSelection ? $"{b.SelectionStart}-{b.SelectionEnd}" : null,
				["length"] = b.Length,
				["text"] = b.Text,
				["can_undo"] = b.CanUndo,
				["can_redo"] = b.CanRedo,
				["events"] = events,
				["draw_calls"] = EditorTextArea.DrawCalls,
				["keyboard_calls"] = EditorTextArea.KeyboardCalls,
				["update_calls"] = RequestEditorState.UpdateCalls,
				["last_path"] = EditorTextArea.LastPath,
				["ime"] = EditorTextArea.ImeState,
				["has_focus"] = Main.hasFocus,
				["wait_for_release"] = s.WaitForRelease,
				["writing_text"] = Terraria.GameInput.PlayerInput.WritingText,
				["chat_open"] = Main.drawingPlayerChat,
				["inventory_open"] = Main.playerInventory,
				["in_menu"] = Main.ingameOptionsWindow,
				["player_velocity"] = $"{Players.Builder.velocity.X:0.0}, {Players.Builder.velocity.Y:0.0}",
				["selected_slot"] = Players.Builder.selectedItem,
			});
		}
	}
}
