using System;
using System.Text.Json.Nodes;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Map;
using TerrariaBuilder.Bridge;

namespace TerrariaBuilder.World
{
	// render_area: a top-down picture of a rectangle of the world, in the game's map colours.
	// The tile colours are read on the main thread; scaling and PNG encoding happen on the
	// listener's thread so the game doesn't stutter.
	internal static class AreaRenderer
	{
		private const int MaxWidth = 600, MaxHeight = 400;
		private const int TargetPixels = 1200; // automatic scale aims for about this many pixels on the long side
		private const int MaxScale = 8;
		private const int GridEvery = 10;
		private static readonly Color PlayerOutline = new(255, 0, 255);

		private sealed class Capture
		{
			public TileRect Area;
			public Color[] Colors;
			public TileRect? Player;
			public string Error;
		}

		public static CommandResult Run(Args args)
		{
			int x = args.Int("x");
			int y = args.Int("y");
			int width = args.Int("width", 1, MaxWidth);
			int height = args.Int("height", 1, MaxHeight);
			int scale = args.Int("scale", 0, MaxScale, fallback: 0); // 0 = automatic
			if (args.Failed)
				return CommandResult.Fail(args.Error);

			if (!MainThread.TryRun(() => Grab(x, y, width, height), out Capture cap, out string error))
				return CommandResult.Fail(error);
			if (cap.Error != null)
				return CommandResult.Fail(cap.Error);

			TileRect area = cap.Area;
			int s = scale > 0 ? scale : Math.Clamp(TargetPixels / Math.Max(area.Width, area.Height), 1, MaxScale);
			byte[] png = Draw(cap, s);

			return CommandResult.Success(new JsonObject {
				["png_base64"] = Convert.ToBase64String(png),
				["coordinates"] = WorldQuery.CoordinatesNote,
				["area"] = area.ToAreaJson(),
				["scale"] = s,
				["image_size"] = new JsonObject { ["width"] = area.Width * s, ["height"] = area.Height * s },
				["how_to_read"] =
					$"Each tile is a {s} x {s} pixel square in the game's map colours. The top-left pixel is tile ({area.Left}, {area.Top}). " +
					(s >= 3 ? $"Faint lines mark every x and y that is a multiple of {GridEvery}. " : "") +
					"The player, if in view, is outlined in magenta.",
				["player_in_area"] = cap.Player?.ToBoxJson(),
			});
		}

		// Main thread: read the map colour of every tile.
		private static Capture Grab(int x, int y, int width, int height)
		{
			if (Main.gameMenu)
				return new Capture { Error = WorldQuery.NotInWorld };
			if (!TileRect.TryClipToWorld(x, y, width, height, out TileRect area))
				return new Capture { Error = "that area is entirely outside the world" };

			var colors = new Color[area.Width * area.Height];
			for (int j = area.Top; j <= area.Bottom; j++) {
				for (int i = area.Left; i <= area.Right; i++) {
					MapTile mapTile = MapHelper.CreateMapTile(i, j, 255);
					colors[(j - area.Top) * area.Width + (i - area.Left)] = MapHelper.GetMapTileXnaColor(ref mapTile);
				}
			}

			TileRect body = TileRect.OfPlayer(Main.LocalPlayer);
			return new Capture {
				Area = area,
				Colors = colors,
				Player = body.Intersects(area) ? body : null,
			};
		}

		// Listener thread: scale up, draw grid lines and the player outline, encode as PNG.
		private static byte[] Draw(Capture cap, int s)
		{
			TileRect area = cap.Area;
			int w = area.Width * s, h = area.Height * s;
			var rgb = new byte[w * h * 3];

			for (int ty = 0; ty < area.Height; ty++) {
				bool gridRow = s >= 3 && (area.Top + ty) % GridEvery == 0;
				for (int tx = 0; tx < area.Width; tx++) {
					bool gridCol = s >= 3 && (area.Left + tx) % GridEvery == 0;
					Color c = cap.Colors[ty * area.Width + tx];
					Color line = GridShade(c);

					for (int py = 0; py < s; py++) {
						int rowStart = ((ty * s + py) * w + tx * s) * 3;
						for (int px = 0; px < s; px++) {
							Color pc = (gridRow && py == 0) || (gridCol && px == 0) ? line : c;
							int o = rowStart + px * 3;
							rgb[o] = pc.R;
							rgb[o + 1] = pc.G;
							rgb[o + 2] = pc.B;
						}
					}
				}
			}

			if (cap.Player is TileRect p)
				Outline(rgb, w, h, area, p, s);

			return Png.EncodeRgb(rgb, w, h);
		}

		// Darken light colours and lighten dark ones, so grid lines show on sky and in caves.
		private static Color GridShade(Color c)
		{
			float lum = 0.299f * c.R + 0.587f * c.G + 0.114f * c.B;
			return lum > 128
				? new Color((byte)(c.R * 0.78f), (byte)(c.G * 0.78f), (byte)(c.B * 0.78f))
				: new Color((byte)(c.R + (255 - c.R) * 0.22f), (byte)(c.G + (255 - c.G) * 0.22f), (byte)(c.B + (255 - c.B) * 0.22f));
		}

		private static void Outline(byte[] rgb, int w, int h, TileRect area, TileRect body, int s)
		{
			int thickness = Math.Max(1, s / 3);
			int x0 = (Math.Max(body.Left, area.Left) - area.Left) * s;
			int y0 = (Math.Max(body.Top, area.Top) - area.Top) * s;
			int x1 = (Math.Min(body.Right, area.Right) - area.Left + 1) * s - 1;
			int y1 = (Math.Min(body.Bottom, area.Bottom) - area.Top + 1) * s - 1;

			for (int py = y0; py <= y1; py++) {
				for (int px = x0; px <= x1; px++) {
					bool edge = px - x0 < thickness || x1 - px < thickness || py - y0 < thickness || y1 - py < thickness;
					if (!edge || px < 0 || py < 0 || px >= w || py >= h)
						continue;
					int o = (py * w + px) * 3;
					rgb[o] = PlayerOutline.R;
					rgb[o + 1] = PlayerOutline.G;
					rgb[o + 2] = PlayerOutline.B;
				}
			}
		}
	}
}
