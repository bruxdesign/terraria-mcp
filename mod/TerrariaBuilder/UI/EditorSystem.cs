using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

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
			LoadDraft();
		}

		public override void Unload()
		{
			SaveDraft();
			Close();
			Interface = null;
			State = null;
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

		// Keeps the request you last sent in last-request.txt next to the draft, so a long brief
		// isn't lost if the build fails (in the editor, Ctrl+Z after sending also brings it back).
		public static void SaveLastRequest(string text)
		{
			try {
				string path = Path.Combine(Path.GetDirectoryName(DraftPath), "last-request.txt");
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				File.WriteAllText(path, text.Replace("\n", Environment.NewLine));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				ModContent.GetInstance<TerrariaBuilder>().Logger.Warn($"Request editor: couldn't save the last request: {e.Message}");
			}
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
					// A file-sync app can refuse the rename (tModLoader's own settings save hits the
					// same thing in this folder); write the file directly instead.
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

	// The hotkey. ProcessTriggers doesn't run while the editor has the keyboard, so it only opens it.
	public class EditorPlayer : ModPlayer
	{
		public override void ProcessTriggers(TriggersSet triggersSet)
		{
			if (EditorSystem.OpenKey?.JustPressed == true && !EditorSystem.IsOpen)
				EditorSystem.Open();
		}
	}
}
