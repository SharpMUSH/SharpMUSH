using System.Globalization;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Models.IdSets;

/// <summary>
/// How softcode writes ids and points, with spaces between: an id (<c>5</c>), a point (<c>70/37/0</c>), and on any axis
/// a range (<c>1:5</c>, either end left out for "from the start" or "to the end") or a middle and a distance
/// (<c>70~5</c> is <c>65:75</c>). <c>all</c> is every id and every point.
/// </summary>
public static class IdText
{
	public const string InvalidIds = "#-1 INVALID IDS";

	private const string AllWord = "all";
	private const char AxisSeparator = '/';
	private const char RangeSeparator = ':';
	private const char DistanceSeparator = '~';

	public static Result<IdSelection> Parse(string text)
	{
		var every = false;
		var ids = new List<IdRange>();
		var points = new List<IdBox>();
		foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (token.Equals(AllWord, StringComparison.OrdinalIgnoreCase))
			{
				every = true;
				continue;
			}

			if (ParseBox(token) is not { } box) return new Error<string>(InvalidIds);
			if (box.Axes.Count == 1) ids.Add(box.Axes[0]);
			else points.Add(box);
		}

		return every ? IdSelection.All : new IdSelection(false, [.. Merged(ids).Select(range => new IdBox(range)), .. points.Distinct()]);
	}

	private static IdBox? ParseBox(string token)
	{
		var parts = token.Split(AxisSeparator);
		if (parts.Length > IdBox.MaxAxes) return null;

		var reach = IdBox.Reach(parts.Length);
		var axes = new IdRange[parts.Length];
		for (var i = 0; i < parts.Length; i++)
		{
			if (ParseAxis(parts[i], reach) is not { } axis) return null;
			axes[i] = axis;
		}

		return new IdBox(axes);
	}

	/// <summary>One axis. A distance that runs past what the axis takes stops there, as a view at a map's edge does.</summary>
	private static IdRange? ParseAxis(ReadOnlySpan<char> text, IdRange reach)
	{
		if (text.IndexOf(DistanceSeparator) is var tilde and > 0)
		{
			return ParseNumber(text[..tilde], reach) is { } middle && ParseNumber(text[(tilde + 1)..], new IdRange(0, int.MaxValue)) is { } distance
				? new IdRange(Math.Max(middle - distance, reach.First), distance > reach.Last - middle ? reach.Last : middle + distance)
				: null;
		}

		var colon = text.IndexOf(RangeSeparator);
		if (colon < 0) return ParseNumber(text, reach) is { } one ? new IdRange(one, one) : null;

		var first = colon == 0 ? reach.First : ParseNumber(text[..colon], reach);
		var last = colon == text.Length - 1 ? reach.Last : ParseNumber(text[(colon + 1)..], reach);
		return first is { } from && last is { } to && from <= to ? new IdRange(from, to) : null;
	}

	private static long? ParseNumber(ReadOnlySpan<char> text, IdRange reach)
		=> long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
			&& number >= reach.First && number <= reach.Last
			? number
			: null;

	/// <summary><paramref name="ranges"/> in order, those that overlap or follow on with no gap joined.</summary>
	private static List<IdRange> Merged(List<IdRange> ranges)
	{
		var merged = new List<IdRange>(ranges.Count);
		foreach (var range in ranges.OrderBy(range => range.First))
		{
			if (merged.Count > 0 && merged[^1] is var before && (before.Last == long.MaxValue || range.First <= before.Last + 1))
			{
				merged[^1] = before with { Last = Math.Max(before.Last, range.Last) };
				continue;
			}

			merged.Add(range);
		}

		return merged;
	}

	/// <summary><paramref name="boxes"/> as <see cref="Parse"/> reads them: <c>2060 2080:2081 60:80/37/0</c>.</summary>
	public static string Format(IEnumerable<IdBox> boxes) => string.Join(' ', boxes.Select(Format));

	public static string Format(IdBox box) => string.Join(AxisSeparator, box.Axes.Select(axis => axis.IsOne
		? axis.First.ToString(CultureInfo.InvariantCulture)
		: string.Create(CultureInfo.InvariantCulture, $"{axis.First}{RangeSeparator}{axis.Last}")));
}
