using System;
using System.Collections.Generic;

namespace TerrariaBuilder.UI.Text
{
	// One display line: Text[Start .. Start+Length). A "\n" ends a line but isn't part of it.
	// SoftWrap: the line was broken because it was too wide (the next line continues the paragraph).
	public readonly record struct WrappedLine(int Start, int Length, bool SoftWrap)
	{
		public int End => Start + Length;
	}

	// Word wrap for the request editor, given a function that measures text width (the game's font
	// in game, a fake one in tests). No Terraria code here, so it's unit tested outside the game.
	public static class WrapLayout
	{
		public static List<WrappedLine> Wrap(string text, float width, Func<string, float> measure)
		{
			var lines = new List<WrappedLine>();
			int pos = 0;
			while (true) {
				int nl = text.IndexOf('\n', pos);
				int end = nl < 0 ? text.Length : nl;
				WrapParagraph(text, pos, end, width, measure, lines);
				if (nl < 0)
					break;
				pos = nl + 1;
			}
			return lines;
		}

		private static void WrapParagraph(string text, int start, int end, float width, Func<string, float> measure, List<WrappedLine> lines)
		{
			if (start == end) {
				lines.Add(new WrappedLine(start, 0, false));
				return;
			}
			while (start < end) {
				// Take whole words (and the spaces after them) while they fit.
				int lineEnd = start, i = start;
				while (i < end) {
					int wordEnd = i;
					while (wordEnd < end && text[wordEnd] != ' ')
						wordEnd++;
					int spaceEnd = wordEnd;
					while (spaceEnd < end && text[spaceEnd] == ' ')
						spaceEnd++;
					if (measure(text[start..wordEnd]) > width)
						break;
					lineEnd = i = spaceEnd;
				}
				// A word wider than the whole line: break it anywhere.
				if (lineEnd == start) {
					lineEnd = start + 1;
					while (lineEnd < end && measure(text[start..(lineEnd + 1)]) <= width)
						lineEnd++;
				}
				lines.Add(new WrappedLine(start, lineEnd - start, lineEnd < end));
				start = lineEnd;
			}
		}

		// The display line that position `index` is on. At a soft wrap, the position belongs to the
		// start of the next line.
		public static int LineOf(IReadOnlyList<WrappedLine> lines, int index)
		{
			int lo = 0, hi = lines.Count - 1;
			while (lo < hi) {
				int mid = (lo + hi + 1) / 2;
				if (lines[mid].Start <= index)
					lo = mid;
				else
					hi = mid - 1;
			}
			return lo;
		}

		// The position on `line` closest to horizontal offset x (for clicks and up/down movement).
		public static int IndexAtX(string text, WrappedLine line, float x, Func<string, float> measure)
		{
			// On a soft-wrapped line, the very end is the next line's start; stop before it.
			int max = line.SoftWrap && line.Length > 0 ? line.Length - 1 : line.Length;
			float prev = 0;
			for (int i = 1; i <= max; i++) {
				float w = measure(text.Substring(line.Start, i));
				if (w >= x)
					return line.Start + (x - prev < w - x ? i - 1 : i);
				prev = w;
			}
			return line.Start + max;
		}

		public static float XOf(string text, WrappedLine line, int index, Func<string, float> measure) =>
			index <= line.Start ? 0 : measure(text.Substring(line.Start, Math.Min(index, line.End) - line.Start));
	}
}
