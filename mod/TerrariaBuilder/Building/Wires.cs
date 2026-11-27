using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Terraria;
using TerrariaBuilder.Compat;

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

		public static int Get(GameTile t) =>
			(t.RedWire ? Red : 0) | (t.BlueWire ? Blue : 0) | (t.GreenWire ? Green : 0) | (t.YellowWire ? Yellow : 0);

		// Adds or removes the colours in mask; true if anything changed.
		public static bool Change(GameTile t, int mask, bool add)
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

		// What a wiring component does, for lookup_items (null: not a wiring component). Doors,
		// torches, lamps, candles and chandeliers also switch when signalled, but they're furniture.
		public static string ComponentNote(int tileType) => tileType switch {
			Terraria.ID.TileID.Switches => "input: sends a signal down every wire touching it each time it's hit",
			Terraria.ID.TileID.Lever => "input: sends a signal each time it's flipped (2x2)",
			Terraria.ID.TileID.PressurePlates => "input: signals when stepped on; the colour decides by whom (players, enemies, or both)",
			Terraria.ID.TileID.Timers => "input: once switched on (hit it, or signal it), signals again every 1/2, 1, 3 or 5 seconds until switched off",
			Terraria.ID.TileID.LogicSensor => "input: signals when its condition (day, night, player above...) becomes true or false",
			Terraria.ID.TileID.LogicGateLamp => "gate input: stack above a logic gate; each signal toggles it on/off (faulty lamps make the gate fire at random)",
			Terraria.ID.TileID.LogicGate => "gate: sits at the bottom of a column of logic gate lamps; when its result (AND, OR, NAND, NOR, XOR, XNOR of the lamps) changes, it signals the wires on its own tile",
			Terraria.ID.TileID.WirePipe => "junction box: carries a signal straight across where two wires of the same colour cross (or turns it, by style), so they don't join",
			Terraria.ID.TileID.PixelBox => "display: one pixel that lights up or goes dark when signalled (it reacts to wires coming from different directions, so test its pattern); grids of them make screens",
			Terraria.ID.TileID.WireBulb => "display: shows which wire colours on its tile were last signalled",
			Terraria.ID.TileID.Traps => "output: fires a dart, flame or spear when signalled (it can hurt the player)",
			Terraria.ID.TileID.Explosives => "output: EXPLODES when signalled, destroying blocks around it; undo can't bring those back",
			Terraria.ID.TileID.Teleporter => "output: two teleporters on one wire swap whoever stands on them when signalled",
			Terraria.ID.TileID.Statues => "output: many statues spawn a creature or item when signalled",
			Terraria.ID.TileID.InletPump => "output: pumps liquid in when signalled (to a linked outlet pump); flowed liquid can't be undone",
			Terraria.ID.TileID.OutletPump => "output: pumps liquid out when signalled (from a linked inlet pump); flowed liquid can't be undone",
			_ => null,
		};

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
