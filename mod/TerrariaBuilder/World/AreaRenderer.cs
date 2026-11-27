using System;
using System.Text.Json.Nodes;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Map;
using TerrariaBuilder.Bridge;
using TerrariaBuilder.Building;
using TerrariaBuilder.Compat;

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
			public Shape[] Shapes;     // per tile: Full, Half or a slope (drawn as a triangle at scale 3+)
			public Color[] Behind;     // for shaped tiles: the colour of the cut-away part
			public byte[] Wires;       // per tile: wire colours (Wires mask), when the overlay is on
			public bool[] Actuators;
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
			bool wires = args.Bool("wires", false);
			if (args.Failed)
				return CommandResult.Fail(args.Error);

			if (!MainThread.TryRun(() => Grab(x, y, width, height, wires), out Capture cap, out string error))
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
					(s >= 3 ? $"Faint lines mark every x and y that is a multiple of {GridEvery}. " +
						"Sloped and half blocks are drawn in their real shape (a triangle or a half square), so you can check that roof edges slope the right way. " : "") +
					(wires && s >= 3 ? "Wire is drawn as thin lines joining tile centres (red, blue, green, yellow; each colour slightly offset so parallel wires stay apart); actuators are small orange squares in a tile's top-left corner. " : "") +
					(wires && s < 3 ? "Wire isn't drawn below scale 3; ask for a smaller area or scale 3+. " : "") +
					"The player, if in view, is outlined in magenta.",
				["player_in_area"] = cap.Player?.ToBoxJson(),
			});
		}

		// Main thread: read the map colour of every tile.
		private static Capture Grab(int x, int y, int width, int height, bool wires)
		{
			if (Main.gameMenu)
				return new Capture { Error = WorldQuery.NotInWorld };
			if (!TileRect.TryClipToWorld(x, y, width, height, out TileRect area))
				return new Capture { Error = "that area is entirely outside the world" };

			int n = area.Width * area.Height;
			var colors = new Color[n];
			var shapes = new Shape[n];
			var behind = new Color[n];
			byte[] wireMasks = wires ? new byte[n] : null;
			bool[] actuators = wires ? new bool[n] : null;
			for (int j = area.Top; j <= area.Bottom; j++) {
				for (int i = area.Left; i <= area.Right; i++) {
					int k = (j - area.Top) * area.Width + (i - area.Left);
					colors[k] = MapColor(i, j);
					GameTile t = Tiles.At(i, j);
					shapes[k] = t.HasTile ? Shapes.Of(t) : Shape.Full;
					if (shapes[k] != Shape.Full)
						behind[k] = BehindColor(i, j, colors[k]);
					if (wires) {
						wireMasks[k] = (byte)Building.Wires.Get(t);
						actuators[k] = t.HasActuator;
					}
				}
			}

			TileRect body = TileRect.OfPlayer(Players.Builder);
			return new Capture {
				Area = area,
				Colors = colors,
				Shapes = shapes,
				Behind = behind,
				Wires = wireMasks,
				Actuators = actuators,
				Player = body.Intersects(area) ? body : null,
			};
		}

		private static Color MapColor(int i, int j)
		{
			MapTile mapTile = MapHelper.CreateMapTile(i, j, 255);
			return MapHelper.GetMapTileXnaColor(ref mapTile);
		}

		// What shows through the cut-away part of a sloped or half block: the nearest neighbour that
		// isn't a solid block (above first, as for a roof against the sky), else a darker shade.
		private static Color BehindColor(int i, int j, Color own)
		{
			foreach ((int dx, int dy) in new[] { (0, -1), (-1, 0), (1, 0), (0, 1) }) {
				int x = i + dx, y = j + dy;
				if (!WorldGen.InWorld(x, y))
					continue;
				GameTile n = Tiles.At(x, y);
				if (!n.HasTile || !Main.tileSolid[n.TileType] || Main.tileSolidTop[n.TileType])
					return MapColor(x, y);
			}
			return new Color((byte)(own.R * 0.45f), (byte)(own.G * 0.45f), (byte)(own.B * 0.45f));
		}

		// Is pixel (px, py) of an s x s tile part of the block, for this shape?
		private static bool Solid(Shape shape, int px, int py, int s) => shape switch {
			Shape.BottomRight => px + py >= s - 1,   // ◢
			Shape.BottomLeft => py >= px,            // ◣
			Shape.TopRight => px >= py,              // ◥
			Shape.TopLeft => px + py <= s - 1,       // ◤
			Shape.Half => py >= s / 2,
			_ => true,
		};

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
					int k = ty * area.Width + tx;
					Color c = cap.Colors[k];
					Shape shape = s >= 3 ? cap.Shapes[k] : Shape.Full;
					Color back = cap.Behind[k];

					for (int py = 0; py < s; py++) {
						int rowStart = ((ty * s + py) * w + tx * s) * 3;
						for (int px = 0; px < s; px++) {
							Color fill = shape == Shape.Full || Solid(shape, px, py, s) ? c : back;
							Color pc = (gridRow && py == 0) || (gridCol && px == 0) ? GridShade(fill) : fill;
							int o = rowStart + px * 3;
							rgb[o] = pc.R;
							rgb[o + 1] = pc.G;
							rgb[o + 2] = pc.B;
						}
					}
				}
			}

			if (cap.Wires != null && s >= 3)
				DrawWires(rgb, w, h, cap, s);

			if (cap.Player is TileRect p)
				Outline(rgb, w, h, area, p, s);

			return Png.EncodeRgb(rgb, w, h);
		}

		private static readonly (int Mask, Color Color, int Offset)[] WireStyles = {
			(Building.Wires.Red, new Color(255, 45, 45), -3),
			(Building.Wires.Blue, new Color(60, 130, 255), -1),
			(Building.Wires.Green, new Color(40, 210, 70), 1),
			(Building.Wires.Yellow, new Color(255, 225, 40), 3),
		};
		private static readonly Color ActuatorColor = new(255, 140, 30);

		// Each colour is a thin line through the tile centres it joins, slightly offset per colour;
		// a tile with no same-colour neighbour gets a dot. Actuators are small orange squares.
		private static void DrawWires(byte[] rgb, int w, int h, Capture cap, int s)
		{
			TileRect area = cap.Area;
			int thick = s >= 6 ? 2 : 1;
			void Fill(int x0, int y0, int x1, int y1, Color c)
			{
				for (int y = Math.Max(0, y0); y <= Math.Min(h - 1, y1); y++) {
					for (int x = Math.Max(0, x0); x <= Math.Min(w - 1, x1); x++) {
						int o = (y * w + x) * 3;
						rgb[o] = c.R;
						rgb[o + 1] = c.G;
						rgb[o + 2] = c.B;
					}
				}
			}
			int Mask(int tx, int ty) =>
				tx < 0 || ty < 0 || tx >= area.Width || ty >= area.Height ? 0 : cap.Wires[ty * area.Width + tx];

			for (int ty = 0; ty < area.Height; ty++) {
				for (int tx = 0; tx < area.Width; tx++) {
					int m = Mask(tx, ty);
					foreach ((int bit, Color color, int offset) in WireStyles) {
						if ((m & bit) == 0)
							continue;
						int pos = s / 2 + (int)Math.Round(offset * s / 10.0) - thick / 2;
						int cx = tx * s + pos, cy = ty * s + pos;
						bool right = (Mask(tx + 1, ty) & bit) != 0, down = (Mask(tx, ty + 1) & bit) != 0;
						bool left = (Mask(tx - 1, ty) & bit) != 0, up = (Mask(tx, ty - 1) & bit) != 0;
						if (right)
							Fill(cx, cy, cx + s + thick - 1, cy + thick - 1, color);
						if (down)
							Fill(cx, cy, cx + thick - 1, cy + s + thick - 1, color);
						if (!right && !down && !left && !up)
							Fill(cx - 1, cy - 1, cx + thick, cy + thick, color);   // a lone wired tile
						else
							Fill(cx, cy, cx + thick - 1, cy + thick - 1, color);
					}
					if (cap.Actuators[ty * area.Width + tx]) {
						int size = Math.Max(2, s / 3);
						Fill(tx * s + 1, ty * s + 1, tx * s + size, ty * s + size, ActuatorColor);
					}
				}
			}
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
