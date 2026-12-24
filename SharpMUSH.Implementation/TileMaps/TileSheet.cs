using SharpMUSH.Library.API;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>Something standing on the ground, for a view that draws it upright.</summary>
/// <param name="Cut">Its picture on the set's <see cref="TileSheet"/>.</param>
/// <param name="X">Where its bottom middle stands, in pixels of the map.</param>
/// <param name="Phase">The frame it starts on.</param>
/// <param name="Light">How much lamp light reaches its foot, 0 to 4.</param>
public readonly record struct TileThing(int Cut, int Variant, int X, int Y, int Phase, int Light);

/// <summary>Every picture of a set that stands on places, on one sheet.</summary>
public sealed class TileSheet
{
	/// <summary>How tall the sheet grows before another column of pictures starts beside the first: any browser can hold it.</summary>
	private const int Tallest = 2048;

	private readonly List<TileSet.Cover> _covers;
	private readonly int _width, _height;

	internal TileSheet(IEnumerable<TileSet.Cover> covers)
	{
		_covers = [.. covers.Distinct()];
		var (cuts, left, top, across) = (new List<MapCutDto>(), 0, 0, 0);
		foreach (var cover in _covers)
		{
			if (top > 0 && top + cover.Picture.Height > Tallest) (left, top, across) = (left + across, 0, 0);
			cuts.Add(new(left, top, cover.Width, cover.Height, cover.Spec.Frames));
			(top, across) = (top + cover.Picture.Height, Math.Max(across, cover.Picture.Width));
			(_width, _height) = (left + across, Math.Max(_height, top));
		}

		Cuts = cuts;
	}

	public IReadOnlyList<MapCutDto> Cuts { get; }

	internal int Number(TileSet.Cover cover) => _covers.IndexOf(cover);

	/// <summary>
	/// The sheet: its pixels are as those of the set's pictures of the ground, lit by each thing's own lamps. A smooth set's
	/// alpha is that light, so its sheet is twice as wide: the right half is grey, as light as the left half's pixel is solid.
	/// </summary>
	public TilePicture Draw(bool smooth)
	{
		var across = smooth ? 2 * _width : _width;
		var sheet = new TilePicture(across, _height, new byte[across * _height * 4]);
		for (var at = 3; at < sheet.Pixels.Length; at += 4) sheet.Pixels[at] = 255;
		for (var number = 0; number < _covers.Count; number++)
		{
			var (cover, cut) = (_covers[number], Cuts[number]);
			for (var y = 0; y < cover.Picture.Height; y++)
			{
				for (var x = 0; x < cover.Picture.Width; x++)
				{
					if (cover.Picture.At(x, y) == 0) continue;
					var at = ((cut.Top + y) * across + cut.Left + x) * 4;
					var (pixel, inX, inY) = (cover.Picture.At(x, y), x % cover.Width, y % cover.Height);
					var lamps = cover.Spec.Painted.Select(lamp => (lamp.Reach, X: inX - cover.Width / 2 - lamp.X, Y: inY - cover.Height - lamp.Y));
					if (smooth)
					{
						var light = lamps.Select(lamp => SmoothDrawing.Shine(lamp.Reach, lamp.X, lamp.Y)).DefaultIfEmpty(0f).Max();
						(sheet.Pixels[at], sheet.Pixels[at + 1], sheet.Pixels[at + 2]) = ((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel);
						sheet.Pixels[at + 3] = (byte)(SmoothDrawing.Unlit - (int)(light * SmoothDrawing.LightSteps + 0.5f));
						sheet.Pixels.AsSpan(at + 4 * _width, 3).Fill((byte)(pixel >>> 24));
						continue;
					}

					(sheet.Pixels[at], sheet.Pixels[at + 2]) = ((byte)pixel, (byte)(pixel >> 8));
					sheet.Pixels[at + 1] = lamps.Select(lamp => TileDrawing.Shine(lamp.Reach, lamp.X, lamp.Y, inX, inY)).DefaultIfEmpty((byte)0).Max();
				}
			}
		}

		return sheet;
	}
}

/// <summary>Smoke that rises over a map.</summary>
/// <param name="X">Where the foot of what it rises from is, in pixels of the map.</param>
/// <param name="From">How far over the foot it starts, in tiles.</param>
public readonly record struct TileSmoke(Library.Models.Packages.TileSmokeSpec Spec, int X, int Y, double From);
