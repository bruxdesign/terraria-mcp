using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Terraria;

namespace TerrariaBuilder.Building
{
	// Wire colours and how they're written down. A tile can carry any mix of the four colours,
	// stored here as a bitmask: 1 red, 2 blue, 4 green, 8 yellow. Wire lives on the tile's wire
	// flags (not as a tile), so undo snapshots already cover it.
	//
	// One character per combination, shared by a blueprint's "wires" layer and read_area's
	// "wires" layer, so what Claude reads can be written back as is:
	//   r red  b blue  g green  y yellow
	//   1 red+blue  2 red+green  3 red+yellow  4 blue+green  5 blue+yellow  6 green+yellow
	//   7 red+blue+green  8 red+blue+yellow  9 red+green+yellow  0 blue+green+yellow  * all four
	internal static class Wires
	{
		public const int Red = 1, Blue = 2, Green = 4, Yellow = 8;

		private static readonly (int Mask, string Name)[] Colors =
			{ (Red, "red"), (Blue, "blue"), (Green, "green"), (Yellow, "yellow") };

		private static readonly Dictionary<int, char> CharOf = new() {
			[Red] = 'r', [Blue] = 'b', [Green] = 'g', [Yellow] = 'y',
			[Red | Blue] = '1', [Red | Green] = '2', [Red | Yellow] = '3',
			[Blue | Green] = '4', [Blue | Yellow] = '5', [Green | Yellow] = '6',
			[Red | Blue | Green] = '7', [Red | Blue | Yellow] = '8', [Red | Green | Yellow] = '9',
			[Blue | Green | Yellow] = '0', [Red | Blue | Green | Yellow] = '*',
		};
		private static readonly Dictionary<char, int> MaskOfChar = CharOf.ToDictionary(kv => kv.Value, kv => kv.Key);

		public static int Get(Tile t) =>
			(t.RedWire ? Red : 0) | (t.BlueWire ? Blue : 0) | (t.GreenWire ? Green : 0) | (t.YellowWire ? Yellow : 0);

		// Adds or removes the colours in mask; true if anything changed.
		public static bool Change(Tile t, int mask, bool add)
		{
			int before = Get(t);
			int after = add ? before | mask : before & ~mask;
			if (after == before)
				return false;
			t.RedWire = (after & Red) != 0;
			t.BlueWire = (after & Blue) != 0;
			t.GreenWire = (after & Green) != 0;
			t.YellowWire = (after & Yellow) != 0;
			return true;
		}

		public static string Name(int mask) =>
			mask == 0 ? "none" : string.Join("+", Colors.Where(c => (mask & c.Mask) != 0).Select(c => c.Name));

		public static char Char(int mask) => CharOf.TryGetValue(mask, out char c) ? c : '?';

		public static bool TryMaskOfChar(char c, out int mask) => MaskOfChar.TryGetValue(c, out mask);

		public const string Key =
			"r red, b blue, g green, y yellow; combinations: 1 red+blue, 2 red+green, 3 red+yellow, 4 blue+green, " +
			"5 blue+yellow, 6 green+yellow, 7 red+blue+green, 8 red+blue+yellow, 9 red+green+yellow, 0 blue+green+yellow, * all four";

		// "red", or a list like ["red", "blue"], into a mask.
		public static bool TryParse(JsonNode node, out int mask, out string error)
		{
			mask = 0;
			error = null;
			IEnumerable<JsonNode> items = node is JsonArray a ? a : new[] { node };
			foreach (JsonNode item in items) {
				string s = item is JsonValue v && v.TryGetValue(out string text) ? text.Trim().ToLowerInvariant() : null;
				int m = Colors.FirstOrDefault(c => c.Name == s).Mask;
				if (m == 0) {
					error = $"unknown wire colour \"{s}\": use red, blue, green or yellow";
					return false;
				}
				mask |= m;
			}
			if (mask == 0)
				error = "no wire colour given";
			return mask != 0;
		}
	}
}
