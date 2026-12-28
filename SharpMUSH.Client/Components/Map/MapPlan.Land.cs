using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The changes in a plan that paint terrain: rectangles of one type, and land from the generator.</summary>
public sealed partial class MapPlan
{
	private const string LandKey = "land:";

	/// <summary>What one change paints on a level: a rectangle of one type, or separate places with a type each.</summary>
	/// <param name="Type">The type for the rectangle, or null to erase it. Not used when <paramref name="Places"/> is set.</param>
	/// <param name="Before">The map's stored land settings before this change, to restore on undo; null when the change only paints.</param>
	private sealed record Paints(string? Reality, string Land, int Level, int Left, int Bottom, int Right, int Top, string? Type, IReadOnlyDictionary<(int X, int Y), string?>? Places, string? Before)
	{
		/// <summary>For a dungeon, the map as it was, whose walls and doors are restored on undo.</summary>
		public MapCellsDto? Stood { get; init; }

		public bool Covers((int X, int Y, int Z) place) => place.Z == Level
			&& (Places?.ContainsKey((place.X, place.Y)) ?? place.X >= Left && place.X <= Right && place.Y >= Bottom && place.Y <= Top);
	}

	private readonly Dictionary<string, Paints> _paints = new();

	/// <summary>Paints the rectangle from (x, y) to (x2, y2) on level z with <paramref name="type"/>; an empty type erases it.</summary>
	public void Paint(int x, int y, int x2, int y2, int z, string type)
	{
		var id = Map.Map.Id;
		var (left, right, bottom, top) = (Math.Min(x, x2), Math.Max(x, x2), Math.Min(y, y2), Math.Max(y, y2));
		var box = left == right && bottom == top ? $"{left},{bottom},{z}" : $"{left},{bottom},{z}:{right},{top}";
		var key = $"paint:{++_next}";
		_paints[key] = new(Reality, Land, z, left, bottom, right, top, NullIfEmpty(type.Trim().ToLowerInvariant()), null, null);
		Upsert(new(key, MapChangeKind.Paint, id, type.Trim(),
			[Painted($"@world/paint {Land}/{box}={type.Trim()}", $"{left},{bottom},{z}", type.Trim().ToLowerInvariant())])
		{ Other = box, Reality = Reality });
	}

	/// <summary>
	/// Adds land that was made with the settings in <paramref name="recipe"/> to the plan, and stores the settings on the map. Returns the key of
	/// the change. When <paramref name="again"/> is the key of land in the plan, the new land replaces it.
	/// </summary>
	/// <param name="places">The places to paint, each with its terrain type. At least one.</param>
	public string MakeLand(IReadOnlyDictionary<(int X, int Y), string> places, int z, LandRecipe recipe, string? again = null)
	{
		var id = Map.Map.Id;
		var key = again is not null && _paints.ContainsKey(again) ? again : $"{LandKey}{++_next}";
		var (x, y, rows) = LandRows.Write(places.ToDictionary(place => place.Key, place => (string?)place.Value));
		var (sample, type) = places.First();
		_paints[key] = new(Reality, Land, z, x, places.Keys.Min(place => place.Y), places.Keys.Max(place => place.X), y, null, places.ToDictionary(place => place.Key, place => (string?)place.Value), Map.Tiles?.Land ?? "");
		Upsert(new(key, MapChangeKind.Land, id, Place(x, y, z),
		[
			new($"@world/paint/rows {Land}/{Place(x, y, z)}={rows}", $"worldcell({Land},{Place(sample.X, sample.Y, z)})", type),
			Set(id, MapRealities.Branch(Reality, MapAttributes.Land), recipe.Write()),
		])
		{
			Other = places.Count.ToString(CultureInfo.InvariantCulture),
			Reality = Reality,
			Painted = Counted(places.Values),
		});
		return key;
	}

	/// <summary>
	/// Adds a dungeon to the plan, which takes the place of everything painted in its area, and of the walls and doors there. Returns the key of the change.
	/// When <paramref name="again"/> is the key of a dungeon in the plan, the new one replaces it.
	/// </summary>
	/// <param name="recipe">The settings, with the terrain types written out, so that the server makes the same dungeon.</param>
	/// <param name="stood">The area as the plan leaves it before this change.</param>
	public string MakeDungeon(MadeDungeon made, LandArea area, int z, DungeonRecipe recipe, MapCellsDto stood, string? again = null)
	{
		var key = again is not null && _paints.ContainsKey(again) ? again : $"dungeon:{++_next}";
		var (right, top) = (area.X + area.Width - 1, area.Y + area.Height - 1);
		var places = area.Places.ToDictionary(place => place, place => made.Places.GetValueOrDefault(place));
		_paints[key] = new(Reality, Land, z, area.X, area.Y, right, top, null, places, null) { Stood = stood };
		var (sample, type) = made.Places.First();
		var sides = stood.Walls.Select(wall => new MapSideChange(new(wall.X, wall.Y, wall.Side), z, "open", null, ""))
			.Concat(stood.Panes.Select(pane => new MapSideChange(new(pane.X, pane.Y, pane.Side), z, null, null, "")))
			.Concat(made.Sides.Select(side => new MapSideChange(new(side.X, side.Y, side.Side), z, KindOf(side.Kind), null, null)));
		Upsert(new(key, MapChangeKind.Dungeon, Map.Map.Id, Place(area.X, area.Y, z),
			[new($"@world/make/dungeon {Land}/{Place(area.X, area.Y, z)}={recipe.Write()}", $"worldcell({Land},{Place(sample.X, sample.Y, z)})", type)])
		{ Reality = Reality, Other = made.Rooms.ToString(CultureInfo.InvariantCulture), Painted = Counted(made.Places.Values), Sides = [.. sides] });
		return key;
	}

	private static string KindOf(DungeonSideKind kind) => kind switch
	{
		DungeonSideKind.Door => MapWallKinds.Door,
		DungeonSideKind.Secret => MapWallKinds.Secret,
		_ => MapWallKinds.Wall,
	};

	/// <summary>
	/// The commands that restore the walls and doors a dungeon replaced: what it put up is taken down first. Null when one of them had a lock, whose key the
	/// browser does not know.
	/// </summary>
	private IReadOnlyList<MapStep>? Restand(MapChange change, MapCellsDto stood)
	{
		if (stood.Walls.Any(wall => wall.Kind == MapWallKinds.Lock)) return null;
		var z = stood.Level;
		var steps = Draw(change.Sides.Where(side => side.State is not (null or "open")), "open", "open");
		foreach (var walls in stood.Walls.GroupBy(wall => (wall.Kind, Reason: wall.Reason ?? "")))
		{
			var (kind, reason) = walls.Key;
			steps.AddRange(Draw(walls.Select(wall => new MapSideChange(new(wall.X, wall.Y, wall.Side), z, kind, null, null)), kind, reason.Length > 0 ? $"{kind},{Literal(reason)}" : kind));
		}

		foreach (var panes in stood.Panes.GroupBy(pane => pane.Sight))
			foreach (var (box, side) in Runs(panes.Select(pane => new MapSideChange(new(pane.X, pane.Y, pane.Side), z, null, null, panes.Key)), z))
			{
				var (check, expected) = SightCheck(box.X, box.Y, z, side, panes.Key);
				steps.Add(new($"@world/sight {Land}/{box.Text}/{side}={panes.Key}", check, expected));
			}

		return steps;

		List<MapStep> Draw(IEnumerable<MapSideChange> sides, string state, string value) =>
			[.. Runs(sides, z).Select(run => new MapStep($"@world/wall {Land}/{run.Box.Text}/{run.Side}={value}", StateCheck(run.Box.X, run.Box.Y, z, run.Side, state), "1"))];
	}

	/// <summary>
	/// Paints each of <paramref name="places"/> on level <paramref name="z"/> with <paramref name="type"/>, as one change; an empty type erases them.
	/// </summary>
	public void PaintPlaces(IReadOnlyCollection<(int X, int Y)> places, int z, string type)
	{
		if (places.Count == 0) return;
		var kind = NullIfEmpty(type.Trim().ToLowerInvariant());
		var (left, right, bottom, top) = (places.Min(place => place.X), places.Max(place => place.X), places.Min(place => place.Y), places.Max(place => place.Y));
		if ((right - left + 1) * (top - bottom + 1) == places.Count)
		{
			Paint(left, bottom, right, top, z, type);
			return;
		}
		var key = $"paint:{++_next}";
		var painted = places.ToDictionary(place => place, _ => kind);
		var (x, y, rows) = LandRows.Write(painted);
		var first = places.First();
		_paints[key] = new(Reality, Land, z, left, bottom, right, top, kind, painted, null);
		Upsert(new(key, MapChangeKind.Paint, Map.Map.Id, type.Trim(),
			[Painted($"@world/paint/rows {Land}/{Place(x, y, z)}={rows}", Place(first.X, first.Y, z), kind ?? "")])
		{
			Other = places.Count.ToString(CultureInfo.InvariantCulture),
			Reality = Reality,
		});
	}

	/// <summary>Whether the change with this <paramref name="key"/> is still in the plan.</summary>
	public bool Has(string? key) => key is not null && _changes.Any(change => change.Key == key);

	/// <summary>
	/// The terrain the plan paints on level <paramref name="z"/> in the rectangle from (<paramref name="left"/>, <paramref name="bottom"/>) to
	/// (<paramref name="right"/>, <paramref name="top"/>). Where two changes paint the same place, the later one counts.
	/// </summary>
	/// <param name="before">The key of a change. That change and all later ones are left out.</param>
	public MapGround Ground(int z, int left, int bottom, int right, int top, string? before = null)
	{
		var places = new Dictionary<(int X, int Y), string?>();
		foreach (var change in _changes.TakeWhile(change => change.Key != before))
		{
			if (!_paints.TryGetValue(change.Key, out var paints) || paints.Reality != Reality || paints.Level != z) continue;
			if (paints.Places is { } painted)
			{
				foreach (var (place, type) in painted.Where(place => place.Key.X >= left && place.Key.X <= right && place.Key.Y >= bottom && place.Key.Y <= top))
					if (type is null && Reality is not null) places.Remove(place);
					else places[place] = type;
				continue;
			}

			// Erasing a place for one reality shows the terrain it has in all realities. The browser does not know that terrain, so the place is left
			// out, and so is what an earlier change painted there.
			var unknown = paints.Type is null && Reality is not null;
			for (var x = Math.Max(left, paints.Left); x <= Math.Min(right, paints.Right); x++)
				for (var y = Math.Max(bottom, paints.Bottom); y <= Math.Min(top, paints.Top); y++)
					if (unknown) places.Remove((x, y));
					else places[(x, y)] = paints.Type;
		}
		return new(z, places);
	}

	/// <summary>The terrain the plan paints in the window of <paramref name="cells"/>, and just outside it, where it affects the picture.</summary>
	public MapGround Ground(MapCellsDto cells) =>
		Ground(cells.Level, cells.Left - MapGround.Beside, cells.Bottom - MapGround.Beside, cells.Right + MapGround.Beside, cells.Top + MapGround.Beside);

	/// <summary>The size of the map after the plan is applied.</summary>
	private MapSpaceDto? PlannedSpace()
	{
		if (Map.Space is not { } space) return null;
		foreach (var change in _changes)
		{
			foreach (var level in change.Moved?.Targets.GroupBy(place => place.Z) ?? [])
				space = new MapGround(level.Key, level.ToDictionary(place => (place.X, place.Y), _ => (string?)"moved")).Over(space);
			if (_paints.GetValueOrDefault(change.Key) is not { } paints || paints.Reality != Reality) continue;
			if (paints.Places is { } places) space = new MapGround(paints.Level, places).Over(space);
			else if (paints.Type is { } type)
				space = new MapGround(paints.Level, new Dictionary<(int X, int Y), string?>
				{
					[(paints.Left, paints.Bottom)] = type,
					[(paints.Right, paints.Top)] = type,
					[(paints.Left, paints.Top)] = type,
					[(paints.Right, paints.Bottom)] = type,
				}).Over(space);
		}
		return space;
	}

	/// <summary>
	/// The softcode that reads the terrain or details <paramref name="change"/> will paint over. Run it before the change, for undo. Null when the
	/// change paints nothing, or the plan moves places after it: put back, the terrain would be where they no longer are.
	/// </summary>
	public string? ReadBefore(MapChange change)
	{
		if (!Settled) return null;
		if (_paints.TryGetValue(change.Key, out var paints))
			return $"worldrows({paints.Land},{paints.Left},{paints.Top},{paints.Level},{paints.Right - paints.Left + 1},{paints.Top - paints.Bottom + 1})";
		if (_details.GetValueOrDefault(change.Key) is not { } details) return null;
		var (left, right, bottom, top) = Box(details);
		return $"worldrows({details.Land},{left},{top},{details.Level},{right - left + 1},{top - bottom + 1},{details.Kind})";
	}

	private static (int Left, int Right, int Bottom, int Top) Box(Details details) => (details.Places.Keys.Min(place => place.X), details.Places.Keys.Max(place => place.X),
		details.Places.Keys.Min(place => place.Y), details.Places.Keys.Max(place => place.Y));

	/// <summary>
	/// The commands that restore what <paramref name="change"/> painted over, from the result of <see cref="ReadBefore"/>; empty when that
	/// result is an error. Places inside the box that the change did not paint are left out, as someone else may have changed them since.
	/// </summary>
	public IReadOnlyList<MapStep> Undo(MapChange change, string? read)
	{
		if (read is null) return [];
		if (_details.TryGetValue(change.Key, out var details) && Box(details) is var (left, right, bottom, top))
			return Restore(read, details.Land, details.Level, details.Kind, (left, right, bottom, top), details.Places.ContainsKey) is { } detail ? [detail] : [];
		if (!_paints.TryGetValue(change.Key, out var paints)
			|| Restore(read, paints.Land, paints.Level, null, (paints.Left, paints.Right, paints.Bottom, paints.Top), place => paints.Covers((place.X, place.Y, paints.Level))) is not { } painted) return [];
		if (paints.Stood is { } stood) return Restand(change, stood) is { } sides ? [painted, .. sides] : [];
		return paints.Before is { } before ? [painted, Set(Map.Map.Id, MapRealities.Branch(paints.Reality, MapAttributes.Land), before)] : [painted];
	}

	/// <summary>
	/// The command that paints what <paramref name="read"/> says of the places of a box that <paramref name="covers"/> holds for; null when it
	/// can't be read. The check reads one of them back.
	/// </summary>
	/// <param name="kind">The kind of <see cref="MapDetail"/>; null for terrain.</param>
	private static MapStep? Restore(string read, string land, int level, string? kind, (int Left, int Right, int Bottom, int Top) box, Func<(int X, int Y), bool> covers)
	{
		if (LandRows.Read(read, (box.Right - box.Left + 1) * (box.Top - box.Bottom + 1), value => value) is not LandRows rows) return null;
		var before = rows.Places.Select(place => (At: (X: box.Left + place.Right, Y: box.Top - place.Down), place.Type)).Where(place => covers(place.At)).ToDictionary(place => place.At, place => place.Type);
		if (before.Count == 0) return null;
		var (x, y, text) = LandRows.Write(before);
		var (first, value) = before.First();
		return new($"@world/paint/{(kind is null ? "" : $"{kind}/")}rows {land}/{Place(x, y, level)}={text}",
			$"worldrows({land},{Place(first.X, first.Y, level)},1,1{(kind is null ? "" : $",{kind}")})", LandRows.Write(new Dictionary<(int X, int Y), string?> { [first] = value }).Text);
	}
}
