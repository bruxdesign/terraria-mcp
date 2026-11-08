using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.UI.Elements;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using TerrariaBuilder.UI.Text;

namespace TerrariaBuilder.UI
{
	// The request editor window: a title, the text area with its scroll bar, and a footer with the
	// character count and key hints. The text and its editing live in Buffer (UI/Text/TextBuffer.cs).
	internal class RequestEditorState : UIState
	{
		public readonly TextBuffer Buffer = new();
		public readonly List<string> Events = new();   // recent notable input, readable with editor_state
		internal bool WaitForRelease;

		private EditorTextArea _area;
		private UIText _counter;
		private string _flash;
		private double _flashUntil;

		public override void OnInitialize()
		{
			var panel = new UIPanel();
			panel.Width.Set(0, 0.6f);
			panel.Height.Set(0, 0.6f);
			panel.MinWidth.Set(560, 0);
			panel.MinHeight.Set(320, 0);
			panel.HAlign = 0.5f;
			panel.VAlign = 0.45f;
			panel.SetPadding(12);
			panel.BackgroundColor = new Color(33, 43, 79) * 0.97f;
			Append(panel);

			panel.Append(new UIText("Ask Claude", 1f));
			var closeHint = new UIText("Esc closes · your draft is kept", 0.8f) { HAlign = 1f, TextColor = new Color(170, 170, 190) };
			closeHint.Top.Set(4, 0);
			panel.Append(closeHint);

			var scrollbar = new UIScrollbar();
			scrollbar.Top.Set(36, 0);
			scrollbar.Height.Set(-36 - 34, 1f);
			scrollbar.HAlign = 1f;
			panel.Append(scrollbar);

			_area = new EditorTextArea(this, scrollbar);
			_area.Top.Set(30, 0);
			_area.Width.Set(-26, 1f);
			_area.Height.Set(-30 - 28, 1f);
			panel.Append(_area);

			_counter = new UIText("", 0.8f) { VAlign = 1f };
			panel.Append(_counter);
			var keys = new UIText("Enter: new line · Shift+arrows: select · Ctrl+Z: undo · Ctrl+Enter: send (coming next)", 0.75f) {
				HAlign = 1f, VAlign = 1f, TextColor = new Color(150, 150, 170),
			};
			keys.Top.Set(-2, 0);
			panel.Append(keys);
		}

		// Claim the keyboard and mouse in Update, not only while drawing: the game resets
		// WritingText at the start of each update and the chat drawing code calls HandleIME every
		// frame, so a flag set only while drawing makes text input flicker and drop letters (E1).
		internal static int UpdateCalls;   // diagnostics, readable with editor_state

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
		}

		// A short message in the footer (e.g. "the limit is 8,000 characters").
		public void Flash(string message)
		{
			_flash = message;
			_flashUntil = Main.GlobalTimeWrappedHourly + 2.5;
		}

		public void Note(string e)
		{
			Events.Add($"{DateTime.Now:HH:mm:ss} {e}");
			if (Events.Count > 40)
				Events.RemoveAt(0);
		}
	}
}
