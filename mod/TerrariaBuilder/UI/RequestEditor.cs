using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI.Elements;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;

namespace TerrariaBuilder.UI
{
	// E1 spike: a bare multi-line text box that proves editing at a cursor works with the game's
	// own text input. The text is kept in two parts around the cursor; only the part BEFORE the
	// cursor goes through Main.GetInputText (which types, backspaces and pastes at the end of a
	// string), so all of that lands at the cursor. Arrow keys, Home, End and Delete are handled here.
	// It also records what each key combination did (Events), readable over the listener with
	// editor_state, to answer the spike's questions.
	internal class RequestEditorState : UIState
	{
		public string Before = "";
		public string After = "";
		public string Text => Before + After;
		public readonly List<string> Events = new();

		private EditorTextArea _area;
		internal bool WaitForRelease;

		public override void OnInitialize()
		{
			var panel = new UIPanel();
			panel.Width.Set(0, 0.6f);
			panel.Height.Set(0, 0.5f);
			panel.HAlign = 0.5f;
			panel.VAlign = 0.4f;
			panel.BackgroundColor = new Color(33, 43, 79) * 0.95f;
			Append(panel);

			var title = new UIText("Ask Claude  (E1 spike: type, paste, arrows; Esc closes)", 0.9f);
			panel.Append(title);

			_area = new EditorTextArea(this);
			_area.Top.Set(30, 0);
			_area.Width.Set(0, 1f);
			_area.Height.Set(-30, 1f);
			panel.Append(_area);
		}

		// Claim the keyboard in Update, not only while drawing. The game resets WritingText at the
		// start of each update, and the chat drawing code calls HandleIME every frame; if the flag
		// is only set while we draw, text input gets switched off and on every frame and typed
		// letters are lost (keys like Backspace and Esc still get through). The game's own search
		// bar sets it in Update for the same reason.
		public override void Update(GameTime gameTime)
		{
			base.Update(gameTime);
			PlayerInput.WritingText = true;
			Main.CurrentInputTextTakerOverride = this;
			Main.LocalPlayer.mouseInterface = true;
		}

		public void Note(string e)
		{
			Events.Add($"{DateTime.Now:HH:mm:ss} {e}");
			if (Events.Count > 40)
				Events.RemoveAt(0);
			ModContent.GetInstance<TerrariaBuilder>().Logger.Info($"Editor spike: {e}");
		}

		public void SetText(string text)
		{
			Before = text ?? "";
			After = "";
		}

		public void MoveTo(int pos)
		{
			string t = Text;
			pos = Math.Clamp(pos, 0, t.Length);
			Before = t[..pos];
			After = t[pos..];
		}
	}

	internal class EditorTextArea : UIElement
	{
		private readonly RequestEditorState _editor;
		private KeyboardState _prev;
		private Keys _heldKey = Keys.None;
		private double _heldSince, _lastRepeat;
		private int _scrollLine;
		private float _desiredX = -1;

		// Wrapped lines: start index into the text and length. Cached by text + width.
		private List<(int Start, int Length)> _lines = new();
		private string _layoutText;
		private float _layoutWidth;

		private static readonly Keys[] NavKeys = { Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.Home, Keys.End, Keys.Delete };

		public EditorTextArea(RequestEditorState editor) => _editor = editor;

		private static DynamicSpriteFont Font => FontAssets.MouseText.Value;
		private static float Measure(string s) => Font.MeasureString(s).X;

		protected override void DrawSelf(SpriteBatch spriteBatch)
		{
			HandleInput();
			if (EditorSystem.State != _editor || !EditorSystem.IsOpen)
				return; // closed by Esc this frame

			CalculatedStyle box = GetInnerDimensions();
			float lineHeight = Font.LineSpacing;
			Layout(box.Width - 8);

			int cursorLine = LineOf(_editor.Before.Length);
			int visible = Math.Max(1, (int)((box.Height - 24) / lineHeight));
			if (cursorLine < _scrollLine)
				_scrollLine = cursorLine;
			if (cursorLine >= _scrollLine + visible)
				_scrollLine = cursorLine - visible + 1;

			string text = _editor.Text;
			for (int i = _scrollLine; i < Math.Min(_lines.Count, _scrollLine + visible); i++) {
				(int start, int length) = _lines[i];
				string line = text.Substring(start, length).TrimEnd('\n');
				spriteBatch.DrawString(Font, line, new Vector2(box.X + 4, box.Y + (i - _scrollLine) * lineHeight), Color.White);
			}

			// Cursor (blinking) and the IME panel for non-English input.
			(int cs, _) = _lines[cursorLine];
			float cx = box.X + 4 + Measure(text.Substring(cs, _editor.Before.Length - cs).TrimEnd('\n'));
			float cy = box.Y + (cursorLine - _scrollLine) * lineHeight;
			if (Main.GlobalTimeWrappedHourly % 1f < 0.6f)
				spriteBatch.DrawString(Font, "|", new Vector2(cx - 2, cy), Color.Yellow);
			Main.instance.DrawWindowsIMEPanel(new Vector2(cx, cy + lineHeight), 0f);

			string footer = $"{text.Length:N0} characters · line {cursorLine + 1} of {_lines.Count}";
			if (_editor.Events.Count > 0)
				footer += "   ·   last: " + _editor.Events[^1][9..];
			spriteBatch.DrawString(Font, footer, new Vector2(box.X + 4, box.Y + box.Height - 22), new Color(170, 170, 170), 0f, Vector2.Zero, 0.75f, SpriteEffects.None, 0f);
		}

		private void HandleInput()
		{
			// The editor is modal: the world doesn't get clicks, the keyboard is ours.
			Main.LocalPlayer.mouseInterface = true;
			PlayerInput.WritingText = true;
			Main.instance.HandleIME();
			Main.CurrentInputTextTakerOverride = _editor;

			KeyboardState ks = Keyboard.GetState();
			// The Enter that sent "/mcp" may still be down when the editor opens: ignore input until
			// Enter and Esc are released, so it doesn't become a stray new line.
			if (_editor.WaitForRelease) {
				Main.GetInputText("", allowMultiLine: true);
				Main.inputTextEnter = Main.inputTextEscape = false;
				if (!ks.IsKeyDown(Keys.Enter) && !ks.IsKeyDown(Keys.Escape)) {
					_editor.WaitForRelease = false;
					Main.clrInput();
				}
				_prev = ks;
				return;
			}

			bool ctrl = ks.IsKeyDown(Keys.LeftControl) || ks.IsKeyDown(Keys.RightControl);
			bool shift = ks.IsKeyDown(Keys.LeftShift) || ks.IsKeyDown(Keys.RightShift);
			string before = _editor.Before;
			string result = Main.GetInputText(before, allowMultiLine: true);

			if (result != before) {
				string kind = ctrl && Pressed(ks, Keys.V) ? "Ctrl+V"
					: ctrl && Pressed(ks, Keys.X) ? "Ctrl+X"
					: ctrl && Pressed(ks, Keys.C) ? "Ctrl+C"
					: ctrl ? "Ctrl+?" : "typing";
				// The game's text input treats the string it's given as the whole text: Ctrl+X and
				// Shift+Delete cut all of it, Ctrl+Z clears it. Here that's everything before the
				// cursor, so any shrink with Ctrl held (except Ctrl+Backspace) or from Shift+Delete
				// is undone. Plain Backspace still deletes one character (or one whole chat tag).
				bool wipe = result.Length < before.Length &&
					((ctrl && !ks.IsKeyDown(Keys.Back)) || (shift && ks.IsKeyDown(Keys.Delete)));
				if (wipe) {
					_editor.Note($"{kind}{(shift && ks.IsKeyDown(Keys.Delete) ? " (Shift+Delete)" : "")} would remove {before.Length - result.Length} chars before the cursor (reverted)");
				}
				else {
					if (kind != "typing" || result.Contains('\n') != before.Contains('\n') || Math.Abs(result.Length - before.Length) > 1)
						_editor.Note($"{kind}: {before.Length} -> {result.Length} chars before the cursor" +
							(result.Length > before.Length ? $", added \"{Esc(result[CommonPrefix(before, result)..])}\"" : ""));
					_editor.Before = result;
					_desiredX = -1;
				}
			}
			else if (ctrl && Pressed(ks, Keys.C)) {
				_editor.Note("Ctrl+C pressed (text unchanged)");
			}

			// GetInputText never inserts a line break; it only flags Enter (the game's sign editor
			// adds the "\n" itself). Plain or Shift+Enter: new line at the cursor. Ctrl+Enter will
			// send in E3; for now it's only recorded.
			if (Main.inputTextEnter) {
				Main.inputTextEnter = false;
				if (ctrl) {
					_editor.Note("Ctrl+Enter (will send, from E3)");
				}
				else {
					_editor.Before += "\n";
					_desiredX = -1;
				}
			}
			if (Main.inputTextEscape || Pressed(ks, Keys.Escape)) {
				_editor.Note($"Esc: closing (game's inputTextEscape {(Main.inputTextEscape ? "was" : "was NOT")} set)");
				Main.inputTextEscape = false;
				EditorSystem.Close();
				_prev = ks;
				return;
			}

			HandleNavigation(ks, ctrl);
			_prev = ks;
		}

		private void HandleNavigation(KeyboardState ks, bool ctrl)
		{
			double now = Main.GlobalTimeWrappedHourly;
			foreach (Keys key in NavKeys) {
				if (!ks.IsKeyDown(key)) {
					if (_heldKey == key)
						_heldKey = Keys.None;
					continue;
				}
				bool fire = false;
				if (!_prev.IsKeyDown(key)) {
					fire = true;
					_heldKey = key;
					_heldSince = _lastRepeat = now;
				}
				else if (_heldKey == key && now - _heldSince > 0.45 && now - _lastRepeat > 0.035) {
					fire = true;
					_lastRepeat = now;
				}
				if (fire)
					Navigate(key, ctrl);
			}
		}

		private void Navigate(Keys key, bool ctrl)
		{
			string text = _editor.Text;
			int pos = _editor.Before.Length;
			switch (key) {
				case Keys.Left:
					pos = ctrl ? WordLeft(text, pos) : pos - 1;
					_desiredX = -1;
					break;
				case Keys.Right:
					pos = ctrl ? WordRight(text, pos) : pos + 1;
					_desiredX = -1;
					break;
				case Keys.Home:
					pos = text.LastIndexOf('\n', Math.Max(0, pos - 1)) + 1;
					if (pos > _editor.Before.Length) pos = 0;
					_desiredX = -1;
					break;
				case Keys.End: {
					int nl = text.IndexOf('\n', pos);
					pos = nl < 0 ? text.Length : nl;
					_desiredX = -1;
					break;
				}
				case Keys.Delete:
					if (_editor.After.Length > 0)
						_editor.After = _editor.After[1..];
					return;
				case Keys.Up:
				case Keys.Down: {
					int line = LineOf(pos);
					int target = line + (key == Keys.Up ? -1 : 1);
					if (target < 0 || target >= _lines.Count)
						return;
					(int s, _) = _lines[line];
					if (_desiredX < 0)
						_desiredX = Measure(text.Substring(s, pos - s));
					pos = IndexAtX(text, target, _desiredX);
					_editor.MoveTo(pos);
					return;
				}
			}
			_editor.MoveTo(pos);
		}

		private int IndexAtX(string text, int line, float x)
		{
			(int start, int length) = _lines[line];
			string s = text.Substring(start, length).TrimEnd('\n');
			for (int i = 0; i <= s.Length; i++) {
				if (Measure(s[..i]) >= x)
					return start + (i > 0 && x - Measure(s[..(i - 1)]) < Measure(s[..i]) - x ? i - 1 : i);
			}
			return start + s.Length;
		}

		private static int WordLeft(string t, int p)
		{
			while (p > 0 && char.IsWhiteSpace(t[p - 1])) p--;
			while (p > 0 && !char.IsWhiteSpace(t[p - 1])) p--;
			return p;
		}

		private static int WordRight(string t, int p)
		{
			while (p < t.Length && !char.IsWhiteSpace(t[p])) p++;
			while (p < t.Length && char.IsWhiteSpace(t[p])) p++;
			return p;
		}

		private int LineOf(int index)
		{
			for (int i = _lines.Count - 1; i >= 0; i--) {
				if (index >= _lines[i].Start)
					return i;
			}
			return 0;
		}

		// Greedy word wrap; '\n' always ends a line (and belongs to it).
		private void Layout(float width)
		{
			string text = _editor.Text;
			if (text == _layoutText && width == _layoutWidth)
				return;
			_layoutText = text;
			_layoutWidth = width;
			_lines = new List<(int, int)>();
			int pos = 0;
			while (true) {
				int nl = text.IndexOf('\n', pos);
				int end = nl < 0 ? text.Length : nl;
				int start = pos;
				if (start == end)
					_lines.Add((start, nl < 0 ? 0 : 1));
				while (start < end) {
					int fit = start, lastSpace = -1;
					while (fit < end && Measure(text[start..(fit + 1)]) <= width) {
						if (text[fit] == ' ')
							lastSpace = fit;
						fit++;
					}
					if (fit < end && lastSpace > start)
						fit = lastSpace + 1;
					else if (fit == start)
						fit = start + 1;
					bool last = fit >= end;
					_lines.Add((start, fit - start + (last && nl >= 0 ? 1 : 0)));
					start = fit;
				}
				if (nl < 0)
					break;
				pos = nl + 1;
				if (pos == text.Length) {
					_lines.Add((pos, 0)); // the empty line after a trailing new line
					break;
				}
			}
			if (_lines.Count == 0)
				_lines.Add((0, 0));
		}

		private bool Pressed(KeyboardState ks, Keys k) => ks.IsKeyDown(k) && !_prev.IsKeyDown(k);

		private static int CommonPrefix(string a, string b)
		{
			int n = 0;
			while (n < a.Length && n < b.Length && a[n] == b[n]) n++;
			return n;
		}

		private static string Esc(string s)
		{
			s = s.Replace("\r", "\\r").Replace("\n", "\\n");
			return s.Length > 40 ? s[..40] + "..." : s;
		}
	}
}
