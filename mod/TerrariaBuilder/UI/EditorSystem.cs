using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent.UI.States;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Gamepad;
using TerrariaBuilder.UI.Text;

namespace TerrariaBuilder.UI
{
	// Shows the request editor, its hotkey, and the saved draft. Client only; everything is
	// released on unload so a Build + Reload doesn't keep the old mod in memory.
	//
	// The draft lives in Documents\My Games\Terraria\tModLoader\TerrariaBuilder\draft.txt. It's
	// saved when the editor closes, a couple of seconds after you stop typing, and on unload, so it
	// survives Build + Reload and quitting the game.
	public class EditorSystem : ModSystem
	{
		internal static UserInterface Interface;
		internal static RequestEditorState State;
		internal static ModKeybind OpenKey;
		internal static RequestHistory History;

		private static int _savedVersion = -1;
		private static double _changedAt;
		private static int _lastSeenVersion = -1;
		private static bool _saveFailedLogged;

		public static bool IsOpen => Interface?.CurrentState != null;

		private static string DraftPath => Path.Combine(Main.SavePath, "TerrariaBuilder", "draft.txt");

		public override void Load()
		{
			// No default key: pick one in Settings > Controls ("Open Claude request editor").
			OpenKey = KeybindLoader.RegisterKeybind(Mod, "OpenEditor", Keys.None);
			if (Main.dedServ)
				return;
			Interface = new UserInterface();
			State = new RequestEditorState();
			State.Activate();
			History = new RequestHistory();
			LoadDraft();
			LoadHistory();
		}

		public override void Unload()
		{
			SaveDraft();
			Close();
			Interface = null;
			State = null;
			History = null;
			OpenKey = null;
			_savedVersion = _lastSeenVersion = -1;
		}

		public override void OnWorldUnload() => Close();

		public static void Open(string text = null)
		{
			if (Interface == null || Main.netMode != NetmodeID.SinglePlayer)
				return;
			if (text != null)
				State.Buffer.SetText(text);
			State.WaitForRelease = true;
			State.ResetGamepad();
			Main.clrInput();
			Interface.SetState(State);
		}

		public static void Close()
		{
			bool wasOpen = Interface?.CurrentState != null;
			if (wasOpen)
				Interface.SetState(null);
			if (State != null && Main.CurrentInputTextTakerOverride == State)
				Main.CurrentInputTextTakerOverride = null;
			if (wasOpen && !Main.dedServ && Main.instance != null) {
				// Switch the game's text input back off now; nothing else would while chat is closed.
				PlayerInput.WritingText = false;
				Main.instance.HandleIME();
			}
			SaveDraft();
		}

		public override void UpdateUI(GameTime gameTime)
		{
			if (!IsOpen)
				return;
			Interface.Update(gameTime);

			// Save a couple of seconds after the last change.
			int v = State.Buffer.Version;
			if (v != _lastSeenVersion) {
				_lastSeenVersion = v;
				_changedAt = Main.GlobalTimeWrappedHourly;
			}
			else if (v != _savedVersion && Main.GlobalTimeWrappedHourly - _changedAt > 2) {
				SaveDraft();
			}
		}

		public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
		{
			int at = layers.FindIndex(l => l.Name == "Vanilla: Mouse Text");
			if (at < 0)
				return;
			layers.Insert(at, new LegacyGameInterfaceLayer("TerrariaBuilder: Request Editor", () => {
				if (IsOpen)
					Interface.Draw(Main.spriteBatch, new GameTime());
				return true;
			}, InterfaceScaleType.UI));
		}

		private void LoadDraft()
		{
			try {
				if (File.Exists(DraftPath))
					State.Buffer.SetText(File.ReadAllText(DraftPath));
				_savedVersion = State.Buffer.Version;
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				Mod.Logger.Warn($"Request editor: couldn't read the draft ({DraftPath}): {e.Message}");
			}
		}

		// ---------- request history ----------

		// The last 20 requests sent from the editor, newest first, in history.json next to the draft,
		// so a long brief isn't lost if the build fails and can be recalled, edited and resent.
		private static string HistoryPath => Path.Combine(Main.SavePath, "TerrariaBuilder", "history.json");
		private static string OldLastRequestPath => Path.Combine(Main.SavePath, "TerrariaBuilder", "last-request.txt");

		private void LoadHistory()
		{
			try {
				if (File.Exists(HistoryPath)) {
					var entries = new List<RequestHistory.Entry>();
					if (JsonNode.Parse(File.ReadAllText(HistoryPath)) is JsonArray array) {
						foreach (JsonNode n in array) {
							string text = (string)n?["text"];
							DateTime sent = DateTime.TryParse((string)n?["sent"], out DateTime t) ? t : DateTime.MinValue;
							if (text != null)
								entries.Add(new RequestHistory.Entry(sent, text));
						}
					}
					History.Load(entries);
				}
				else if (File.Exists(OldLastRequestPath)) {
					// E3 kept only the last request; bring it into the history once.
					History.Add(TextBuffer.Normalize(File.ReadAllText(OldLastRequestPath)), File.GetLastWriteTime(OldLastRequestPath));
					SaveHistory();
				}
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException) {
				Mod.Logger.Warn($"Request editor: couldn't read the request history ({HistoryPath}): {e.Message}");
			}
		}

		// Called when a request is sent from the editor.
		public static void RecordSent(string text)
		{
			History?.Add(text, DateTime.Now);
			SaveHistory();
		}

		private static void SaveHistory()
		{
			if (History == null)
				return;
			var array = new JsonArray();
			foreach (RequestHistory.Entry e in History.Entries)
				array.Add(new JsonObject { ["sent"] = e.Sent.ToString("s"), ["text"] = e.Text });
			try {
				Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath));
				File.WriteAllText(HistoryPath, array.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				ModContent.GetInstance<TerrariaBuilder>().Logger.Warn($"Request editor: couldn't save the request history: {e.Message}");
			}
		}

		// ---------- on-screen keyboard (controller) ----------

		// Edits the request with the game's on-screen keyboard, the one it uses for signs on a
		// controller. The editor hides while it's up and comes back afterwards, with the typed
		// text (Submit) or unchanged (Cancel). It has no key for line breaks; ones already in the
		// text are kept.
		public static void OpenVirtualKeyboard()
		{
			if (State == null || !IsOpen)
				return;
			string text = State.Buffer.Text;
			Close();
			var keyboard = new UIVirtualKeyboard("Ask Claude: describe what to build", text,
				submitted => {
					State?.Buffer.ReplaceAll(submitted);
					IngameFancyUI.Close();
					Open();
				},
				() => {
					IngameFancyUI.Close();
					Open();
				},
				0, true);
			keyboard.SetMaxInputLength(TextBuffer.DefaultMaxLength);
			IngameFancyUI.OpenUIState(keyboard);
			UILinkPointNavigator.GoToDefaultPage(1);   // put the controller focus on the keyboard, as the game does
		}

		// Writes to a temporary file and swaps it in, so a crash mid-save can't leave half a draft.
		// A failure (e.g. another program holding the file) is logged once and retried on the next save.
		private static void SaveDraft()
		{
			if (State == null || State.Buffer.Version == _savedVersion)
				return;
			try {
				Directory.CreateDirectory(Path.GetDirectoryName(DraftPath));
				string text = State.Buffer.Text.Replace("\n", Environment.NewLine);
				string tmp = DraftPath + ".tmp";
				File.WriteAllText(tmp, text);
				try {
					File.Move(tmp, DraftPath, overwrite: true);
				}
				catch (UnauthorizedAccessException) {
					// A file-sync app or antivirus can briefly lock the file and refuse the rename
					// (tModLoader's own settings save hits the same thing in this folder);
					// write the file directly instead.
					File.WriteAllText(DraftPath, text);
					File.Delete(tmp);
				}
				_savedVersion = State.Buffer.Version;
				_saveFailedLogged = false;
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				if (!_saveFailedLogged)
					ModContent.GetInstance<TerrariaBuilder>().Logger.Warn($"Request editor: couldn't save the draft ({DraftPath}): {e.Message}");
				_saveFailedLogged = true;
			}
		}
	}

	// The hotkey, and no character controls while the editor is open. The game's "typing" flag only
	// blocks the keyboard; with a controller, buttons would still jump, use items or switch the
	// hotbar, so they're cleared here too.
	public class EditorPlayer : ModPlayer
	{
		public override void ProcessTriggers(TriggersSet triggersSet)
		{
			if (EditorSystem.OpenKey?.JustPressed == true && !EditorSystem.IsOpen)
				EditorSystem.Open();
		}

		public override void SetControls()
		{
			if (!EditorSystem.IsOpen)
				return;
			Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
			Player.controlJump = Player.controlUseItem = Player.controlUseTile = Player.controlThrow = false;
			Player.controlInv = Player.controlHook = Player.controlTorch = Player.controlMount = false;
			Player.controlQuickHeal = Player.controlQuickMana = Player.controlMap = Player.controlSmart = false;
			PlayerInput.Triggers.JustPressed.Reset();
			PlayerInput.Triggers.Current.Reset();
		}
	}
}
