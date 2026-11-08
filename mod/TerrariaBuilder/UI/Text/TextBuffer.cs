using System;
using System.Collections.Generic;

namespace TerrariaBuilder.UI.Text
{
	// The request editor's text: the text itself, a cursor, a selection (Anchor..Cursor), editing,
	// and undo/redo. No Terraria code here, so it's unit tested outside the game (tests/EditorTests).
	//
	// Positions are indexes into Text, 0..Length. Line breaks are always "\n".
	public sealed class TextBuffer
	{
		public const int DefaultMaxLength = 8000;
		private const int MaxUndo = 200;

		public string Text { get; private set; } = "";
		public int Cursor { get; private set; }
		public int Anchor { get; private set; }   // the other end of the selection; == Cursor when none
		public int MaxLength { get; }

		// Goes up by one on every change to Text, Cursor or Anchor (for redraws and saving).
		public int Version { get; private set; }

		// Set when an insert was cut short by MaxLength; the caller clears it after showing it.
		public bool HitLimit { get; set; }

		private readonly List<State> _undo = new();
		private readonly List<State> _redo = new();
		private bool _typingRun;   // consecutive single-character typing merges into one undo step

		private readonly record struct State(string Text, int Cursor, int Anchor);

		public TextBuffer(string text = "", int maxLength = DefaultMaxLength)
		{
			MaxLength = maxLength;
			SetText(text);
		}

		public int Length => Text.Length;
		public bool HasSelection => Anchor != Cursor;
		public int SelectionStart => Math.Min(Anchor, Cursor);
		public int SelectionEnd => Math.Max(Anchor, Cursor);
		public string SelectedText => Text.Substring(SelectionStart, SelectionEnd - SelectionStart);

		// Replaces everything (loading a draft, or Clear) without an undo step; the cursor goes to the end.
		public void SetText(string text)
		{
			Text = Clip(Normalize(text ?? ""), MaxLength);
			Cursor = Anchor = Text.Length;
			_undo.Clear();
			_redo.Clear();
			_typingRun = false;
			Version++;
		}

		// Replaces everything as one undoable edit (recalling a request from history, or text from
		// the on-screen keyboard); the cursor goes to the end. Returns false if nothing changed.
		public bool ReplaceAll(string text)
		{
			text = Normalize(text ?? "");
			if (text.Length > MaxLength) {
				text = text[..MaxLength];
				HitLimit = true;
			}
			if (text == Text)
				return false;
			SaveUndo();
			_typingRun = false;
			Text = text;
			Cursor = Anchor = text.Length;
			Version++;
			return true;
		}

		// ---------- editing ----------

		// Types or pastes at the cursor, replacing the selection. Returns false if nothing changed.
		public bool Insert(string s)
		{
			s = Normalize(s ?? "");
			if (s.Length == 0 && !HasSelection)
				return false;
			int room = MaxLength - (Length - (SelectionEnd - SelectionStart));
			if (s.Length > room) {
				s = s[..Math.Max(0, room)];
				HitLimit = true;
				if (s.Length == 0 && !HasSelection)
					return false;
			}

			bool typing = s.Length == 1 && !HasSelection && s != "\n";
			if (!(typing && _typingRun))
				SaveUndo();
			_typingRun = typing;

			int start = SelectionStart;
			Text = Text[..start] + s + Text[SelectionEnd..];
			Cursor = Anchor = start + s.Length;
			Version++;
			return true;
		}

		// Backspace: deletes the selection, or `count` characters before the cursor.
		public bool Backspace(int count = 1)
		{
			if (HasSelection)
				return DeleteSelection();
			count = Math.Min(count, Cursor);
			if (count <= 0)
				return false;
			SaveUndo();
			Text = Text[..(Cursor - count)] + Text[Cursor..];
			Cursor = Anchor = Cursor - count;
			Version++;
			return true;
		}

		// Delete: deletes the selection, or the character after the cursor.
		public bool Delete()
		{
			if (HasSelection)
				return DeleteSelection();
			if (Cursor >= Length)
				return false;
			SaveUndo();
			Text = Text[..Cursor] + Text[(Cursor + 1)..];
			Version++;
			return true;
		}

		// Ctrl+Backspace / Ctrl+Delete: deletes back or forward to the next word boundary.
		public bool DeleteWord(bool forward)
		{
			if (HasSelection)
				return DeleteSelection();
			int to = forward ? WordRight(Text, Cursor) : WordLeft(Text, Cursor);
			if (to == Cursor)
				return false;
			SaveUndo();
			int a = Math.Min(to, Cursor), b = Math.Max(to, Cursor);
			Text = Text[..a] + Text[b..];
			Cursor = Anchor = a;
			Version++;
			return true;
		}

		public bool DeleteSelection()
		{
			if (!HasSelection)
				return false;
			SaveUndo();
			int a = SelectionStart, b = SelectionEnd;
			Text = Text[..a] + Text[b..];
			Cursor = Anchor = a;
			Version++;
			return true;
		}

		// Returns the cut text ("" if nothing was selected).
		public string Cut()
		{
			string s = SelectedText;
			DeleteSelection();
			return s;
		}

		// ---------- moving ----------

		// Moves the cursor; with extend, the selection grows from the anchor, otherwise it collapses.
		public void MoveTo(int pos, bool extend = false)
		{
			pos = Math.Clamp(pos, 0, Length);
			if (pos == Cursor && (extend || !HasSelection))
				return;
			Cursor = pos;
			if (!extend)
				Anchor = pos;
			_typingRun = false;
			Version++;
		}

		public void Left(bool word, bool extend)
		{
			if (HasSelection && !extend && !word)
				MoveTo(SelectionStart);
			else
				MoveTo(word ? WordLeft(Text, Cursor) : Cursor - 1, extend);
		}

		public void Right(bool word, bool extend)
		{
			if (HasSelection && !extend && !word)
				MoveTo(SelectionEnd);
			else
				MoveTo(word ? WordRight(Text, Cursor) : Cursor + 1, extend);
		}

		// Start or end of the current line (between line breaks; the caller handles wrapped lines).
		public void LineStart(bool extend) => MoveTo(LineStartOf(Text, Cursor), extend);
		public void LineEnd(bool extend) => MoveTo(LineEndOf(Text, Cursor), extend);

		public void SelectAll()
		{
			Anchor = 0;
			Cursor = Length;
			_typingRun = false;
			Version++;
		}

		// ---------- undo ----------

		public bool CanUndo => _undo.Count > 0;
		public bool CanRedo => _redo.Count > 0;

		public bool Undo() => Swap(_undo, _redo);
		public bool Redo() => Swap(_redo, _undo);

		private bool Swap(List<State> from, List<State> to)
		{
			if (from.Count == 0)
				return false;
			to.Add(new State(Text, Cursor, Anchor));
			State s = from[^1];
			from.RemoveAt(from.Count - 1);
			(Text, Cursor, Anchor) = (s.Text, s.Cursor, s.Anchor);
			_typingRun = false;
			Version++;
			return true;
		}

		private void SaveUndo()
		{
			_undo.Add(new State(Text, Cursor, Anchor));
			if (_undo.Count > MaxUndo)
				_undo.RemoveAt(0);
			_redo.Clear();
		}

		// ---------- helpers ----------

		// "\r\n" and "\r" become "\n", tabs become 4 spaces, other control characters are dropped.
		public static string Normalize(string s)
		{
			if (s.Length == 0)
				return s;
			s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
			var sb = new System.Text.StringBuilder(s.Length);
			foreach (char c in s) {
				if (c == '\n' || !char.IsControl(c))
					sb.Append(c);
			}
			return sb.ToString();
		}

		private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

		public static int WordLeft(string t, int p)
		{
			while (p > 0 && char.IsWhiteSpace(t[p - 1])) p--;
			while (p > 0 && !char.IsWhiteSpace(t[p - 1])) p--;
			return p;
		}

		public static int WordRight(string t, int p)
		{
			while (p < t.Length && !char.IsWhiteSpace(t[p])) p++;
			while (p < t.Length && char.IsWhiteSpace(t[p])) p++;
			return p;
		}

		public static int LineStartOf(string t, int p) => p <= 0 ? 0 : t.LastIndexOf('\n', p - 1) + 1;

		public static int LineEndOf(string t, int p)
		{
			int nl = t.IndexOf('\n', Math.Min(p, t.Length));
			return nl < 0 ? t.Length : nl;
		}
	}
}
