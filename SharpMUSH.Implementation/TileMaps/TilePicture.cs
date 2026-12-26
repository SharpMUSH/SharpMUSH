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

	/// <summary>
	/// The picture with <paramref name="over"/> drawn on it wherever that has a pixel. Both hold frames of <paramref name="width"/> by <paramref name="height"/>
	/// pixels, two to a row, and the one with fewer repeats them.
	/// </summary>
	/// <param name="page">The page of the colours that <paramref name="over"/> has on page 0; 0 for pictures that hold colours.</param>
	public TilePicture Under(TilePicture over, int width, int height, int page)
	{
		var (own, others) = (Frames(this), Frames(over));
		var picture = this;
		if (others > own)
		{
			var across = Math.Min(others, 2) * width;
			picture = new(across, (others + 1) / 2 * height, new byte[across * ((others + 1) / 2) * height * 4]);
			for (var frame = 0; frame < others; frame++)
				for (var y = 0; y < height; y++) Row(this, frame % own, y).CopyTo(Row(picture, frame, y));
		}

		for (var frame = 0; frame < Math.Max(own, others); frame++)
		{
			for (var y = 0; y < height; y++)
			{
				var from = Row(over, frame % others, y);
				var to = Row(picture, frame, y);
				for (var at = 0; at < from.Length; at += 4)
				{
					if (from[at + 3] == 0 || page > 0 && from[at] == 0) continue;
					from.Slice(at, 4).CopyTo(to[at..]);
					if (page > 0 && to[at + 2] == 0) to[at + 2] = (byte)page;
				}
			}
		}

		return picture;

		int Frames(TilePicture of) => of.Width / width * (of.Height / height);
		Span<byte> Row(TilePicture of, int frame, int y) => of.Pixels.AsSpan(((frame / 2 * height + y) * of.Width + frame % 2 * width) * 4, width * 4);
	}

	/// <summary>One sheet of objects with <paramref name="below"/> under it. A sheet that is <paramref name="paired"/> has the opacity of its left half in its right half.</summary>
	/// <param name="page">As <see cref="Under"/> has it.</param>
	public TilePicture Above(TilePicture below, int page, bool paired)
	{
		var halves = paired ? 2 : 1;
		var width = Math.Max(Width, below.Width);
		var sheet = new TilePicture(width, Height + below.Height, new byte[width * (Height + below.Height) * 4]);
		for (var at = 3; at < sheet.Pixels.Length; at += 4) sheet.Pixels[at] = 255;
		foreach (var (part, top, own) in ((TilePicture, int, int)[])[(this, 0, 0), (below, Height, page)])
		{
			var across = part.Width / halves * 4;
			for (var y = 0; y < part.Height; y++)
			{
				for (var half = 0; half < halves; half++)
				{
					var to = sheet.Pixels.AsSpan(((top + y) * width + half * width / halves) * 4, across);
					part.Pixels.AsSpan(y * part.Width * 4 + half * across, across).CopyTo(to);
					if (own == 0) continue;
					for (var at = 0; at < across; at += 4)
						if (to[at] != 0 && to[at + 2] == 0) to[at + 2] = (byte)own;
				}
			}
		}

		return sheet;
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
