using System.Globalization;

namespace SharpMUSH.Library.Maps;

/// <summary>What a builder's plan leaves standing on one place of a map: a picture, or nothing where it is null.</summary>
/// <param name="Tile">The picture, as <see cref="TilePictureName"/> writes it.</param>
/// <param name="Size">How large it is, 1 for as large as on maps of its own set.</param>
public sealed record MapItemSpot(int X, int Y, string? Tile, double Size = 1)
{
	/// <summary>The terrain type or ground the plan puts under what is on the place; empty for what is around it, null for no change.</summary>
	public string? Under { get; init; }

	/// <summary>The height the plan gives the place, as a number; empty for that of its terrain type, null for no change.</summary>
	public string? Height { get; init; }

	/// <summary>The most a picture may be enlarged, and the least.</summary>
	public const double LeastSize = 0.25, MostSize = 4;

	/// <summary>The longest text the game takes for the items it shows before they are on the map.</summary>
	public const int LongestText = 5000;

	/// <summary>The spots as one address may carry them: <c>12,4=tiles-scifi/frontier/wreck*2;3,9=;5,2=^water;6,2=~3</c>. Those past <see cref="LongestText"/> are left out.</summary>
	public static string Write(IEnumerable<MapItemSpot> spots)
	{
		var written = new System.Text.StringBuilder();
		foreach (var spot in spots)
		{
			var text = string.Create(CultureInfo.InvariantCulture, $"{spot.X},{spot.Y}={spot.Tile}{(spot.Tile is null || spot.Size == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $"*{spot.Size}"))}{(spot.Under is null ? "" : $"^{spot.Under}")}{(spot.Height is null ? "" : $"~{spot.Height}")}");
			if (written.Length + text.Length + 1 > LongestText) break;
			if (written.Length > 0) written.Append(';');
			written.Append(text);
		}

		return written.ToString();
	}

	/// <summary>The spots <paramref name="text"/> writes; one that cannot be read is left out.</summary>
	public static IReadOnlyList<MapItemSpot> Read(string? text)
	{
		if (string.IsNullOrEmpty(text) || text.Length > LongestText) return [];
		return [.. text.Split(';').Select(Spot).OfType<MapItemSpot>()];

		static MapItemSpot? Spot(string written)
		{
			if (written.IndexOf('=') is not (> 0 and var equals) || written[..equals].Split(',') is not [var across, var up]
				|| !int.TryParse(across, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
				|| !int.TryParse(up, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y)) return null;
			var name = written[(equals + 1)..];
			var height = name.IndexOf('~') is >= 0 and var level ? name[(level + 1)..] : null;
			if (height is not null) name = name[..^(height.Length + 1)];
			var under = name.IndexOf('^') is >= 0 and var mark ? name[(mark + 1)..] : null;
			if (under is not null) name = name[..^(under.Length + 1)];
			return name.Length == 0 ? new(x, y, null) { Under = under, Height = height } : ReadPicture(name) is var (tile, size) ? new(x, y, tile, size) { Under = under, Height = height } : null;
		}
	}

	/// <summary>Reads a picture's name with an optional size after a <c>*</c>, such as <c>tiles-scifi/frontier/wreck*2</c>. Null when <paramref name="text"/> is not a picture's name.</summary>
	public static (string Tile, double Size)? ReadPicture(string text)
	{
		var (name, size) = (text, 1d);
		if (name.IndexOf('*') is >= 0 and var star)
		{
			if (!double.TryParse(name.AsSpan(star + 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out size) || size is not (>= LeastSize and <= MostSize)) return null;
			name = name[..star];
		}

		return TilePictureName.Read(name) is { } picture ? (picture.ToString(), size) : null;
	}
}
