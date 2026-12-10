using System.Text.Json.Nodes;
using Terraria;
using Terraria.ID;
using TerrariaBuilder.Compat;

namespace TerrariaBuilder.Building
{
	// A block's shape, named by which corner stays solid:
	//   bottom-right ◢  (a ramp rising to the right: the left side of a roof)
	//   bottom-left  ◣  (a ramp rising to the left: the right side of a roof)
	//   top-right    ◥  (ceiling slopes)
	//   top-left     ◤
	//   half             a half-height block
	//
	// The game's SlopeType names say the same thing: SlopeDownRight is the bottom-right corner
	// solid (◢). Proof from the game's own code: world generation's "smooth world" step gives a
	// tile with open space above and to its left, and ground below-left and to its right (the
	// left edge of a rise), SlopeTile(x, y, 2) = SlopeDownRight. Phases 4 to 7 had these mapped
	// crosswise, which made every roof built from the instructions spiked (fixed Nov 8).
	internal enum Shape : byte { Keep, Full, Half, BottomRight, BottomLeft, TopRight, TopLeft }

	internal static class Shapes
	{
		public static bool TryParse(JsonNode node, out Shape shape, out string error)
		{
			shape = Shape.Keep;
			error = null;
			if (node is null)
				return true;

			string text = node is JsonValue v && v.TryGetValue(out string s) ? s.Trim().ToLowerInvariant() : null;
			shape = text switch {
				"full" or "none" or "solid" or "" => Shape.Full,
				"half" => Shape.Half,
				"bottom-right" or "bottomright" or "◢" => Shape.BottomRight,
				"bottom-left" or "bottomleft" or "◣" => Shape.BottomLeft,
				"top-right" or "topright" or "◥" => Shape.TopRight,
				"top-left" or "topleft" or "◤" => Shape.TopLeft,
				_ => Shape.Keep,
			};
			if (shape == Shape.Keep) {
				error = $"unknown slope \"{text}\": use full, half, bottom-right (◢), bottom-left (◣), top-right (◥) or top-left (◤)";
				return false;
			}
			return true;
		}

		// Platforms can only be flat, half, or stairs (bottom-right / bottom-left).
		public static string CheckAllowed(int tileType, Shape shape)
		{
			if (TileID.Sets.Platforms[tileType] && shape is Shape.TopRight or Shape.TopLeft)
				return "platforms can only be full, half, bottom-right or bottom-left (stairs)";
			if (Main.tileRope[tileType] && shape is not (Shape.Keep or Shape.Full))
				return "ropes and chains can't be sloped or halved";
			return null;
		}

		public static Shape Of(GameTile t)
		{
			if (t.IsHalfBlock)
				return Shape.Half;
			return t.Slope switch {
				SlopeType.SlopeDownRight => Shape.BottomRight,
				SlopeType.SlopeDownLeft => Shape.BottomLeft,
				SlopeType.SlopeUpRight => Shape.TopRight,
				SlopeType.SlopeUpLeft => Shape.TopLeft,
				_ => Shape.Full,
			};
		}

		public static void Apply(GameTile t, Shape shape)
		{
			if (shape == Shape.Keep)
				return;
			t.IsHalfBlock = shape == Shape.Half;
			t.Slope = shape switch {
				Shape.BottomRight => SlopeType.SlopeDownRight,
				Shape.BottomLeft => SlopeType.SlopeDownLeft,
				Shape.TopRight => SlopeType.SlopeUpRight,
				Shape.TopLeft => SlopeType.SlopeUpLeft,
				_ => SlopeType.Solid,
			};
		}

		public static string Name(Shape shape) => shape switch {
			Shape.Half => "half",
			Shape.BottomRight => "bottom-right ◢",
			Shape.BottomLeft => "bottom-left ◣",
			Shape.TopRight => "top-right ◥",
			Shape.TopLeft => "top-left ◤",
			_ => "full",
		};
	}
}
