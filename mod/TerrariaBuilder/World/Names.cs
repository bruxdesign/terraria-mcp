using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace TerrariaBuilder.World
{
	// What a placeable item puts in the world.
	internal sealed record ItemInfo(int Id, string Name, string Key, int Tile, int Style, int Wall);

	// Turns names into game IDs. Accepts in-game item names ("Red Brick", "Ebonwood Platform",
	// "Wood Wall"), internal names ("RedBrick", "Platforms"), or numeric IDs. Case, spaces and
	// punctuation don't matter. Unknown names get a short list of close matches.
	// Must run on the main thread (item names come from the game's language files).
	internal static class Names
	{
		private static Dictionary<string, int> _tiles;
		private static Dictionary<string, int> _walls;
		private static List<ItemInfo> _items;
		private static Dictionary<string, ItemInfo> _blockItems;
		private static Dictionary<string, ItemInfo> _wallItems;
		private static Dictionary<string, ItemInfo> _furnitureItems;
		private static Dictionary<string, ItemInfo> _anyItems;

		public static void Reset()
		{
			_tiles = null;
			_walls = null;
			_items = null;
			_blockItems = null;
			_wallItems = null;
			_furnitureItems = null;
			_anyItems = null;
		}

		// A block or platform that can be placed one tile at a time.
		public static bool IsBuildableBlock(int type) =>
			type >= 0 && (TileID.Sets.Platforms[type] || (Main.tileSolid[type] && !Main.tileFrameImportant[type]));

		// Ropes and chains (Rope, Chain, Vine Rope, Silk Rope, Web Rope): climbable single tiles that
		// the game places like blocks (WorldGen.PlaceTile), not as furniture. They aren't solid and
		// can't be sloped.
		public static bool IsRope(int type) => type >= 0 && type < Main.tileRope.Length && Main.tileRope[type];

		// Anything set_tiles and a blueprint's tiles layer can place: blocks, platforms, ropes.
		public static bool IsTilePlaceable(int type) => IsBuildableBlock(type) || IsRope(type);

		public static IReadOnlyList<ItemInfo> Items
		{
			get {
				EnsureItems();
				return _items;
			}
		}

		// ---------- blocks ----------

		public static bool TryResolveBlock(JsonNode node, out int type, out int style, out string error)
		{
			EnsureItems();
			_tiles ??= BuildIndex(TileLoader.TileCount, WorldQuery.TileName);
			type = -1;
			style = 0;

			if (!TryGetText(node, "block", out string text, out int? id, out error))
				return false;

			if (id.HasValue) {
				if (!CheckId(id.Value, 0, TileLoader.TileCount, "block", out type, out error))
					return false;
			}
			else {
				string key = Normalize(text);
				if (_blockItems.TryGetValue(key, out ItemInfo item)) {
					type = item.Tile;
					style = item.Style;
				}
				else if (!_tiles.TryGetValue(key, out type)) {
					error = NotFound("block", text, key,
						_blockItems.Values.Select(i => (i.Key, Label: $"{i.Name}"))
							.Concat(_tiles.Select(kv => (kv.Key, Label: $"{WorldQuery.TileName(kv.Value)} ({kv.Value})"))));
					return false;
				}
			}

			if (!IsTilePlaceable(type)) {
				error = $"{WorldQuery.TileName(type)} ({type}) isn't a plain block, platform, rope or chain. Furniture and decorations are placed with place_furniture or a blueprint's objects layer.";
				return false;
			}
			return true;
		}

		// ---------- any item (give_items) ----------

		public static bool TryResolveItem(JsonNode node, out ItemInfo item, out string error)
		{
			EnsureItems();
			item = null;
			if (!TryGetText(node, "item", out string text, out int? id, out error))
				return false;

			if (id.HasValue) {
				item = _items.FirstOrDefault(i => i.Id == id.Value);
				if (item == null) {
					error = $"item ID {id.Value} doesn't exist";
					return false;
				}
				return true;
			}
			string key = Normalize(text);
			if (_anyItems.TryGetValue(key, out item))
				return true;
			error = NotFound("item", text, key, _items.Select(i => (i.Key, Label: i.Name)));
			return false;
		}

		// ---------- furniture ----------

		public static bool TryResolveFurniture(JsonNode node, out int type, out int style, out string error)
		{
			EnsureItems();
			_tiles ??= BuildIndex(TileLoader.TileCount, WorldQuery.TileName);
			type = -1;
			style = 0;

			if (!TryGetText(node, "item", out string text, out int? id, out error))
				return false;

			if (id.HasValue) {
				if (!CheckId(id.Value, 0, TileLoader.TileCount, "tile", out type, out error))
					return false;
			}
			else {
				string key = Normalize(text);
				if (_furnitureItems.TryGetValue(key, out ItemInfo item)) {
					type = item.Tile;
					style = item.Style;
				}
				else if (_blockItems.TryGetValue(key, out ItemInfo blockItem)) {
					error = IsRope(blockItem.Tile)
						? $"\"{text}\" is a rope: place it like a block, with set_tiles or a blueprint's tiles layer, one tile per rope segment in a vertical line"
						: $"\"{text}\" is a block, not furniture; place it with set_tiles or a blueprint's tiles layer";
					return false;
				}
				else if (!_tiles.TryGetValue(key, out type)) {
					error = NotFound("furniture item", text, key, _furnitureItems.Values.Select(i => (i.Key, Label: i.Name)));
					return false;
				}
			}

			if (IsTilePlaceable(type)) {
				error = IsRope(type)
					? $"{WorldQuery.TileName(type)} is a rope: place it like a block, with set_tiles or a blueprint's tiles layer"
					: $"{WorldQuery.TileName(type)} is a block, not furniture; place it with set_tiles or a blueprint's tiles layer";
				return false;
			}
			return true;
		}

		// ---------- walls ----------

		public static bool TryResolveWall(JsonNode node, out int type, out string error)
		{
			EnsureItems();
			_walls ??= BuildIndex(WallLoader.WallCount, WorldQuery.WallName);
			type = -1;

			if (!TryGetText(node, "wall", out string text, out int? id, out error))
				return false;
			if (id.HasValue)
				return CheckId(id.Value, 1, WallLoader.WallCount, "wall", out type, out error);

			string key = Normalize(text);
			if (_wallItems.TryGetValue(key, out ItemInfo item)) {
				type = item.Wall;
				return true;
			}
			if (_walls.TryGetValue(key, out type) && type > 0)
				return true;

			error = NotFound("wall", text, key,
				_wallItems.Values.Select(i => (i.Key, Label: i.Name))
					.Concat(_walls.Where(kv => kv.Value > 0).Select(kv => (kv.Key, Label: $"{WorldQuery.WallName(kv.Value)} ({kv.Value})"))));
			type = -1;
			return false;
		}

		// ---------- paint ----------

		private static readonly string[] PaintNames = {
			"None", "Red", "Orange", "Yellow", "Lime", "Green", "Teal", "Cyan", "Sky Blue", "Blue",
			"Purple", "Violet", "Pink", "Deep Red", "Deep Orange", "Deep Yellow", "Deep Lime", "Deep Green",
			"Deep Teal", "Deep Cyan", "Deep Sky Blue", "Deep Blue", "Deep Purple", "Deep Violet", "Deep Pink",
			"Black", "White", "Gray", "Brown", "Shadow", "Negative",
		};

		public static string PaintName(int paint) =>
			paint >= 0 && paint < PaintNames.Length ? PaintNames[paint] : $"Paint{paint}";

		public static bool TryResolvePaint(JsonNode node, out int paint, out string error)
		{
			paint = -1;
			if (!TryGetText(node, "paint", out string text, out int? id, out error))
				return false;
			if (id.HasValue)
				return CheckId(id.Value, 0, PaintNames.Length, "paint", out paint, out error);

			string key = Normalize(text).Replace("paint", "");
			if (key is "" or "no" or "clear")
				key = "none";
			if (key == "grey")
				key = "gray";
			for (int p = 0; p < PaintNames.Length; p++) {
				if (Normalize(PaintNames[p]) == key) {
					paint = p;
					return true;
				}
			}
			error = $"no paint called \"{text}\"; choose from: {string.Join(", ", PaintNames)}";
			return false;
		}

		// ---------- searching (lookup_items) ----------

		// Lower is better: 0 exact, 1 starts with, 2 contains, 3+ a few typos away. -1 = no match.
		public static int MatchScore(string query, string key)
		{
			if (key == query) return 0;
			if (key.StartsWith(query)) return 1;
			if (key.Contains(query)) return 2;
			int d = Distance(query, key);
			return d <= Math.Max(2, query.Length / 3) ? 3 + d : -1;
		}

		public static string Normalize(string s) =>
			new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

		// ---------- internals ----------

		private static void EnsureItems()
		{
			if (_items != null)
				return;

			var items = new List<ItemInfo>();
			var blockItems = new Dictionary<string, ItemInfo>();
			var wallItems = new Dictionary<string, ItemInfo>();
			var furnitureItems = new Dictionary<string, ItemInfo>();
			var anyItems = new Dictionary<string, ItemInfo>();

			for (int i = 1; i < ItemLoader.ItemCount; i++) {
				if (!ContentSamples.ItemsByType.TryGetValue(i, out Item sample))
					continue;
				string name = Lang.GetItemNameValue(i);
				if (string.IsNullOrWhiteSpace(name))
					continue;

				var info = new ItemInfo(i, name, Normalize(name), sample.createTile, sample.placeStyle, sample.createWall);
				items.Add(info);
				anyItems.TryAdd(info.Key, info);
				if (IsTilePlaceable(info.Tile))
					blockItems.TryAdd(info.Key, info);
				else if (info.Tile >= 0)
					furnitureItems.TryAdd(info.Key, info);
				if (info.Wall > 0)
					wallItems.TryAdd(info.Key, info);
			}

			_items = items;
			_blockItems = blockItems;
			_wallItems = wallItems;
			_furnitureItems = furnitureItems;
			_anyItems = anyItems;
		}

		private static bool TryGetText(JsonNode node, string kind, out string text, out int? id, out string error)
		{
			text = null;
			id = null;
			error = null;
			if (node is JsonValue v) {
				if (v.TryGetValue(out int n)) {
					id = n;
					return true;
				}
				if (v.TryGetValue(out string s))
					text = s.Trim();
			}
			if (string.IsNullOrEmpty(text)) {
				error = $"give the {kind} as a name or ID";
				return false;
			}
			if (int.TryParse(text, out int parsed))
				id = parsed;
			return true;
		}

		private static string NotFound(string kind, string text, string key, IEnumerable<(string Key, string Label)> candidates)
		{
			List<string> close = candidates
				.Select(c => (c.Label, Score: MatchScore(key, c.Key)))
				.Where(c => c.Score >= 0)
				.OrderBy(c => c.Score)
				.Select(c => c.Label)
				.Distinct()
				.Take(8)
				.ToList();
			return $"no {kind} called \"{text}\"" +
				(close.Count > 0 ? $"; close matches: {string.Join(", ", close)}" : "; try lookup_items to search");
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
	}
}
