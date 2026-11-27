using System;
using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.World
{
	// get_context: where the player is and what's around them. Runs on the main thread.
	internal static class ContextCommand
	{
		public static CommandResult Run()
		{
			if (!Host.InWorld)
				return CommandResult.Fail(WorldQuery.NotInWorld);

			Player p = Players.Builder;
			if (p == null)
				return CommandResult.Fail(Host.NoPlayerMessage);
			TileRect body = TileRect.OfPlayer(p);
			int centerX = (int)(p.Center.X / 16f);

			// The first thing to stand on below the player's feet (within 60 tiles).
			int? groundBelow = null;
			for (int j = body.Bottom + 1; j < Math.Min(Main.maxTilesY, body.Bottom + 61); j++) {
				if (WorldQuery.IsGround(Tiles.At(centerX, j))) {
					groundBelow = j;
					break;
				}
			}

			return CommandResult.Success(new JsonObject {
				["coordinates"] = WorldQuery.CoordinatesNote,
				["player"] = new JsonObject {
					["x"] = centerX,
					["feet_y"] = body.Bottom,
					["body"] = body.ToBoxJson(),
					["facing"] = p.direction == 1 ? "right" : "left",
					["ground_y_below"] = groundBelow,
					["standing_on_ground"] = groundBelow == body.Bottom + 1,
				},
				["layer"] = Layer(p),
				["biomes"] = Biomes(p),
				["time"] = new JsonObject {
					["clock"] = Clock(),
					["is_day"] = Main.dayTime,
				},
				["paused"] = Main.gamePaused,
				["world"] = new JsonObject {
					["name"] = Main.worldName,
					["width"] = Main.maxTilesX,
					["height"] = Main.maxTilesY,
					["surface_y"] = (int)Main.worldSurface,
					["cavern_y"] = (int)Main.rockLayer,
					["underworld_y"] = Main.maxTilesY - 200,
					["spawn"] = new JsonObject { ["x"] = Main.spawnTileX, ["y"] = Main.spawnTileY },
					["difficulty"] = Difficulty(),
					["hardmode"] = Main.hardMode,
				},
			});
		}

		private static string Layer(Player p)
		{
			if (p.ZoneSkyHeight) return "space";
			if (p.ZoneOverworldHeight) return "surface";
			if (p.ZoneDirtLayerHeight) return "underground";
			if (p.ZoneRockLayerHeight) return "cavern";
			if (p.ZoneUnderworldHeight) return "underworld";
			return "unknown";
		}

		private static JsonArray Biomes(Player p)
		{
			var list = new JsonArray();
			void Add(bool inZone, string name) {
				if (inZone)
					list.Add(name);
			}

			Add(p.ZoneCorrupt, "corruption");
			Add(p.ZoneCrimson, "crimson");
			Add(p.ZoneHallow, "hallow");
			Add(p.ZoneJungle, "jungle");
			Add(p.ZoneSnow, "snow");
			Add(p.ZoneDesert, "desert");
			Add(p.ZoneUndergroundDesert, "underground desert");
			Add(p.ZoneBeach, "ocean");
			Add(p.ZoneDungeon, "dungeon");
			Add(p.ZoneGlowshroom, "glowing mushroom");
			Add(p.ZoneMeteor, "meteorite");
			Add(p.ZoneGranite, "granite cave");
			Add(p.ZoneMarble, "marble cave");
			Add(p.ZoneHive, "bee hive");
			Add(p.ZoneLihzhardTemple, "jungle temple");
			Add(p.ZoneShimmer, "shimmer");
			Add(p.ZoneGraveyard, "graveyard");

			if (list.Count == 0)
				list.Add("forest");
			return list;
		}

		// Terraria's day starts at 4:30 AM and lasts 54000 ticks; night starts at 7:30 PM.
		private static string Clock()
		{
			double t = Main.time + (Main.dayTime ? 0 : 54000.0);
			double hours = t / 3600.0 + 4.5;
			if (hours >= 24)
				hours -= 24;
			int hh = (int)hours;
			int mm = (int)((hours - hh) * 60);
			return $"{hh:00}:{mm:00}";
		}

		private static string Difficulty() => Main.GameMode switch {
			GameModeID.Normal => "classic",
			GameModeID.Expert => "expert",
			GameModeID.Master => "master",
			GameModeID.Creative => "journey",
			_ => "unknown",
		};
	}
}
