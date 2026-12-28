using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Implementation.TileMaps;

/// <summary>One object on the map, for a view that draws objects upright.</summary>
/// <param name="Cut">Its picture on the set's <see cref="TileSheet"/>.</param>
/// <param name="X">The position of the middle of its bottom edge, in pixels of the map.</param>
/// <param name="Phase">The frame it starts on.</param>
/// <param name="Light">The lamp light on the ground where it stands, 0 to 4.</param>
/// <param name="Lying">How many pixels of its height are its length along the floor.</param>
/// <param name="Height">How high that ground is.</param>
public readonly record struct TileThing(int Cut, int Variant, int X, int Y, int Phase, int Light, int Lying = 0, int Height = 0)
{
	/// <summary>The length along the floor of what is on the face of a wall.</summary>
	public const int OnWall = -1;
}

/// <summary>
/// All the object pictures of a tile set on one sheet. A picture with a depth is cut into slices. Each slice holds the pixels that are about the
/// same distance behind the front, and the 3D view draws it at that distance.
/// </summary>
public sealed class TileSheet
{
	/// <summary>The height in pixels at which the sheet is made twice as wide instead. Every browser can load a picture of this size.</summary>
	private const int Tallest = 2048;

	/// <summary>The height in pixels at which a sheet that is already <see cref="Tallest"/> wide is made twice as wide once more.</summary>
	private const int TallestWide = 4096;

	/// <summary>
	/// The number of slices for each tile of depth; the number of pixels each slice shares with the slice in front, so that no gap shows between them;
	/// and the number of empty pixels around each slice, so that slices do not run into each other when the sheet is drawn smaller.
	/// </summary>
	private const int SlicesToATile = 16, Again = 2, Around = 2;

	/// <summary>A picture or slice on the sheet: its position in the original picture, and its pixels, with the frames of its animation one below another.</summary>
	/// <param name="Up">The height of its lowest row above the ground.</param>
	/// <param name="Back">Its distance behind the front of the picture.</param>
	/// <param name="Cover">The picture it is from; null for the face of a wall.</param>
	private sealed record Piece(TileSet.Cover? Cover, int X, int Y, TileSet.Art Pixels, int Up = 0, int Back = 0)
	{
		/// <summary>Whether the lamps in the picture light it.</summary>
		public bool Lit { get; init; } = true;

		public int Left { get; set; }
		public int Top { get; set; }

		public int Width => Pixels.Width;
		public int Height => Pixels.Height / (Cover?.Spec.Frames ?? 1);
	}

	/// <summary>A picture's pieces on the sheet: itself, the slices of each of its variants, or both.</summary>
	private sealed class Cut(Piece? whole, List<List<Piece>>? slices)
	{
		public Piece? Whole { get; } = whole;
		public List<List<Piece>>? Slices { get; } = slices;
	}

	/// <summary>Two covers whose file, pixels, depth and lamps are the same, wherever each of them stands.</summary>
	private sealed class SamePicture : IEqualityComparer<TileSet.Cover>
	{
		public static readonly SamePicture Comparer = new();

		public bool Equals(TileSet.Cover? one, TileSet.Cover? other) => ReferenceEquals(one, other)
			|| one is not null && other is not null && (one.Spec.File, one.Width, one.Height, one.Spec.Variants, one.Spec.Frames, one.Spec.Float) == (other.Spec.File, other.Width, other.Height, other.Spec.Variants, other.Spec.Frames, other.Spec.Float)
				&& one.Spec.Painted.SequenceEqual(other.Spec.Painted) && Same(one.Picture, other.Picture) && Same(one.Back, other.Back);

		public int GetHashCode(TileSet.Cover cover) => HashCode.Combine(cover.Spec.File, cover.Width, cover.Height, cover.Spec.Variants, cover.Spec.Frames);

		private static bool Same(TileSet.Art? one, TileSet.Art? other) =>
			ReferenceEquals(one, other) || one is not null && other is not null && one.Width == other.Width && one.Pixels.AsSpan().SequenceEqual(other.Pixels);
	}

	private readonly List<TileSet.Cover> _covers;
	private readonly List<Piece> _pieces = [];
	private readonly int _width, _height;

	/// <param name="shade">Takes a pixel and gives the darker pixel used in shadow.</param>
	/// <param name="wall">The face of the walls between rooms, for a set that has one.</param>
	/// <param name="face">For a picture that is a piece of a wall whose places join, what its sides look like; null for any other.</param>
	/// <param name="roofs">The pictures that are drawn as solid buildings. Each is on the sheet in one piece.</param>
	/// <param name="hangs">Whether a picture lies on the face of a wall between rooms. As a solid it would be inside the wall.</param>
	internal TileSheet(IEnumerable<TileSet.Cover> covers, int side, Func<int, int> shade, TileSet.Art? wall = null, Func<TileSet.Cover, TileSet.WallFace?>? face = null,
		IReadOnlyDictionary<TileSet.Cover, TileSet.Roofed>? roofs = null, Func<TileSet.Cover, bool>? hangs = null)
	{
		_covers = [.. covers.Distinct()];
		var thick = Math.Max(1, side / SlicesToATile);
		var faces = _covers.Select(cover => face?.Invoke(cover)).ToList();
		var solids = _covers.Select((cover, number) => Enumerable.Range(0, cover.Spec.Variants)
			.Select(variant => IsBuilding(cover) || hangs?.Invoke(cover) == true ? null : TileSolid.Of(cover, variant, faces[number])).ToList()).ToList();
		var sides = solids.Select((all, number) => all.Select(solid => solid is null ? null : new { Side = Part(number, solid.Side(shade)), Rear = Part(number, solid.Rear(shade)) }).ToList()).ToList();
		// Grounds that have the same picture, such as the trees of a meadow and of a forest, share it on the sheet. A solid building has its own.
		var shared = new Dictionary<TileSet.Cover, Cut>(SamePicture.Comparer);
		var cuts = _covers.Select((cover, number) => (Cover: cover, Cut: IsBuilding(cover) || solids[number].Any(solid => solid is not null) ? Made(cover, number)
			: shared.TryGetValue(cover, out var same) ? same : shared[cover] = Made(cover, number))).ToList();
		var whole = cuts.Select(cut => cut.Cut.Whole).ToList();
		var once = cuts.Select(cut => cut.Cut).Distinct().ToList();
		_pieces = [.. once.Select(cut => cut.Whole).OfType<Piece>(), .. once.SelectMany(cut => cut.Slices ?? []).SelectMany(slices => slices), .. sides.SelectMany(parts => parts).SelectMany(part => part is null ? (Piece[])[] : [part.Side, part.Rear])];
		var room = wall is null ? null : new Piece(null, 0, 0, wall);
		if (room is not null) _pieces.Add(room);
		_width = 256;
		while (_width < _pieces.Select(piece => piece.Width).DefaultIfEmpty(0).Max()) _width *= 2;
		while ((_height = Lay(_width)) > Tallest && _width < Tallest) _width *= 2;
		if (_height > TallestWide && _width == Tallest) _height = Lay(_width *= 2);

		Cuts = [.. cuts.Select((cut, number) => new MapCutDto(whole[number]?.Left ?? 0, whole[number]?.Top ?? 0, cut.Cover.Width, cut.Cover.Height, cut.Cover.Spec.Frames)
		{
			Joins = faces[number] is not null,
			Slices = cut.Cut.Slices?.Select((slices, variant) => (IReadOnlyList<int>)
				[.. slices.SelectMany(slice => (int[])[slice.Left, slice.Top, slice.Width, slice.Height, slice.X - variant * cut.Cover.Width, slice.Up, slice.Back])]).ToList(),
			Roof = roofs?.GetValueOrDefault(cut.Cover) is { } roof ? Solid(roof) : null,
			Parts = Parts(number),
			Solid = solids[number].All(solid => solid is null) ? null : solids[number].Select((solid, variant) => solid is not null && sides[number][variant] is { } side
				? new MapSolidCutDto(solid.Surfaces(), solid.Ends, Corner(side.Side), Corner(side.Rear), solid.Tall) : null).ToList(),
		})];
		Wall = room is null ? null : new(room.Left, room.Top, room.Width, room.Height, 1);

		bool IsBuilding(TileSet.Cover cover) => roofs?.ContainsKey(cover) == true;

		Cut Made(TileSet.Cover cover, int number)
		{
			var slices = cover.Back is null || IsBuilding(cover) ? null
				: solids[number].Select((solid, variant) => solid is null ? Slices(cover, variant, thick, shade) : []).ToList();
			return new(slices is null || solids[number].Any(solid => solid is not null) ? new Piece(cover, 0, 0, cover.Picture) : null, slices);
		}

		// A tower in a wall is the tower that stands alone and the wall that runs through it: its picture does not show how far back the wall behind it goes.
		IReadOnlyList<IReadOnlyList<int>>? Parts(int number)
		{
			if (faces[number] is not { Part: TileWallPart.Tower } face || _covers.IndexOf(face.Cover) is not (>= 0 and var wall)) return null;
			return solids[number].Count != TileWallSpec.Pieces || solids[wall].Count != TileWallSpec.Pieces || solids[number][0] is null || solids[wall].Contains(null) ? null
				: [.. Enumerable.Range(0, TileWallSpec.Pieces).Select(sides => (IReadOnlyList<int>)(sides == 0 ? [number, 0] : [number, 0, wall, sides]))];
		}

		Piece Part(int number, TileSet.Art art) => new(_covers[number], 0, 0, art) { Lit = false };

		static IReadOnlyList<int> Corner(Piece part) => [part.Left, part.Top, part.Width];

		MapRoofCutDto Solid(TileSet.Roofed roof)
		{
			var (front, tile) = (whole[_covers.IndexOf(roof.Front)]!, Math.Min(side, roof.Front.Width) - roof.Inset);
			IReadOnlyList<int> plain = roof.Plain >= 0 ? [front.Left + roof.Plain * roof.Front.Width, front.Top + roof.Front.Height - roof.Eaves, roof.Front.Width]
				: [.. Enumerable.Range(0, roof.Front.Spec.Variants).SelectMany(variant => (int[])[front.Left + variant * roof.Front.Width + roof.Inset, front.Top + roof.Front.Height - roof.Eaves, tile])];
			return new(roof.Eaves, roof.Deep, plain, roof.Inset) { Whole = roof.Plain < 0, Flat = roof.Flat, Chimney = roof.Chimney };
		}
	}

	/// <summary>Arranges the pieces in rows, tallest first, and returns the height of the sheet.</summary>
	private int Lay(int width)
	{
		var (left, top, row) = (0, 0, 0);
		foreach (var piece in _pieces.OrderByDescending(piece => piece.Pixels.Height))
		{
			if (left + piece.Width > width) (left, top, row) = (0, top + row, 0);
			(piece.Left, piece.Top) = (left, top);
			(left, row) = (left + piece.Width, Math.Max(row, piece.Pixels.Height));
		}

		return top + row;
	}

	/// <summary>
	/// The slices of a picture, nearest first. Part of a slice can be hidden by pixels in front of it, and the picture does not say what is there. For an
	/// object that stands on the ground, the hidden part is filled down to the ground with a darker copy of the slice's lowest visible pixel in each column. This
	/// makes the side walls. Where the object is narrower lower down, as a tower under a wide top is, it is as much less deep there. A floating object has no walls down to the ground. There, a hidden part is filled only when the same row of the slice is visible
	/// on both sides of it, which completes the ground of an island behind the trees and houses on it.
	/// </summary>
	private static List<Piece> Slices(TileSet.Cover cover, int variant, int thick, Func<int, int> shade)
	{
		var (left, back, height, frames) = (variant * cover.Width, cover.Back!, cover.Height, cover.Spec.Frames);
		var (floats, front) = (cover.Spec.Float > 0, cover.Front);
		var slices = new List<Piece>();
		var most = 0;
		for (var y = 0; y < back.Height; y++)
			for (var x = left; x < left + cover.Width; x++) most = Math.Max(most, back.At(x, y) - 1);
		var spans = Enumerable.Range(0, floats ? 0 : frames).Select(Spans).ToList();
		for (var from = 0; from <= most; from += thick)
		{
			var any = false;
			var (nearest, beyond) = (from - Again, from + thick);
			bool In(int far) => far >= nearest && far < beyond;
			var pixels = new int[cover.Width * back.Height];
			var (x0, y0, x1, y1) = (int.MaxValue, int.MaxValue, -1, -1);
			for (var frame = 0; frame < frames; frame++)
			{
				for (var x = 0; x < cover.Width; x++)
				{
					var (over, seen) = (0, 0);
					// Stops at the row where this slice meets the ground.
					for (var row = 0; row < Math.Min(height, height - from + front); row++)
					{
						var y = frame * height + row;
						var far = back.At(left + x, y) - 1;
						any |= far >= from && far < beyond;
						var up = Math.Max(0, height - 1 - row - from);
						if (In(far)) (over, seen) = (cover.Picture.At(left + x, y), up);
						else if (floats || far < 0 || far >= beyond) over = 0;
						else if (over != 0 && In(back.At(left + x, y - 1) - 1))
						{
							// Takes the colour from two pixels further in, because the pixel at the edge is usually a dark outline.
							var inside = left + Math.Clamp(x + 2 * Math.Sign(cover.Width / 2 - x), 0, cover.Width - 1);
							over = shade(In(back.At(inside, y - 1) - 1) ? cover.Picture.At(inside, y - 1) : over);
						}

						if (over == 0 || (!floats && !In(far) && !Reaches(spans[frame][up], spans[frame][seen], x, from))) continue;
						pixels[y * cover.Width + x] = over;
						(x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, row), Math.Max(x1, x), Math.Max(y1, row));
					}
				}

				if (!floats) continue;
				for (var y = frame * height; y < (frame + 1) * height; y++) FillHidden(y, far => far >= 0 && far < nearest);
			}

			// Making a picture smaller can remove all the pixels of a slice and keep their depth. There is then nothing to draw.
			if (!any || x1 < 0) continue;
			var (width, tall) = (x1 - x0 + 1 + 2 * Around, y1 - y0 + 1 + 2 * Around);
			var part = new TileSet.Art(width, tall * frames, new int[width * tall * frames]);
			for (var frame = 0; frame < frames; frame++)
				for (var row = y0; row <= y1; row++)
					Array.Copy(pixels, (frame * height + row) * cover.Width + x0, part.Pixels, (frame * tall + row - y0 + Around) * width + Around, x1 - x0 + 1);
			slices.Add(new(cover, left + x0 - Around, y0 - Around, part, height - 1 - y1 - Around - from + front, from - front));

			// Fills the hidden pixels between two visible parts of a row with a mirror image of the pixels next to them.
			void FillHidden(int y, Func<int, bool> hidden)
			{
				var last = -1;
				for (var x = 0; x < cover.Width; x++)
				{
					if (pixels[y * cover.Width + x] == 0)
					{
						if (!hidden(back.At(left + x, y) - 1)) last = -1;
						continue;
					}

					if (last >= 0)
						for (var gap = last + 1; gap < x; gap++) pixels[y * cover.Width + gap] = MirroredPixel(y, gap, last, x);
					last = x;
				}
			}

			int MirroredPixel(int y, int gap, int before, int after)
			{
				// Skips one pixel, which may belong to the dark outline of the object in front.
				var mirrored = gap - before < after - gap ? 2 * before - gap - 1 : 2 * after - gap + 1;
				var end = gap - before < after - gap ? before : after;
				return (uint)mirrored < (uint)cover.Width && In(back.At(left + mirrored, y) - 1) ? cover.Picture.At(left + mirrored, y) : pixels[y * cover.Width + end];
			}
		}

		return slices;

		// The first and last column that the object has at each height or lower, from the ground up.
		(int First, int Last)[] Spans(int frame)
		{
			var spans = Enumerable.Repeat((First: cover.Width, Last: -1), height).ToArray();
			for (var row = 0; row < height; row++)
				for (var x = 0; x < cover.Width; x++)
				{
					if (back.At(left + x, frame * height + row) - 1 is not (>= 0 and var far)) continue;
					// A row lower too, because a depth is a whole number of pixels.
					ref var span = ref spans[Math.Max(0, height - 2 - row - far)];
					span = (Math.Min(span.First, x), Math.Max(span.Last, x));
				}

			for (var up = 1; up < height; up++) spans[up] = (Math.Min(spans[up].First, spans[up - 1].First), Math.Max(spans[up].Last, spans[up - 1].Last));
			return spans;
		}

		// Whether the object goes this far back in a column at a height where it is this wide, below a part of it that is seen and is that wide.
		bool Reaches((int First, int Last) here, (int First, int Last) above, int x, int far) => x >= here.First - 1 && x <= here.Last + 1
			&& Math.Abs(2 * far - most) * (above.Last - above.First + 1) <= most * (here.Last - here.First + 1) + 2 * (above.Last - above.First + 1);
	}

	public IReadOnlyList<MapCutDto> Cuts { get; }

	/// <summary>How many pixels high the sheet is.</summary>
	public int Height => _height;

	/// <summary>The face of the walls between rooms; null for a set that has none.</summary>
	public MapCutDto? Wall { get; }

	internal int Number(TileSet.Cover cover) => _covers.IndexOf(cover);

	/// <summary>
	/// Draws the sheet. Its pixels have the same form as those of the ground pictures, and each object is lit by its own lamps. In a smooth set the
	/// alpha holds that light, so the sheet is twice as wide: the right half holds the opacity of the left half's pixels, as greys.
	/// </summary>
	public TilePicture Draw(bool smooth)
	{
		var across = smooth ? 2 * _width : _width;
		var sheet = new TilePicture(across, _height, new byte[across * _height * 4]);
		for (var at = 3; at < sheet.Pixels.Length; at += 4) sheet.Pixels[at] = 255;
		foreach (var piece in _pieces)
		{
			var cover = piece.Cover;
			for (var y = 0; y < piece.Pixels.Height; y++)
			{
				for (var x = 0; x < piece.Width; x++)
				{
					if (piece.Pixels.At(x, y) is not (not 0 and var pixel)) continue;
					var at = ((piece.Top + y) * across + piece.Left + x) * 4;
					var (inX, inY) = ((piece.X + x) % (cover?.Width ?? piece.Width), piece.Y + y % piece.Height);
					var lamps = !piece.Lit ? [] : cover?.Spec.Painted.Select(lamp => (lamp.Reach, X: inX - cover.Width / 2 - lamp.X, Y: inY - cover.Height - lamp.Y)) ?? [];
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
/// <param name="X">The position on the ground of the object it rises from, in pixels of the map.</param>
/// <param name="From">The height above the ground at which it starts, in tiles.</param>
public readonly record struct TileSmoke(Library.Models.Packages.TileSmokeSpec Spec, int X, int Y, double From);
