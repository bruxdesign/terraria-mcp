using TerrariaBuilder.UI.Text;
using Xunit;

namespace EditorTests
{
	public class TextBufferTests
	{
		private static TextBuffer At(string text, int cursor)
		{
			var b = new TextBuffer(text);
			b.MoveTo(cursor);
			return b;
		}

		[Fact]
		public void Typing_inserts_at_the_cursor()
		{
			var b = At("hello world", 5);
			b.Insert(",");
			Assert.Equal("hello, world", b.Text);
			Assert.Equal(6, b.Cursor);
		}

		[Fact]
		public void Typing_replaces_the_selection()
		{
			var b = At("hello world", 6);
			b.MoveTo(11, extend: true);
			Assert.Equal("world", b.SelectedText);
			b.Insert("there");
			Assert.Equal("hello there", b.Text);
			Assert.False(b.HasSelection);
		}

		[Fact]
		public void Paste_normalizes_line_breaks_tabs_and_control_characters()
		{
			var b = new TextBuffer();
			b.Insert("a\r\nb\rc\td\u0007e");
			Assert.Equal("a\nb\nc    de", b.Text);
		}

		[Fact]
		public void Backspace_and_delete_work_around_the_cursor()
		{
			var b = At("abcd", 2);
			b.Backspace();
			Assert.Equal("acd", b.Text);
			Assert.Equal(1, b.Cursor);
			b.Delete();
			Assert.Equal("ad", b.Text);
			Assert.Equal(1, b.Cursor);
		}

		[Fact]
		public void Backspace_at_the_start_and_delete_at_the_end_do_nothing()
		{
			var b = At("ab", 0);
			Assert.False(b.Backspace());
			b.MoveTo(2);
			Assert.False(b.Delete());
			Assert.Equal("ab", b.Text);
		}

		[Fact]
		public void Backspace_can_remove_several_characters_at_once()
		{
			// The game's Backspace removes a whole chat tag like [i:Torch] in one press.
			var b = At("a [i:Torch]", 11);
			b.Backspace(9);
			Assert.Equal("a ", b.Text);
		}

		[Fact]
		public void Backspace_and_delete_remove_the_selection()
		{
			var b = At("one two three", 4);
			b.MoveTo(8, extend: true);
			b.Backspace();
			Assert.Equal("one three", b.Text);
			b.MoveTo(0);
			b.MoveTo(4, extend: true);
			b.Delete();
			Assert.Equal("three", b.Text);
		}

		[Fact]
		public void Word_delete_goes_to_the_word_boundary()
		{
			var b = At("one two three", 7);
			b.DeleteWord(forward: false);
			Assert.Equal("one  three", b.Text);
			b.DeleteWord(forward: true);
			Assert.Equal("one three", b.Text);
		}

		[Fact]
		public void Arrow_keys_collapse_a_selection_to_its_edge()
		{
			var b = At("abcdef", 2);
			b.MoveTo(5, extend: true);
			b.Left(word: false, extend: false);
			Assert.Equal(2, b.Cursor);
			Assert.False(b.HasSelection);
			b.MoveTo(5, extend: true);
			b.Right(word: false, extend: false);
			Assert.Equal(5, b.Cursor);
		}

		[Fact]
		public void Shift_arrows_extend_the_selection_from_the_anchor()
		{
			var b = At("abcdef", 3);
			b.Right(word: false, extend: true);
			b.Right(word: false, extend: true);
			Assert.Equal("de", b.SelectedText);
			b.Left(word: false, extend: true);
			b.Left(word: false, extend: true);
			b.Left(word: false, extend: true);
			Assert.Equal("c", b.SelectedText);
			Assert.Equal(2, b.Cursor);
			Assert.Equal(3, b.Anchor);
		}

		[Fact]
		public void Word_moves_skip_whole_words()
		{
			var b = At("one two  three", 0);
			b.Right(word: true, extend: false);
			Assert.Equal(4, b.Cursor);
			b.Right(word: true, extend: false);
			Assert.Equal(9, b.Cursor);
			b.Left(word: true, extend: false);
			Assert.Equal(4, b.Cursor);
		}

		[Fact]
		public void Home_and_end_stay_on_the_current_line()
		{
			var b = At("first\nsecond line\nthird", 9);
			b.LineStart(extend: false);
			Assert.Equal(6, b.Cursor);
			b.LineEnd(extend: false);
			Assert.Equal(17, b.Cursor);
			b.MoveTo(6);
			b.LineStart(extend: false);
			Assert.Equal(6, b.Cursor);
		}

		[Fact]
		public void Select_all_then_cut_empties_the_text()
		{
			var b = new TextBuffer("everything");
			b.SelectAll();
			Assert.Equal("everything", b.Cut());
			Assert.Equal("", b.Text);
		}

		[Fact]
		public void Cut_without_a_selection_changes_nothing()
		{
			var b = At("abc", 1);
			Assert.Equal("", b.Cut());
			Assert.Equal("abc", b.Text);
		}

		[Fact]
		public void Typing_a_word_is_one_undo_step()
		{
			var b = new TextBuffer("x ");
			foreach (char c in "house")
				b.Insert(c.ToString());
			Assert.Equal("x house", b.Text);
			b.Undo();
			Assert.Equal("x ", b.Text);
			b.Redo();
			Assert.Equal("x house", b.Text);
		}

		[Fact]
		public void Moving_the_cursor_starts_a_new_undo_step()
		{
			var b = new TextBuffer();
			b.Insert("a");
			b.Insert("b");
			b.MoveTo(0);
			b.Insert("c");
			Assert.Equal("cab", b.Text);
			b.Undo();
			Assert.Equal("ab", b.Text);
			b.Undo();
			Assert.Equal("", b.Text);
			Assert.False(b.CanUndo);
		}

		[Fact]
		public void Undo_restores_the_cursor_and_selection()
		{
			var b = At("one two", 4);
			b.MoveTo(7, extend: true);
			b.Insert("2");
			b.Undo();
			Assert.Equal("one two", b.Text);
			Assert.Equal(4, b.Anchor);
			Assert.Equal(7, b.Cursor);
		}

		[Fact]
		public void A_new_edit_clears_redo()
		{
			var b = new TextBuffer();
			b.Insert("ab");
			b.Undo();
			Assert.True(b.CanRedo);
			b.Insert("c");
			Assert.False(b.CanRedo);
		}

		[Fact]
		public void Inserts_stop_at_the_length_limit()
		{
			var b = new TextBuffer("", maxLength: 5);
			b.Insert("abc");
			b.Insert("defg");
			Assert.Equal("abcde", b.Text);
			Assert.True(b.HitLimit);
			b.HitLimit = false;
			Assert.False(b.Insert("x"));
			Assert.True(b.HitLimit);
		}

		[Fact]
		public void Replacing_a_selection_counts_the_freed_room()
		{
			var b = new TextBuffer("abcde", maxLength: 5);
			b.MoveTo(0);
			b.MoveTo(2, extend: true);
			b.Insert("XY");
			Assert.Equal("XYcde", b.Text);
			Assert.False(b.HitLimit);
		}

		[Fact]
		public void SetText_clips_and_clears_undo()
		{
			var b = new TextBuffer("", maxLength: 3);
			b.Insert("a");
			b.SetText("long text\r\nhere");
			Assert.Equal("lon", b.Text);
			Assert.Equal(3, b.Cursor);
			Assert.False(b.CanUndo);
		}

		[Fact]
		public void ReplaceAll_is_one_undoable_edit()
		{
			var b = At("my draft", 3);
			Assert.True(b.ReplaceAll("a recalled\r\nrequest"));
			Assert.Equal("a recalled\nrequest", b.Text);
			Assert.Equal(b.Length, b.Cursor);
			b.Undo();
			Assert.Equal("my draft", b.Text);
			Assert.Equal(3, b.Cursor);
		}

		[Fact]
		public void ReplaceAll_with_the_same_text_does_nothing()
		{
			var b = new TextBuffer("same");
			Assert.False(b.ReplaceAll("same"));
			Assert.False(b.CanUndo);
		}

		[Fact]
		public void ReplaceAll_respects_the_length_limit()
		{
			var b = new TextBuffer("", maxLength: 4);
			b.ReplaceAll("too long");
			Assert.Equal("too ", b.Text);
			Assert.True(b.HitLimit);
		}

		[Fact]
		public void Version_changes_on_every_change()
		{
			var b = new TextBuffer("ab");
			int v = b.Version;
			b.MoveTo(1);
			Assert.NotEqual(v, b.Version);
			v = b.Version;
			b.MoveTo(1);
			Assert.Equal(v, b.Version);
			b.Insert("x");
			Assert.NotEqual(v, b.Version);
		}
	}
}
