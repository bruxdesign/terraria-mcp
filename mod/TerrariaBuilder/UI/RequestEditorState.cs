using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.UI.Elements;
using Terraria.GameInput;
using Terraria.UI;
using TerrariaBuilder.Chat;
using TerrariaBuilder.UI.Text;

namespace TerrariaBuilder.UI
{
	// The request editor window: a title, the text area with its scroll bar, a line with the
	// character count and key hints, and a bottom bar with Claude's status and the New, Clear and
	// Send (Stop while Claude works) buttons. The text and its editing live in Buffer.
	internal class RequestEditorState : UIState
	{
		public readonly TextBuffer Buffer = new();
		public readonly List<string> Events = new();   // recent notable input, readable with editor_state
		internal bool WaitForRelease;

		private EditorTextArea _area;
		private UIText _counter, _status;
		private UITextPanel<string> _send, _new, _clear;
		private string _flash;
		private double _flashUntil;

		internal static int UpdateCalls;   // diagnostics, readable with editor_state

		public override void OnInitialize()
		{
			var panel = new UIPanel();
			panel.Width.Set(0, 0.6f);
			panel.Height.Set(0, 0.62f);
			panel.MinWidth.Set(620, 0);
			panel.MinHeight.Set(360, 0);
			panel.HAlign = 0.5f;
			panel.VAlign = 0.45f;
			panel.SetPadding(12);
			panel.BackgroundColor = new Color(33, 43, 79) * 0.97f;
			Append(panel);

			panel.Append(new UIText("Ask Claude", 1f));
			var closeHint = new UIText("Esc closes · your draft is kept", 0.8f) { HAlign = 1f, TextColor = new Color(170, 170, 190) };
			closeHint.Top.Set(4, 0);
			panel.Append(closeHint);

			const float top = 30, bottom = 72;   // room for the title, and for the two rows under the text
			var scrollbar = new UIScrollbar();
			scrollbar.Top.Set(top + 6, 0);
			scrollbar.Height.Set(-(top + 6) - bottom - 6, 1f);
			scrollbar.HAlign = 1f;
			panel.Append(scrollbar);

			_area = new EditorTextArea(this, scrollbar);
			_area.Top.Set(top, 0);
			_area.Width.Set(-26, 1f);
			_area.Height.Set(-top - bottom, 1f);
			panel.Append(_area);

			// Row 1: character count, key hints.
			_counter = new UIText("", 0.8f) { VAlign = 1f };
			_counter.Top.Set(-44, 0);
			panel.Append(_counter);
			var keys = new UIText("Enter: new line · Ctrl+Enter: send · Ctrl+Z: undo · Shift+arrows: select", 0.75f) {
				HAlign = 1f, VAlign = 1f, TextColor = new Color(150, 150, 170),
			};
			keys.Top.Set(-45, 0);
			panel.Append(keys);

			// Row 2: Claude's status, buttons.
			_status = new UIText("", 0.85f) { VAlign = 1f };
			_status.Top.Set(-6, 0);
			panel.Append(_status);

			_send = Button("Send", 110, 0, (_, _) => SendOrStop());
			_clear = Button("Clear", 90, 118, (_, _) => Clear());
			_new = Button("New", 90, 216, (_, _) => NewConversation());
			panel.Append(_send);
			panel.Append(_clear);
			panel.Append(_new);
		}

		private static UITextPanel<string> Button(string label, float width, float fromRight, UIElement.MouseEvent onClick)
		{
			var b = new UITextPanel<string>(label, 0.85f) { HAlign = 1f, VAlign = 1f };
			b.Width.Set(width, 0);
			b.Height.Set(30, 0);
			b.Left.Set(-fromRight, 0);
			b.SetPadding(4);
			b.OnLeftClick += onClick;
			b.OnMouseOver += (_, el) => ((UIPanel)el).BackgroundColor = new Color(73, 94, 171);
			b.OnMouseOut += (_, el) => ((UIPanel)el).BackgroundColor = new Color(63, 82, 151) * 0.8f;
			return b;
		}

		// ---------- actions ----------

		// The button: Send, or Stop while Claude is working. Ctrl+Enter only ever sends, so a
		// keyboard habit can't stop a build in progress.
		public void SendOrStop(bool fromKeyboard = false)
		{
			if (ClaudeBridge.IsRunning) {
				if (fromKeyboard) {
					Flash("Claude is still working; wait, or click Stop");
					return;
				}
				ClaudeBridge.Stop();
				Flash("stopping Claude...");
				return;
			}
			string text = Buffer.Text;
			string error = AskClaude.Send(text);
			if (error != null) {
				Flash(error);
				Note($"send refused: {error}");
				return;
			}
			Note($"sent {text.Length:N0} characters");
			EditorSystem.SaveLastRequest(text);
			// Clear as an edit, not SetText, so Ctrl+Z brings the request back if you need it.
			Buffer.SelectAll();
			Buffer.DeleteSelection();
			EditorSystem.Close();
		}

		private void Clear()
		{
			if (Buffer.Length == 0)
				return;
			Buffer.SelectAll();
			Buffer.DeleteSelection();
			Flash("cleared (Ctrl+Z brings it back)");
		}

		private void NewConversation()
		{
			string why = ClaudeBridge.NewConversation();
			Flash(why ?? "the next request starts a fresh conversation");
		}

		// ---------- every frame ----------

		// Claim the keyboard and mouse in Update as well as while drawing (see E1/E2 in the plan).
		public override void Update(GameTime gameTime)
		{
			UpdateCalls++;
			base.Update(gameTime);
			PlayerInput.WritingText = true;
			Main.CurrentInputTextTakerOverride = this;
			Main.LocalPlayer.mouseInterface = true;
			PlayerInput.LockVanillaMouseScroll("TerrariaBuilder/RequestEditor");

			int len = Buffer.Length;
			string counter = $"{len:N0} / {Buffer.MaxLength:N0} characters";
			Color color = len >= Buffer.MaxLength ? new Color(255, 110, 110) : len >= Buffer.MaxLength * 0.9 ? new Color(255, 190, 90) : new Color(200, 200, 215);
			if (Buffer.HitLimit) {
				Flash($"the limit is {Buffer.MaxLength:N0} characters");
				Buffer.HitLimit = false;
			}
			if (_flash != null && Main.GlobalTimeWrappedHourly < _flashUntil) {
				counter += $"  ·  {_flash}";
				color = new Color(255, 190, 90);
			}
			_counter.SetText(counter);
			_counter.TextColor = color;

			bool working = ClaudeBridge.IsRunning;
			if (working) {
				_status.SetText($"Claude: working ({ClaudeBridge.RunningSeconds:0} s)");
				_status.TextColor = new Color(225, 170, 255);
			}
			else {
				_status.SetText(ClaudeBridge.HasConversation ? "Claude: idle · conversation open" : "Claude: idle · new conversation");
				_status.TextColor = new Color(200, 200, 215);
			}
			_send.SetText(working ? "Stop" : "Send");
			_send.TextColor = working || len > 0 ? Color.White : new Color(130, 130, 150);
			_new.TextColor = !working && ClaudeBridge.HasConversation ? Color.White : new Color(130, 130, 150);
			_clear.TextColor = len > 0 ? Color.White : new Color(130, 130, 150);
		}

		// A short message after the character count (e.g. "the limit is 8,000 characters").
		public void Flash(string message)
		{
			_flash = message;
			_flashUntil = Main.GlobalTimeWrappedHourly + 3;
		}

		public void Note(string e)
		{
			Events.Add($"{DateTime.Now:HH:mm:ss} {e}");
			if (Events.Count > 40)
				Events.RemoveAt(0);
		}
	}
}
