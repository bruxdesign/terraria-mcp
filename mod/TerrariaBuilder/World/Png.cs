using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace TerrariaBuilder.World
{
	// A minimal PNG writer (8-bit RGB). Runs off the main thread and needs no graphics device.
	internal static class Png
	{
		private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
		private static readonly uint[] CrcTable = BuildCrcTable();

		public static byte[] EncodeRgb(byte[] rgb, int width, int height)
		{
			int stride = width * 3;
			if (rgb.Length != stride * height)
				throw new ArgumentException("pixel buffer doesn't match the image size");

			using var png = new MemoryStream();
			png.Write(Signature);

			var header = new byte[13];
			WriteBigEndian(header, 0, (uint)width);
			WriteBigEndian(header, 4, (uint)height);
			header[8] = 8; // bits per channel
			header[9] = 2; // colour type: RGB
			WriteChunk(png, "IHDR", header);

			byte[] compressed;
			using (var buffer = new MemoryStream()) {
				using (var z = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true)) {
					var row = new byte[stride + 1];
					row[0] = 1; // "Sub" filter: store each byte as the difference from the pixel to its left
					for (int y = 0; y < height; y++) {
						int start = y * stride;
						for (int i = 0; i < stride; i++) {
							byte left = i >= 3 ? rgb[start + i - 3] : (byte)0;
							row[i + 1] = (byte)(rgb[start + i] - left);
						}
						z.Write(row, 0, row.Length);
					}
				}
				compressed = buffer.ToArray();
			}
			WriteChunk(png, "IDAT", compressed);
			WriteChunk(png, "IEND", Array.Empty<byte>());

			return png.ToArray();
		}

		private static void WriteChunk(Stream s, string type, byte[] data)
		{
			var four = new byte[4];
			WriteBigEndian(four, 0, (uint)data.Length);
			s.Write(four);

			byte[] typeBytes = Encoding.ASCII.GetBytes(type);
			s.Write(typeBytes);
			s.Write(data);

			uint crc = 0xFFFFFFFFu;
			crc = UpdateCrc(crc, typeBytes);
			crc = UpdateCrc(crc, data);
			WriteBigEndian(four, 0, crc ^ 0xFFFFFFFFu);
			s.Write(four);
		}

		private static uint UpdateCrc(uint crc, byte[] data)
		{
			foreach (byte b in data)
				crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
			return crc;
		}

		private static uint[] BuildCrcTable()
		{
			var table = new uint[256];
			for (uint n = 0; n < 256; n++) {
				uint c = n;
				for (int k = 0; k < 8; k++)
					c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
				table[n] = c;
			}
			return table;
		}

		private static void WriteBigEndian(byte[] buffer, int offset, uint value)
		{
			buffer[offset] = (byte)(value >> 24);
			buffer[offset + 1] = (byte)(value >> 16);
			buffer[offset + 2] = (byte)(value >> 8);
			buffer[offset + 3] = (byte)value;
		}
	}
}
