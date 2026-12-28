using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>What painting heights does with a number.</summary>
public enum MapHeightChange
{
	/// <summary>Every place gets the number as its height.</summary>
	Set,

	/// <summary>Every place gets higher by the number.</summary>
	Raise,

	/// <summary>Every place gets lower by the number.</summary>
	Lower,

	/// <summary>Every place gets the height of its terrain type.</summary>
	Type,
}

/// <summary>What the tools on the Land tab paint besides terrain: a kind of <see cref="MapDetail"/>, and what each place gets.</summary>
public sealed class MapDetailBrush
{
	/// <summary>The most a change of height adds or takes away: from the lowest to the highest.</summary>
	public const int MostStep = 2 * MapSight.MostHeight;

	/// <summary>The shares of the places that painting a picture may give it to, in percent.</summary>
	public static readonly IReadOnlyList<int> Shares = [100, 50, 25, 10];

	/// <summary>One of <see cref="MapDetail.Kinds"/>; null while terrain is painted.</summary>
	public string? Kind { get; set; }

	public MapHeightChange Change { get; set; } = MapHeightChange.Raise;

	/// <summary>The height to set, or how far to raise or lower.</summary>
	public int Height { get; set; } = 1;

	/// <summary>The picture to paint; null when none is chosen.</summary>
	public string? Tile { get; set; }

	public double Size { get; set; } = 1;

	/// <summary>How many places of a hundred get the picture.</summary>
	public int Share { get; set; } = 100;

	/// <summary>Pictures are taken away rather than put down.</summary>
	public bool Clears { get; set; }

	/// <summary>Only the ground is drawn on the painted places; false brings the tile set's decoration back.</summary>
	public bool Bare { get; set; } = true;

	/// <summary>It is set up to paint something.</summary>
	public bool Ready => Kind switch
	{
		MapDetail.Height => Change == MapHeightChange.Type || Math.Abs((long)Height) <= (Relative ? MostStep : MapSight.MostHeight),
		MapDetail.Tile => Clears || Tile is not null,
		_ => true,
	};

	private bool Relative => Change is MapHeightChange.Raise or MapHeightChange.Lower;

	/// <summary>What it does depends on the height that each place has already.</summary>
	public bool ReadsHeights => Kind == MapDetail.Height && Relative;

	/// <summary>
	/// What each of <paramref name="places"/> gets, as <see cref="MapPlan.PaintDetail"/> takes it. A place is left out when it has no land, when
	/// its height has to be known and is not, or when the picture goes to only a share of the places and this is not one of them.
	/// </summary>
	/// <param name="cells">The places in view, as the plan leaves them.</param>
	public IReadOnlyDictionary<(int X, int Y), string?> Values(IEnumerable<(int X, int Y)> places, MapCellsDto? cells, IReadOnlyList<MapLegendDto> legend)
	{
		var known = (cells?.Cells ?? []).DistinctBy(cell => (cell.X, cell.Y)).ToDictionary(cell => (cell.X, cell.Y));
		var values = new Dictionary<(int X, int Y), string?>();
		foreach (var place in places.Distinct())
		{
			var cell = known.GetValueOrDefault(place);
			if (cell is null && (ReadsHeights || cells is not null && InView(cells, place)) || !Takes(place)) continue;
			values[place] = Kind switch
			{
				MapDetail.Height => NewHeight(cell, legend)?.ToString(CultureInfo.InvariantCulture),
				MapDetail.Tile => Clears || Tile is null ? null : MapPlan.TileText(Tile, Size),
				_ => Bare ? MapDetail.None : null,
			};
		}
		return values;
	}

	/// <summary>Whether <paramref name="place"/> is among those that <paramref name="cells"/> tells about.</summary>
	public static bool InView(MapCellsDto cells, (int X, int Y) place) => place.X >= cells.Left && place.X <= cells.Right && place.Y >= cells.Bottom && place.Y <= cells.Top;

	private int? NewHeight(MapCellDto? cell, IReadOnlyList<MapLegendDto> legend) => Change switch
	{
		MapHeightChange.Set => Height,
		MapHeightChange.Type => null,
		_ => Math.Clamp((cell!.Height ?? OfType(legend, cell.Type)) + (Change == MapHeightChange.Raise ? Height : -Height), -MapSight.MostHeight, MapSight.MostHeight),
	};

	/// <summary>The height the legend gives a terrain type, which a place without one of its own has.</summary>
	public static int OfType(IReadOnlyList<MapLegendDto> legend, string type) => legend.FirstOrDefault(entry => entry.Type == type && !entry.Inherited)?.Height ?? 0;

	/// <summary>
	/// Whether <paramref name="place"/> is among the share that gets the picture. The picture and the place decide it, so painting over the same places
	/// again puts it on the same ones.
	/// </summary>
	private bool Takes((int X, int Y) place)
	{
		if (Kind != MapDetail.Tile || Clears || Share >= 100) return true;
		var hash = 2166136261u;
		foreach (var c in $"{Tile} {place.X} {place.Y}") hash = (hash ^ c) * 16777619u;
		hash = (hash ^ (hash >> 15)) * 2246822519u;
		return (hash ^ (hash >> 13)) % 100 < Share;
	}
}
