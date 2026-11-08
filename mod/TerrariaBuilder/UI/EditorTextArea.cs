using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using ReLogic.OS;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI.Elements;
using Terraria.UI;
using TerrariaBuilder.UI.Text;

namespace TerrariaBuilder.UI
{
	// The editor's text area: keyboard and mouse input, word-wrapped drawing, selection, cursor
	// and scrolling. Editing itself is done by the TextBuffer; this turns input into buffer calls.
	//
	// Typing, Backspace and IME go through the game's Main.GetInputText, fed with the text BEFORE
	// the cursor (it only ever edits the end of the string it's given), so they land at the cursor.
	// Everything with Ctrl, and Shift+Delete, is handled here instead: the game's versions act on the
	// whole string they're given (Ctrl+X/Shift+Delete cut it, Ctrl+Z clears it, Ctrl+C copies it).
	internal class EditorTextArea : UIElement
	{
		private const float Pad = 6;

		private readonly RequestEditorState _editor;
		private readonly UIScrollbar _scrollbar;
		private TextBuffer Buffer => _editor.Buffer;

		private KeyboardState _prev;
		private readonly Dictionary<Keys, (double Since, double Last)> _held = new();

		private List<WrappedLine> _lines = new();
		private int _layoutVersion = -1;
		private float _layoutWidth;
		private int _scrolledToVersion = -1;
		private float _desiredX = -1;           // kept across Up/Down so the cursor doesn't drift
		private int _verticalMoveVersion = -1;
		private bool _dragging;
		private double _lastChange;
		private int _seenVersion = -1;

		public EditorTextArea(RequestEditorState editor, UIScrollbar scrollbar)
		{
			_editor = editor;
			_scrollbar = scrollbar;
		}

		private static DynamicSpriteFont Font => FontAssets.MouseText.Value;
		private static float LineHeight => Font.LineSpacing;
		private static float Measure(string s) => Font.MeasureString(s).X;

		// ---------- layout and scrolling ----------

		private Rectangle TextRect
		{
			get {
				CalculatedStyle d = GetInnerDimensions();
				return new Rectangle((int)(d.X + Pad), (int)(d.Y + Pad), (int)(d.Width - 2 * Pad), (int)(d.Height - 2 * Pad));
			}
		}

		private int VisibleLines => Math.Max(1, (int)(TextRect.Height / LineHeight));

		private void Layout()
		{
			float width = TextRect.Width;
			if (_layoutVersion == Buffer.Version && width == _layoutWidth)
				return;
			_lines = WrapLayout.Wrap(Buffer.Text, width, Measure);
			_layoutVersion = Buffer.Version;
			_layoutWidth = width;
		}

		private int FirstVisibleLine => (int)(_scrollbar.ViewPosition / LineHeight + 0.01f);

		private void ScrollToCursorIfMoved()
		{
			if (_scrolledToVersion == Buffer.Version)
				return;
			_scrolledToVersion = Buffer.Version;
			int line = WrapLayout.LineOf(_lines, Buffer.Cursor);
			int first = FirstVisibleLine;
			if (line < first)
				_scrollbar.ViewPosition = line * LineHeight;
			else if (line >= first + VisibleLines)
				_scrollbar.ViewPosition = (line - VisibleLines + 1) * LineHeight;
		}

		public override void ScrollWheel(UIScrollWheelEvent evt)
		{
			base.ScrollWheel(evt);
			_scrollbar.ViewPosition -= evt.ScrollWheelValue / 120f * 3 * LineHeight;
		}

		// ---------- mouse ----------

		private int IndexAtMouse()
		{
			Rectangle r = TextRect;
			Vector2 m = Main.MouseScreen;
			int line = FirstVisibleLine + (int)Math.Floor((m.Y - r.Y) / LineHeight);
			line = Math.Clamp(line, 0, _lines.Count - 1);
			return WrapLayout.IndexAtX(Buffer.Text, _lines[line], m.X - r.X, Measure);
		}

		public override void LeftMouseDown(UIMouseEvent evt)
		{
			base.LeftMouseDown(evt);
			Layout();
			Buffer.MoveTo(IndexAtMouse(), extend: Shift(Keyboard.GetState()));
			_dragging = true;
			_desiredX = -1;
		}

		private void UpdateDrag()
		{
			if (!_dragging)
				return;
			if (!Main.mouseLeft) {
				_dragging = false;
				return;
			}
			// Dragging past the top or bottom scrolls.
			Rectangle r = TextRect;
			if (Main.MouseScreen.Y < r.Y)
				_scrollbar.ViewPosition -= LineHeight / 2;
			else if (Main.MouseScreen.Y > r.Bottom)
				_scrollbar.ViewPosition += LineHeight / 2;
			Buffer.MoveTo(IndexAtMouse(), extend: true);
			_scrolledToVersion = Buffer.Version;   // the mouse is steering; don't jump the view
		}

		// ---------- keyboard ----------

		private static bool Ctrl(KeyboardState ks) => ks.IsKeyDown(Keys.LeftControl) || ks.IsKeyDown(Keys.RightControl);
		private static bool Shift(KeyboardState ks) => ks.IsKeyDown(Keys.LeftShift) || ks.IsKeyDown(Keys.RightShift);
		private bool Pressed(KeyboardState ks, Keys k) => ks.IsKeyDown(k) && !_prev.IsKeyDown(k);

		// True on the first press, then repeatedly while held (after a short delay).
		private bool Fire(KeyboardState ks, Keys k)
		{
			double now = Main.GlobalTimeWrappedHourly;
			if (!ks.IsKeyDown(k)) {
				_held.Remove(k);
				return false;
			}
			if (!_prev.IsKeyDown(k) || !_held.TryGetValue(k, out var h)) {
				_held[k] = (now, now);
				return true;
			}
			if (now - h.Since > 0.45 && now - h.Last > 0.035) {
				_held[k] = (h.Since, now);
				return true;
			}
			return false;
		}

		// Diagnostics, readable with editor_state: how often each part runs.
		internal static int DrawCalls, KeyboardCalls;
		internal static string LastPath = "";

		private static readonly System.Reflection.FieldInfo ImeToggleField =
			typeof(Main).GetField("_imeToggle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

		internal static string ImeState => ImeToggleField?.GetValue(Main.instance) is bool on ? (on ? "on" : "off") : "unknown";

		// Records each newly pressed key with the state of the game's text input at that moment.
		private void TraceKeys(KeyboardState ks, string path)
		{
			LastPath = path;
			var fresh = new List<Keys>();
			foreach (Keys k in ks.GetPressedKeys()) {
				if (!_prev.IsKeyDown(k))
					fresh.Add(k);
			}
			if (fresh.Count > 0)
				_editor.Note($"keys {string.Join("+", fresh)}: path={path} focus={Main.hasFocus} queued_chars={Main.keyCount} writing={Terraria.GameInput.PlayerInput.WritingText} ime={ImeState} wait={_editor.WaitForRelease}");
		}

		private void HandleKeyboard()
		{
			KeyboardCalls++;
			// HandleIME is what actually switches the game's text input on (it follows WritingText,
			// which RequestEditorState.Update sets). Nothing else calls it while chat is closed, so
			// without this, keys like the arrows work but typed letters never arrive.
			Terraria.GameInput.PlayerInput.WritingText = true;
			Main.instance.HandleIME();

			KeyboardState ks = Keyboard.GetState();
			if (!Main.hasFocus) {
				TraceKeys(ks, "no-focus");
				_prev = ks;
				return;
			}

			// The Enter that sent "/mcp" may still be down: ignore input until Enter and Esc are up.
			if (_editor.WaitForRelease) {
				TraceKeys(ks, "waiting");
				SkipGameTextInput(ks);
				if (!ks.IsKeyDown(Keys.Enter) && !ks.IsKeyDown(Keys.Escape))
					_editor.WaitForRelease = false;
				_prev = ks;
				return;
			}

			bool ctrl = Ctrl(ks), shift = Shift(ks);
			bool ourShortcut = ctrl || (shift && ks.IsKeyDown(Keys.Delete));

			TraceKeys(ks, ourShortcut ? "shortcut" : "text");
			if (ourShortcut) {
				SkipGameTextInput(ks);
			}
			else {
				string before = Buffer.Text[..Buffer.Cursor];
				string result = Main.GetInputText(before, allowMultiLine: true);
				if (result.Length > before.Length && result.StartsWith(before, StringComparison.Ordinal))
					Buffer.Insert(result[before.Length..]);
				else if (result.Length < before.Length && before.StartsWith(result, StringComparison.Ordinal))
					Buffer.Backspace(before.Length - result.Length);
				else if (result != before)
					_editor.Note($"unexpected text input change ({before.Length} -> {result.Length}); ignored");

				// The game only flags Enter; the line break is ours to add (E1).
				if (Main.inputTextEnter) {
					Main.inputTextEnter = false;
					Buffer.Insert("\n");
				}
				if (Main.inputTextEscape) {
					Main.inputTextEscape = false;
					EditorSystem.Close();
					_prev = ks;
					return;
				}
			}
			if (Pressed(ks, Keys.Escape)) {
				EditorSystem.Close();
				_prev = ks;
				return;
			}

			Layout();   // navigation works on the wrapped lines, which typing may just have changed
			Navigation(ks, ctrl, shift);
			if (ctrl)
				CtrlShortcuts(ks, shift);
			_prev = ks;
		}

		// Keeps the game's keyboard state moving without letting its text input touch anything:
		// typed characters are dropped (with Ctrl held the game ignores them anyway).
		private static void SkipGameTextInput(KeyboardState ks)
		{
			Main.clrInput();
			Main.inputTextEnter = Main.inputTextEscape = false;
			Main.oldInputText = Main.inputText;
			Main.inputText = ks;
		}

		private void Navigation(KeyboardState ks, bool ctrl, bool shift)
		{
			if (Fire(ks, Keys.Left))
				Buffer.Left(word: ctrl, extend: shift);
			if (Fire(ks, Keys.Right))
				Buffer.Right(word: ctrl, extend: shift);
			bool alt = ks.IsKeyDown(Keys.LeftAlt) || ks.IsKeyDown(Keys.RightAlt);
			if (Fire(ks, Keys.Up)) {
				if (alt)
					_editor.HistoryOlder();
				else
					MoveLines(-1, shift);
			}
			if (Fire(ks, Keys.Down)) {
				if (alt)
					_editor.HistoryNewer();
				else
					MoveLines(1, shift);
			}
			if (Fire(ks, Keys.PageUp))
				MoveLines(-VisibleLines, shift);
			if (Fire(ks, Keys.PageDown))
				MoveLines(VisibleLines, shift);
			if (Fire(ks, Keys.Home)) {
				if (ctrl)
					Buffer.MoveTo(0, shift);
				else
					Buffer.MoveTo(_lines[WrapLayout.LineOf(_lines, Buffer.Cursor)].Start, shift);
			}
			if (Fire(ks, Keys.End)) {
				if (ctrl) {
					Buffer.MoveTo(Buffer.Length, shift);
				}
				else {
					WrappedLine l = _lines[WrapLayout.LineOf(_lines, Buffer.Cursor)];
					Buffer.MoveTo(l.SoftWrap && l.Length > 0 ? l.End - 1 : l.End, shift);
				}
			}
			if (Fire(ks, Keys.Delete)) {
				if (ctrl)
					Buffer.DeleteWord(forward: true);
				else if (shift)
					CopyToClipboard(Buffer.Cut());
				else
					Buffer.Delete();
			}
		}

		private void CtrlShortcuts(KeyboardState ks, bool shift)
		{
			if (Fire(ks, Keys.Back))
				Buffer.DeleteWord(forward: false);
			if (Pressed(ks, Keys.A))
				Buffer.SelectAll();
			if (Pressed(ks, Keys.C) || Pressed(ks, Keys.Insert))
				CopyToClipboard(Buffer.SelectedText);
			if (Pressed(ks, Keys.X))
				CopyToClipboard(Buffer.Cut());
			if (Fire(ks, Keys.V))
				Paste();
			if (Fire(ks, Keys.Z)) {
				if (shift)
					Buffer.Redo();
				else
					Buffer.Undo();
			}
			if (Fire(ks, Keys.Y))
				Buffer.Redo();
			// Ctrl+Enter sends. Read from the keyboard: the game never flags Enter while Ctrl is held (E1).
			if (Pressed(ks, Keys.Enter))
				_editor.SendOrStop(fromKeyboard: true);
		}

		private static void CopyToClipboard(string text)
		{
			if (string.IsNullOrEmpty(text))
				return;   // copying nothing must not wipe what's on the clipboard
			Platform.Get<IClipboard>().Value = text.Replace("\n", Environment.NewLine);
		}

		private void Paste()
		{
			string text = Platform.Get<IClipboard>().MultiLineValue;
			if (!string.IsNullOrEmpty(text) && Buffer.Insert(text))
				_editor.Note($"pasted {text.Length:N0} characters");
		}

		private void MoveLines(int delta, bool extend)
		{
			int line = WrapLayout.LineOf(_lines, Buffer.Cursor);
			if (_desiredX < 0 || _verticalMoveVersion != Buffer.Version)
				_desiredX = WrapLayout.XOf(Buffer.Text, _lines[line], Buffer.Cursor, Measure);
			int target = Math.Clamp(line + delta, 0, _lines.Count - 1);
			int pos = target == line
				? (delta < 0 ? 0 : Buffer.Length)   // past the first or last line: go to the very start or end
				: WrapLayout.IndexAtX(Buffer.Text, _lines[target], _desiredX, Measure);
			Buffer.MoveTo(pos, extend);
			_verticalMoveVersion = Buffer.Version;
		}

		// ---------- drawing ----------

		protected override void DrawSelf(SpriteBatch spriteBatch)
		{
			DrawCalls++;
			Layout();
			HandleKeyboard();
			if (!EditorSystem.IsOpen)
				return;   // Esc closed it this frame
			UpdateDrag();
			Layout();

			Rectangle r = TextRect;
			int visible = VisibleLines;
			_scrollbar.SetView(visible * LineHeight, Math.Max(visible, _lines.Count) * LineHeight);
			ScrollToCursorIfMoved();
			if (_seenVersion != Buffer.Version) {
				_seenVersion = Buffer.Version;
				_lastChange = Main.GlobalTimeWrappedHourly;
			}

			CalculatedStyle box = GetInnerDimensions();
			spriteBatch.Draw(TextureAssets.MagicPixel.Value, box.ToRectangle(), new Color(12, 16, 34) * 0.85f);

			string text = Buffer.Text;
			int first = FirstVisibleLine;
			int last = Math.Min(_lines.Count, first + visible);

			if (text.Length == 0) {
				spriteBatch.DrawString(Font, "Describe what to build: the size, style, rooms, materials, and where...",
					new Vector2(r.X, r.Y), new Color(120, 125, 150));
			}

			int selA = Buffer.SelectionStart, selB = Buffer.SelectionEnd;
			for (int i = first; i < last; i++) {
				WrappedLine line = _lines[i];
				float y = r.Y + (i - first) * LineHeight;

				// Selection highlight; a selected line break shows as a little extra width.
				if (selA != selB && selA <= line.End && selB >= line.Start && !(selB == line.Start && line.Length > 0)) {
					float x1 = WrapLayout.XOf(text, line, Math.Max(selA, line.Start), Measure);
					float x2 = WrapLayout.XOf(text, line, Math.Min(selB, line.End), Measure);
					if (selB > line.End && !line.SoftWrap)
						x2 += 6;
					if (x2 > x1)
						spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(r.X + (int)x1, (int)y + 2, (int)Math.Ceiling(x2 - x1), (int)LineHeight - 4), new Color(70, 110, 210) * 0.7f);
				}
				if (line.Length > 0)
					spriteBatch.DrawString(Font, text.Substring(line.Start, line.Length), new Vector2(r.X, y), Color.White);
			}

			// Cursor: solid while typing, blinking when idle. Then the IME panel for non-English input.
			int cl = WrapLayout.LineOf(_lines, Buffer.Cursor);
			float cx = r.X + WrapLayout.XOf(text, _lines[cl], Buffer.Cursor, Measure);
			float cy = r.Y + (cl - first) * LineHeight;
			bool idle = Main.GlobalTimeWrappedHourly - _lastChange > 0.5;
			if (cl >= first && cl < last && (!idle || Main.GlobalTimeWrappedHourly % 1f < 0.55f))
				spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)cx, (int)cy + 3, 2, (int)LineHeight - 6), new Color(255, 230, 120));
			Main.instance.DrawWindowsIMEPanel(new Vector2(cx, cy + LineHeight), 0f);
		}
	}
}
