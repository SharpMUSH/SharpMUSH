namespace SharpMUSH.Implementation.TileMaps;

/// <summary>What the 3D view needs to know of a picture to make a solid building of it.</summary>
public sealed partial class TileSet
{
	/// <summary>The fewest rows of roof that are drawn as one.</summary>
	private const int LeastRoof = 4;

	/// <summary>The fewest rows above the roof that are a chimney; fewer are its rounded edge.</summary>
	private const int LeastChimney = 3;

	/// <summary>A picture of a building, or of a piece of one, in pixels.</summary>
	/// <param name="Eaves">How high above the ground its roof begins.</param>
	/// <param name="Deep">How many rows of roof it has.</param>
	/// <param name="Front">The picture whose front wall the other walls are drawn like.</param>
	/// <param name="Plain">The variant of <paramref name="Front"/> with a plain wall; -1 for the start of each variant of its own.</param>
	/// <param name="Inset">How far the wall at the left end is from the edge of the roof.</param>
	/// <param name="Chimney">The parts of its chimney for each variant, as the 3D view reads them; null without one.</param>
	/// <param name="Flat">Whether the roof is level.</param>
	internal sealed record Roofed(int Eaves, int Deep, Cover Front, int Plain, int Inset, IReadOnlyList<IReadOnlyList<int>>? Chimney, bool Flat = false);

	/// <summary>
	/// The pictures that are drawn as solid buildings: each with a roof of its own, and the pieces that the buildings of rooms are put together from. One
	/// whose walls have no height or no width at all stays a flat picture.
	/// </summary>
	private Dictionary<Cover, Roofed> Roofs()
	{
		var roofs = new Dictionary<Cover, Roofed>();
		foreach (var cover in Covers.Where(cover => cover.Spec.Roof > 0))
		{
			var eaves = (int)Math.Round(cover.Spec.Roof * Side);
			var peak = Enumerable.Range(0, cover.Height).FirstOrDefault(y => Enumerable.Range(0, cover.Width).Count(x => cover.Picture.At(x, y) != 0) * 2 > cover.Width);
			var deep = cover.Height - eaves - peak;
			if (eaves < 1 || deep < LeastRoof || Inset(cover) is var inset && inset >= Math.Min(Side, cover.Width)) continue;
			roofs[cover] = new(eaves, deep, cover, -1, inset, peak < LeastChimney ? null : Chimneys(cover, peak, deep));
		}

		// Pieces of one name come from one picture. Its first is the picture itself.
		var pieces = Covers.ToLookup(PictureOf);
		foreach (var kind in Spec.Rooms?.Building ?? [])
		{
			if (pieces[kind.Roof].FirstOrDefault() is not { Spec.Float: > 0 } above || pieces[kind.Front].MaxBy(cover => cover.Spec.Variants) is not { Spec.Variants: > 2, Height: > 0 } front) continue;
			if ((int)Math.Round(above.Spec.Float * Side) is not (> 0 and var eaves)) continue;
			var piece = new Roofed(eaves, Side, front, 2, Inset(front), null, kind.Flat);
			foreach (var cover in kind.Pictures.SelectMany(name => pieces[name])) roofs[cover] = piece;
			foreach (var cover in pieces[kind.Chimney ?? ""]) roofs[cover] = piece with { Chimney = Chimneys(cover, cover.Height - piece.Eaves - Side, Side) };
		}

		return roofs;
	}

	/// <summary>How many columns of the left end of a front are empty where it meets the ground.</summary>
	private static int Inset(Cover front) =>
		Enumerable.Range(0, front.Width).FirstOrDefault(x => front.Picture.At(x, front.Height - 1) != 0);

	/// <summary>
	/// The parts of the chimney of each variant: four numbers for each that is equally wide all the way down, its left, top, width and height. A chimney is
	/// what is above the roof in the picture, and goes on down to the ridge along the middle of the roof. Null when there is nothing above it.
	/// </summary>
	private static List<IReadOnlyList<int>>? Chimneys(Cover cover, int rise, int deep)
	{
		var chimneys = Enumerable.Range(0, cover.Spec.Variants).Select(Of).ToList();
		return chimneys.Any(chimney => chimney.Count > 0) ? chimneys : null;

		IReadOnlyList<int> Of(int variant)
		{
			var parts = new List<int>();
			for (var y = 0; y < rise; y++)
			{
				int[] columns = [.. Enumerable.Range(0, cover.Width).Where(x => cover.Picture.At(variant * cover.Width + x, y) != 0)];
				if (columns.Length == 0) continue;
				var (left, width) = (columns[0], columns[^1] - columns[0] + 1);
				if (parts is [.., var above, _, var wide, _] && above == left && wide == width) parts[^1]++;
				else parts.AddRange([left, y, width, 1]);
			}

			if (parts.Count > 0) parts[^1] += deep / 2;
			return parts;
		}
	}
}
