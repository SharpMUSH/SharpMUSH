using System.Globalization;

namespace SharpMUSH.Library.Maps;

/// <summary>What a builder's plan leaves standing on one place of a map: a picture, or nothing where it is null.</summary>
/// <param name="Tile">The picture, as <see cref="TilePictureName"/> writes it.</param>
/// <param name="Size">How large it is, 1 for as large as on maps of its own set.</param>
public sealed record MapItemSpot(int X, int Y, string? Tile, double Size = 1)
{
	/// <summary>The most a picture may be enlarged, and the least.</summary>
	public const double LeastSize = 0.25, MostSize = 4;

	/// <summary>The longest text the game takes for the items it shows before they are on the map.</summary>
	public const int LongestText = 5000;

	/// <summary>The spots as one address may carry them: <c>12,4=tiles-scifi/frontier/wreck*2;3,9=</c>. Those past <see cref="LongestText"/> are left out.</summary>
	public static string Write(IEnumerable<MapItemSpot> spots)
	{
		var written = new System.Text.StringBuilder();
		foreach (var spot in spots)
		{
			var text = string.Create(CultureInfo.InvariantCulture, $"{spot.X},{spot.Y}={spot.Tile}{(spot.Tile is null || spot.Size == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $"*{spot.Size}"))}");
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
			var (name, size) = (written[(equals + 1)..], 1d);
			if (name.IndexOf('*') is >= 0 and var star)
			{
				if (!double.TryParse(name.AsSpan(star + 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out size) || size is not (>= LeastSize and <= MostSize)) return null;
				name = name[..star];
			}

			return name.Length == 0 ? new(x, y, null) : TilePictureName.Read(name) is { } picture ? new(x, y, picture.ToString(), size) : null;
		}
	}
}
