using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaBuilder.World
{
	// Turns "GrayBrick", "gray brick", "38" or 38 into a game ID. Case, spaces and
	// punctuation don't matter. Unknown names get a short list of close matches.
	internal static class Names
	{
		private static Dictionary<string, int> _tiles;
		private static Dictionary<string, int> _walls;

		public static void Reset()
		{
			_tiles = null;
			_walls = null;
		}

		// A block or platform that can be placed one tile at a time.
		public static bool IsBuildableBlock(int type) =>
			TileID.Sets.Platforms[type] || (Main.tileSolid[type] && !Main.tileFrameImportant[type]);

		public static bool TryResolveBlock(JsonNode node, out int type, out string error)
		{
			_tiles ??= BuildIndex(TileLoader.TileCount, WorldQuery.TileName);
			if (!TryResolve(node, _tiles, 0, TileLoader.TileCount, WorldQuery.TileName, "block", out type, out error))
				return false;
			if (!IsBuildableBlock(type)) {
				error = $"{WorldQuery.TileName(type)} ({type}) isn't a plain block or platform. Furniture and decorations come in a later phase.";
				return false;
			}
			return true;
		}

		public static bool TryResolveWall(JsonNode node, out int type, out string error)
		{
			_walls ??= BuildIndex(WallLoader.WallCount, WorldQuery.WallName);
			return TryResolve(node, _walls, 1, WallLoader.WallCount, WorldQuery.WallName, "wall", out type, out error);
		}

		private static bool TryResolve(JsonNode node, Dictionary<string, int> index, int min, int count,
			Func<int, string> nameOf, string kind, out int type, out string error)
		{
			type = -1;
			error = null;

			string text = null;
			if (node is JsonValue v) {
				if (v.TryGetValue(out int id))
					return CheckId(id, min, count, kind, out type, out error);
				if (v.TryGetValue(out string s))
					text = s.Trim();
			}
			if (string.IsNullOrEmpty(text)) {
				error = $"give the {kind} as a name or ID";
				return false;
			}
			if (int.TryParse(text, out int parsed))
				return CheckId(parsed, min, count, kind, out type, out error);

			string key = Normalize(text);
			if (index.TryGetValue(key, out type))
				return true;

			// Close matches: names containing what was typed, then names within a few typos of it.
			int maxTypos = Math.Max(2, key.Length / 3); // 2 covers swapped letters ("stoen" -> "stone")
			List<string> close = index
				.Select(kv => (kv.Value, Score: kv.Key.Contains(key) ? 0 : 1 + Distance(key, kv.Key)))
				.Where(m => m.Score == 0 || m.Score - 1 <= maxTypos)
				.OrderBy(m => m.Score)
				.Select(m => m.Value)
				.Distinct()
				.Take(8)
				.Select(id => $"{nameOf(id)} ({id})")
				.ToList();
			error = $"no {kind} called \"{text}\"" + (close.Count > 0 ? $"; close matches: {string.Join(", ", close)}" : "");
			type = -1;
			return false;
		}

		private static bool CheckId(int id, int min, int count, string kind, out int type, out string error)
		{
			if (id < min || id >= count) {
				type = -1;
				error = $"{kind} ID {id} doesn't exist (valid: {min} to {count - 1})";
				return false;
			}
			type = id;
			error = null;
			return true;
		}

		private static Dictionary<string, int> BuildIndex(int count, Func<int, string> nameOf)
		{
			var index = new Dictionary<string, int>();
			for (int t = 0; t < count; t++) {
				string name = nameOf(t);
				index.TryAdd(Normalize(name), t);
				int slash = name.IndexOf('/');
				if (slash >= 0)
					index.TryAdd(Normalize(name[(slash + 1)..]), t); // modded: "Mod/Name" or just "Name"
			}
			return index;
		}

		// Edit distance: how many single-letter changes turn a into b.
		private static int Distance(string a, string b)
		{
			if (Math.Abs(a.Length - b.Length) > 4)
				return 99;
			var prev = new int[b.Length + 1];
			var cur = new int[b.Length + 1];
			for (int j = 0; j <= b.Length; j++)
				prev[j] = j;
			for (int i = 1; i <= a.Length; i++) {
				cur[0] = i;
				for (int j = 1; j <= b.Length; j++) {
					int cost = a[i - 1] == b[j - 1] ? 0 : 1;
					cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
				}
				(prev, cur) = (cur, prev);
			}
			return prev[b.Length];
		}

		private static string Normalize(string s) =>
			new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
	}
}
