using TerrariaBuilder.UI.Text;
using Xunit;

namespace EditorTests
{
	public class WrapLayoutTests
	{
		// A fake font: every character is 1 unit wide.
		private static float Measure(string s) => s.Length;

		private static string[] Lines(string text, float width) =>
			WrapLayout.Wrap(text, width, Measure).Select(l => text.Substring(l.Start, l.Length)).ToArray();

		[Fact]
		public void Empty_text_is_one_empty_line()
		{
			var lines = WrapLayout.Wrap("", 10, Measure);
			Assert.Single(lines);
			Assert.Equal(new WrappedLine(0, 0, false), lines[0]);
		}

		[Fact]
		public void Short_text_stays_on_one_line()
		{
			Assert.Equal(new[] { "a house" }, Lines("a house", 20));
		}

		[Fact]
		public void Long_text_wraps_between_words_keeping_the_space_on_the_line()
		{
			Assert.Equal(new[] { "a stone ", "tower with ", "a roof" }, Lines("a stone tower with a roof", 10));
		}

		[Fact]
		public void Line_breaks_always_end_a_line_and_are_not_part_of_it()
		{
			Assert.Equal(new[] { "one", "", "two" }, Lines("one\n\ntwo", 20));
		}

		[Fact]
		public void A_trailing_line_break_gives_an_empty_last_line()
		{
			var lines = WrapLayout.Wrap("ab\n", 20, Measure);
			Assert.Equal(2, lines.Count);
			Assert.Equal(new WrappedLine(3, 0, false), lines[1]);
		}

		[Fact]
		public void A_word_longer_than_the_line_is_broken_anywhere()
		{
			Assert.Equal(new[] { "abcd", "efgh", "ij" }, Lines("abcdefghij", 4));
		}

		[Fact]
		public void Soft_wraps_are_marked()
		{
			var lines = WrapLayout.Wrap("aaa bbb\nccc", 4, Measure);
			Assert.True(lines[0].SoftWrap);   // "aaa "
			Assert.False(lines[1].SoftWrap);  // "bbb" (ends at the line break)
			Assert.False(lines[2].SoftWrap);  // "ccc"
		}

		[Fact]
		public void Wrapped_lines_cover_every_character_exactly_once()
		{
			string text = "The keep has four floors.\nEach tower is ten tiles wide, with a red roof and windows.\n\nMoat: water.";
			var lines = WrapLayout.Wrap(text, 12, Measure);
			int expected = 0;
			foreach (var l in lines) {
				Assert.Equal(expected, l.Start);
				expected = l.End;
				if (expected < text.Length && text[expected] == '\n')
					expected++;
			}
			Assert.Equal(text.Length, expected);
		}

		[Fact]
		public void LineOf_puts_a_soft_wrap_position_on_the_next_line()
		{
			var lines = WrapLayout.Wrap("aaa bbb", 4, Measure);   // "aaa " | "bbb"
			Assert.Equal(0, WrapLayout.LineOf(lines, 3));
			Assert.Equal(1, WrapLayout.LineOf(lines, 4));
			Assert.Equal(1, WrapLayout.LineOf(lines, 7));
		}

		[Fact]
		public void LineOf_keeps_the_position_before_a_line_break_on_its_line()
		{
			var lines = WrapLayout.Wrap("ab\ncd", 10, Measure);
			Assert.Equal(0, WrapLayout.LineOf(lines, 2));
			Assert.Equal(1, WrapLayout.LineOf(lines, 3));
		}

		[Fact]
		public void IndexAtX_picks_the_nearest_position()
		{
			var line = new WrappedLine(0, 5, false);
			Assert.Equal(0, WrapLayout.IndexAtX("abcde", line, 0.2f, Measure));
			Assert.Equal(1, WrapLayout.IndexAtX("abcde", line, 0.8f, Measure));
			Assert.Equal(3, WrapLayout.IndexAtX("abcde", line, 3.4f, Measure));
			Assert.Equal(5, WrapLayout.IndexAtX("abcde", line, 99f, Measure));
		}

		[Fact]
		public void IndexAtX_stops_before_the_trailing_space_of_a_soft_wrapped_line()
		{
			var lines = WrapLayout.Wrap("aaa bbb", 4, Measure);
			Assert.Equal(3, WrapLayout.IndexAtX("aaa bbb", lines[0], 99f, Measure));
		}

		[Fact]
		public void XOf_measures_from_the_line_start()
		{
			var lines = WrapLayout.Wrap("aaa bbb", 4, Measure);
			Assert.Equal(2f, WrapLayout.XOf("aaa bbb", lines[1], 6, Measure));
			Assert.Equal(0f, WrapLayout.XOf("aaa bbb", lines[1], 4, Measure));
		}
	}
}
