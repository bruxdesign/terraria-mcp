using System.Linq;
using System.Text.Json.Nodes;
using Terraria.ID;
using Terraria.ObjectData;
using TerrariaBuilder.Bridge;

namespace TerrariaBuilder.World
{
	// lookup_items: search placeable items by their in-game name and say what each one places.
	internal static class LookupCommand
	{
		public static CommandResult Run(Args args)
		{
			string query = args.Str("query");
			string kind = args.Str("kind", "any");
			int limit = args.Int("limit", 1, 50, fallback: 20);
			if (args.Failed)
				return CommandResult.Fail(args.Error);
			if (kind is not ("any" or "block" or "wall" or "furniture" or "wiring" or "item"))
				return CommandResult.Fail("\"kind\" must be any, block, wall, furniture, wiring or item");

			return CommandRouter.OnMain(() => {
				string key = Names.Normalize(query ?? "");
				if (key.Length == 0)
					return CommandResult.Fail("\"query\" is empty");

				var matches = Names.Items
					.Select(i => (Item: i, Kind: Classify(i), Score: Names.MatchScore(key, i.Key)))
					.Where(m => m.Score >= 0 && (m.Kind != "other" || kind == "item"))
					.Where(m => kind is "any" or "item" || m.Kind == kind || (kind == "block" && m.Kind is "platform" or "rope")
						|| (kind == "furniture" && m.Kind == "wiring"))
					.OrderBy(m => m.Score)
					.ThenBy(m => m.Item.Name.Length)
					.Take(limit)
					.ToList();

				var list = new JsonArray();
				foreach (var (item, itemKind, _) in matches) {
					var entry = new JsonObject {
						["name"] = item.Name,
						["item_id"] = item.Id,
						["kind"] = itemKind,
					};
					if (item.Tile >= 0) {
						entry["tile"] = $"{WorldQuery.TileName(item.Tile)} ({item.Tile})";
						entry["style"] = item.Style;
						if (itemKind == "wiring")
							entry["does"] = Building.Wires.ComponentNote(item.Tile);
						if (itemKind is "furniture" or "wiring") {
							TileObjectData data = TileObjectData.GetTileData(item.Tile, item.Style);
							entry["size"] = data != null ? $"{data.Width}x{data.Height}" : "1x1";
							entry["needs"] = Building.Furniture.Needs(item.Tile, item.Style);
							string refuse = Building.Furniture.RefuseReason(item.Tile);
							if (refuse != null)
								entry["can_place"] = false;
						}
					}
					if (item.Wall > 0)
						entry["wall"] = $"{WorldQuery.WallName(item.Wall)} ({item.Wall})";
					list.Add(entry);
				}

				return CommandResult.Success(new JsonObject {
					["query"] = query,
					["matches"] = list,
					["how_to_use"] =
						"Use the item name as \"block\" or \"wall\" in set_tiles, place_walls and place_blueprint (ropes and chains " +
						"too: they go in the tiles layer, one tile per segment), and as " +
						"\"item\" in place_furniture or \"object\" in a blueprint legend (it picks the right style). " +
						"With kind \"item\", every item matches (weapons, tools, coins...): kind \"other\" means it places nothing; " +
						"any of them can be given with give_items, if the player has switched that on. " +
						"Furniture is positioned by its bottom-left tile. can_place=false marks storage and display " +
						"items (chests, signs, item frames...) the builder doesn't place.",
				});
			});
		}

		private static string Classify(ItemInfo i)
		{
			if (i.Wall > 0)
				return "wall";
			if (i.Tile < 0)
				return "other";
			if (TileID.Sets.Platforms[i.Tile])
				return "platform";
			if (Names.IsRope(i.Tile))
				return "rope";
			if (Building.Wires.ComponentNote(i.Tile) != null)
				return "wiring";
			return Names.IsBuildableBlock(i.Tile) ? "block" : "furniture";
		}
	}
}
