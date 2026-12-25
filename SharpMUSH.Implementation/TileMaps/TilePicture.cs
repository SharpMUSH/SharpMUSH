using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Pixels, four bytes each (red, green, blue, alpha), a row at a time from the top left.</summary>
public sealed record TilePicture(int Width, int Height, byte[] Pixels)
{
	/// <summary>Empties every pixel outside a box, in each of the frames, <paramref name="side"/> pixels each way, the picture holds.</summary>
	public TilePicture Within(int side, int left, int top, int right, int bottom)
	{
		for (var y = 0; y < Height; y++)
		{
			var row = Pixels.AsSpan(y * Width * 4, Width * 4);
			if (y % side < top || y % side >= bottom)
			{
				row.Clear();
				continue;
			}

			for (var frame = 0; frame < Width; frame += side)
			{
				if (left > 0) row.Slice(frame * 4, Math.Min(left, side) * 4).Clear();
				if (right < side) row[((frame + Math.Max(right, 0)) * 4)..((frame + side) * 4)].Clear();
			}
		}

		return this;
	}
}

/// <summary>Reads and writes the pictures a tile set is drawn from and with. The server supplies one; drawing itself needs none.</summary>
public interface ITilePictureCodec
{
	/// <summary>The picture <paramref name="file"/> holds, PNG or WebP, or why it cannot be read.</summary>
	Result<TilePicture> Read(byte[] file);

	/// <summary>
	/// <paramref name="picture"/> as a WebP file. It keeps every pixel exactly, or when <paramref name="painted"/> every
	/// alpha exactly and the colours as near as the eye needs, which takes a fraction of the room.
	/// </summary>
	byte[] Write(TilePicture picture, bool painted = false);

	/// <summary>The <paramref name="frames"/>, all of one size, as one WebP file that shows each frame for the time <paramref name="each"/> and then repeats.</summary>
	byte[] Write(IReadOnlyList<TilePicture> frames, TimeSpan each, bool painted);
}
