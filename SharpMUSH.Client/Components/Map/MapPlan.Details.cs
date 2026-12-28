using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The changes in a plan that paint heights, pictures, grounds and decoration on places (<see cref="MapDetail"/>), one place or many.</summary>
public sealed partial class MapPlan
{
	/// <summary>What one change paints of a kind of detail on a level: a value for each place, or null to take away what is set there.</summary>
	private sealed record Details(string? Reality, string Land, int Level, string Kind, IReadOnlyDictionary<(int X, int Y), string?> Places);

	private readonly Dictionary<string, Details> _details = new();

	/// <summary>
	/// Stands picture <paramref name="tile"/>, of any tile set or the map's own (<see cref="TilePictureName"/>), on place
	/// (x, y, z), <paramref name="size"/> times as large as on maps of its own set; null takes away what stands there.
	/// </summary>
	public void SetItem(int x, int y, int z, string? tile, double size = 1) => PaintPlace(MapDetail.Tile, x, y, z, tile is null ? null : TileText(tile, size));

	/// <summary>
	/// Puts a terrain type or ground under the road, bridge or picture on place (x, y, z); empty gives it that of the land around it.
	/// </summary>
	public void PlaceGround(int x, int y, int z, string ground) => PaintPlace(MapDetail.Ground, x, y, z, NullIfEmpty(ground));

	/// <summary>Gives place (x, y, z) a height of its own; null leaves it as high as its terrain type.</summary>
	public void PlaceHeight(int x, int y, int z, int? height) => PaintPlace(MapDetail.Height, x, y, z, height?.ToString(CultureInfo.InvariantCulture));

	/// <summary>A picture and its size as <see cref="PaintDetail"/> takes them.</summary>
	public static string TileText(string tile, double size) => MapDetail.TileText(tile, Math.Clamp(Math.Round(size, 2), TilePictureName.LeastSize, TilePictureName.MostSize));

	private void PaintPlace(string kind, int x, int y, int z, string? value) => PaintDetail(kind, new Dictionary<(int X, int Y), string?> { [(x, y)] = value }, z);

	/// <summary>
	/// Paints a kind of <see cref="MapDetail"/> on <paramref name="places"/> of level <paramref name="z"/> as one change, each with a value that
	/// <see cref="MapDetail.Read"/> takes, or null for the way a place is with nothing set. False when the plan stays the same.
	/// </summary>
	public bool PaintDetail(string kind, IReadOnlyDictionary<(int X, int Y), string?> places, int z)
	{
		if (places.Count == 0) return false;
		// In one reality a removed value lets the ordinary one show, so the absence of one is written out.
		var given = places.ToDictionary(place => place.Key, place => place.Value ?? (Reality is null ? null : kind == MapDetail.Decor ? MapDetail.All : MapDetail.None));
		var ((firstX, firstY), first) = given.First();
		var single = given.Count == 1;
		var key = single ? Scoped($"{kind}:{Place(firstX, firstY, z)}") : $"detail:{++_next}";
		// A place that is set again counts over everything painted on it before.
		var replaced = _changes.RemoveAll(change => change.Key == key) > 0;
		if (Stored is { } read && read.Level == z)
		{
			var now = Preview(read).Cells.DistinctBy(cell => (cell.X, cell.Y)).ToDictionary(cell => (cell.X, cell.Y));
			if (given.All(place => now.TryGetValue(place.Key, out var cell) && cell.Detail(kind) == cell.With(kind, place.Value).Detail(kind))) return replaced;
		}

		_details[key] = new(Reality, Land, z, kind, given);
		var same = given.Values.Distinct().Count() == 1;
		var (left, right, bottom, top) = (given.Keys.Min(place => place.X), given.Keys.Max(place => place.X), given.Keys.Min(place => place.Y), given.Keys.Max(place => place.Y));
		string command;
		if (same && (right - left + 1) * (top - bottom + 1) == given.Count)
			command = $"@world/paint/{kind} {Land}/{Place(left, bottom, z)}{(single ? "" : $":{right},{top}")}={first}";
		else
		{
			var (x, y, rows) = LandRows.Write(given);
			command = $"@world/paint/{kind}/rows {Land}/{Place(x, y, z)}={rows}";
		}
		var expected = LandRows.Write(new Dictionary<(int X, int Y), string?> { [(firstX, firstY)] = first }).Text;
		_changes.Add(new(key, DetailChange(kind), Map.Map.Id, Place(firstX, firstY, z), [new(command, $"worldrows({Land},{firstX},{firstY},{z},1,1,{kind})", expected)])
		{
			Other = same ? places.First().Value ?? "" : null,
			Places = given.Count,
			Reality = Reality,
		});
		return true;
	}

	private static MapChangeKind DetailChange(string kind) => kind switch
	{
		MapDetail.Height => MapChangeKind.PlaceHeight,
		MapDetail.Tile => MapChangeKind.Item,
		MapDetail.Ground => MapChangeKind.PlaceGround,
		_ => MapChangeKind.PlaceDecor,
	};

	/// <summary>
	/// Moves what stands on one place to another on the same level, with the name of the place it leaves when the one it
	/// goes to has none.
	/// </summary>
	public void MoveItem(MapCellDto from, MapCellDto to, int z)
	{
		if (from.Tile is not { } tile || (from.X, from.Y) == (to.X, to.Y)) return;
		SetItem(to.X, to.Y, z, tile, from.TileSize ?? 1);
		SetItem(from.X, from.Y, z, null);
		if (string.IsNullOrEmpty(from.Name) || !string.IsNullOrEmpty(to.Name)) return;
		NamePlace(to.X, to.Y, z, from.Name);
		NamePlace(from.X, from.Y, z, "");
	}

	/// <summary>
	/// The details the plan paints in the window of <paramref name="cells"/>, and just outside it, where they affect the picture. Where two changes
	/// paint the same place, the later one counts.
	/// </summary>
	public MapDetails Painting(MapCellsDto cells)
	{
		var kinds = new Dictionary<string, IReadOnlyDictionary<(int X, int Y), string?>>();
		foreach (var paints in _changes.Select(change => _details.GetValueOrDefault(change.Key)).OfType<Details>().Where(paints => paints.Reality == Reality && paints.Level == cells.Level))
		{
			var places = (Dictionary<(int X, int Y), string?>)(kinds.TryGetValue(paints.Kind, out var painted) ? painted : kinds[paints.Kind] = new Dictionary<(int X, int Y), string?>());
			foreach (var (place, value) in paints.Places)
				if (place.X >= cells.Left - MapGround.Beside && place.X <= cells.Right + MapGround.Beside && place.Y >= cells.Bottom - MapGround.Beside && place.Y <= cells.Top + MapGround.Beside) places[place] = value;
		}
		return new(cells.Level, kinds);
	}
}
