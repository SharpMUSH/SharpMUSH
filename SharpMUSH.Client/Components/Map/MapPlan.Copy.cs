using System.Globalization;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Copies (<see cref="MapStamp"/>) in the plan: pasting them, and erasing the places that were cut.</summary>
public sealed partial class MapPlan
{
	/// <summary>
	/// Pastes places with the middle of <paramref name="stamp"/> on (<paramref name="x"/>, <paramref name="y"/>) of the level on show. Each place
	/// becomes as the copied one, whatever was there: its terrain, name and items, and the sides between two of them. A side around them changes
	/// only where the copy has something on it.
	/// </summary>
	/// <param name="shown">The places on show, as planned. They hold every place that is pasted on.</param>
	/// <returns>Whether anything changed.</returns>
	public bool PastePlaces(MapStamp stamp, MapCellsDto shown, int x, int y)
	{
		var z = shown.Level;
		var there = shown.Cells.DistinctBy(cell => (cell.X, cell.Y)).ToDictionary(cell => (cell.X, cell.Y));
		var standing = shown.Walls.Select(wall => new MapSide(wall.X, wall.Y, wall.Side)).Concat(shown.Panes.Select(pane => new MapSide(pane.X, pane.Y, pane.Side))).Select(Owner).ToHashSet();
		var changed = PaintEach(stamp.Places.Select(place => ((place.X + x, place.Y + y), place.Type))
			.Where(place => there.GetValueOrDefault(place.Item1)?.Type != place.Type).ToDictionary(place => place.Item1, place => place.Type), z);
		foreach (var place in stamp.Places)
		{
			var (atX, atY) = (place.X + x, place.Y + y);
			var now = there.GetValueOrDefault((atX, atY));
			// A picture the other map brings itself is not on this one.
			var tile = place.Tile?.StartsWith(OwnPictures, StringComparison.Ordinal) == true && stamp.Map != Map.Map.Id ? null : place.Tile;
			if ((now?.Name ?? "") != (place.Name ?? "")) Do(() => NamePlace(atX, atY, z, place.Name ?? ""));
			if (now?.Tile != tile || tile is not null && (now?.TileSize ?? 1) != place.Size) Do(() => SetItem(atX, atY, z, tile, place.Size));
			if ((now?.Ground ?? "") != (place.Ground ?? "")) Do(() => PlaceGround((now ?? new(atX, atY, place.Type)) with { Tile = tile, TileSize = place.Size }, z, place.Ground ?? ""));
			if (now?.Height != place.Height) Do(() => PlaceHeight((now ?? new(atX, atY, place.Type)) with { Tile = tile, TileSize = place.Size }, z, place.Height));
		}
		foreach (var group in stamp.Sides.GroupBy(side => (side.State, side.Sight, Reason: side.Reason ?? "")))
		{
			var sides = group.Select(side => side.At with { X = side.At.X + x, Y = side.At.Y + y });
			var (state, sight, reason) = group.Key;
			if (state == "open" && sight.Length == 0) sides = sides.Where(side => standing.Contains(Owner(side)));
			changed |= DrawSides(sides, z, Brush(state, sight), reason, literal: true);
		}
		return changed;

		void Do(Action change)
		{
			change();
			changed = true;
		}
	}

	/// <summary>What the names of the pictures a map brings itself begin with.</summary>
	private const string OwnPictures = "own/";

	/// <summary>The brush that draws a side as it was copied.</summary>
	private static MapWallBrush Brush(string state, string sight) => (state, sight) switch
	{
		(MapWallKinds.Wall, MapSight.Clear) => MapWallBrush.Window,
		("open", MapSight.Blocked) => MapWallBrush.Curtain,
		_ => new(state, state, sight),
	};

	/// <summary>Paints each place with its own terrain type, as one change; false when there are none.</summary>
	private bool PaintEach(IReadOnlyDictionary<(int X, int Y), string> places, int z)
	{
		if (places.Count == 0) return false;
		var key = $"paint:{++_next}";
		var painted = places.ToDictionary(place => place.Key, place => (string?)place.Value);
		var (x, y, rows) = LandRows.Write(painted);
		var ((firstX, firstY), type) = places.First();
		_paints[key] = new(Reality, Land, z, x, places.Keys.Min(place => place.Y), places.Keys.Max(place => place.X), y, null, painted, null);
		Upsert(new(key, MapChangeKind.Paste, Map.Map.Id, Place(x, y, z),
			[new($"@world/paint/rows {Land}/{Place(x, y, z)}={rows}", $"worldcell({Land},{Place(firstX, firstY, z)})", type)])
		{
			Other = places.Count.ToString(CultureInfo.InvariantCulture),
			Reality = Reality,
			Painted = Counted(places.Values),
		});
		return true;
	}

	/// <summary>How many of <paramref name="types"/> there are of each, the most first.</summary>
	private static IReadOnlyList<(string Type, int Places)> Counted(IEnumerable<string> types) =>
		[.. types.CountBy(type => type).OrderByDescending(type => type.Value).ThenBy(type => type.Key, StringComparer.Ordinal).Select(type => (type.Key, type.Value))];

	/// <summary>
	/// Pastes joined places with the middle of <paramref name="stamp"/> on (<paramref name="x"/>, <paramref name="y"/>), with their names and the
	/// ways between them. False when a place is in the way: then nothing changes.
	/// </summary>
	public bool PasteSpots(MapStamp stamp, MapCellsDto shown, int x, int y)
	{
		var z = shown.Level;
		var taken = shown.Cells.Select(cell => (cell.X, cell.Y)).ToHashSet();
		var spots = stamp.Cells(x, y).ToList();
		if (spots.Any(taken.Contains)) return false;
		PaintEach(spots.Zip(stamp.Places).ToDictionary(place => place.First, place => place.Second.Type), z);
		_changes[^1] = _changes[^1] with { Adds = [.. spots.Select(spot => (spot.Item1, spot.Item2, z))] };
		foreach (var ((atX, atY), place) in spots.Zip(stamp.Places))
			if (place.Name is { Length: > 0 } name) NamePlace(atX, atY, z, name);
		foreach (var (there, back) in Pairs(stamp.Ways))
		{
			var (from, to) = (spots[there.From], spots[there.To]);
			Link(from.Item1, from.Item2, z, to.Item1, to.Item2, z, there.Names, back?.Names ?? "");
			foreach (var way in new[] { there, back }.OfType<MapStampWay>().Where(way => way.State is not null))
				Side(spots[way.From].Item1, spots[way.From].Item2, z, Way(way.Names), way.State!, Literal(way.Reason ?? ""));
		}
		return true;
	}

	/// <summary>Each way with one that leads back, when there is one: they are made together.</summary>
	private static IEnumerable<(MapStampWay There, MapStampWay? Back)> Pairs(IReadOnlyList<MapStampWay> ways)
	{
		var left = ways.ToList();
		while (left.Count > 0)
		{
			var there = left[0];
			left.RemoveAt(0);
			var back = there.From == there.To ? null : left.Find(way => (way.From, way.To) == (there.To, there.From));
			if (back is not null) left.Remove(back);
			yield return (there, back);
		}
	}

	/// <summary>
	/// Digs copies of the rooms of <paramref name="stamp"/> with its middle on (<paramref name="x"/>, <paramref name="y"/>) of level
	/// <paramref name="z"/>, a cell or a point of the picture, with their terrain, landmarks, signs and sizes, and the exits between them as the kinds of street they are. On a
	/// picture they stay inside it. Gives the keys of the new rooms; null when a room is in the way, and then nothing changes.
	/// </summary>
	public IReadOnlyList<string>? PasteRooms(MapStamp stamp, MapLayout drawn, double x, double y, int z)
	{
		if (!IsGraph)
		{
			var taken = RoomCells(drawn, z);
			if (stamp.Cells((int)x, (int)y).Any(taken.ContainsKey)) return null;
		}
		else (x, y) = Inside(stamp, drawn, x, y);

		var keys = new List<string>();
		foreach (var room in stamp.Rooms)
		{
			var key = Dig(Plain(room.Room.Name), room.X + x, room.Y + y, z, null, "", null);
			Redig(key, _dug[key] with
			{
				Size = IsGraph ? room.Room.Size : Covered(room),
				Environment = room.Room.Environment,
				Landmark = room.Room.Landmark,
				Streets = room.Room.Streets,
				Tile = room.Room.Tile?.StartsWith(OwnPictures, StringComparison.Ordinal) == true && stamp.Map != Map.Map.Id ? null : room.Room.Tile,
				Marks = room.Room.Sign is { } sign ? [sign] : [],
			});
			keys.Add(key);
		}
		foreach (var (there, back) in Pairs([.. stamp.Ways.Where(way => ExitNameProblem(way.Names) is null)]))
			Join(keys[there.From], keys[there.To], there.Names, back?.Names, street: there.Street ?? back?.Street);
		return keys;

		// The cells it covers; a small room, such as a closet, keeps the part of one that it had.
		static double[]? Covered(MapStampRoom room)
		{
			var (width, height) = room.Room.Size is [var wide, var tall, ..] ? (Math.Min(wide, room.Width), Math.Min(tall, room.Height)) : (room.Width, room.Height);
			return (width, height) is (1, 1) ? null : [width, height];
		}

		// A name with softcode in it would be worked out when the room is dug.
		static string Plain(string name) => string.Concat(name.Where(letter => !"=[]%\\".Contains(letter))).Trim() is { Length: > 0 } plain ? plain : "Room";
	}

	/// <summary>The cells of level <paramref name="z"/> that rooms stand on.</summary>
	public static HashSet<(int X, int Y)> TakenCells(MapLayout drawn, int z) => [.. RoomCells(drawn, z).Keys];

	/// <summary>The point nearest to (x, y) at which every room of <paramref name="stamp"/> is inside the picture.</summary>
	public static (double X, double Y) Inside(MapStamp stamp, MapLayout drawn, double x, double y)
	{
		if (drawn.Picture is not var (width, height) || stamp.Rooms.Count == 0) return (x, y);
		var spots = stamp.Rooms.Select(room => (room.X, room.Y, Half: room.Room.Size is [var wide, var tall, ..] ? (X: wide / 2, Y: tall / 2) : (X: 0d, Y: 0d))).ToList();
		return (Math.Round(Within(x, spots.Min(spot => spot.X - spot.Half.X), spots.Max(spot => spot.X + spot.Half.X), width)),
			Math.Round(Within(y, spots.Min(spot => spot.Y - spot.Half.Y), spots.Max(spot => spot.Y + spot.Half.Y), height)));

		static double Within(double at, double least, double most, double size) => most - least > size ? at : Math.Clamp(at, -least, size - most);
	}

	/// <summary>
	/// Erases <paramref name="places"/> of a map with sides, with their names and items and what is on their sides, in every reality.
	/// </summary>
	public void ErasePlacesAndSides(MapCellsDto shown, IReadOnlySet<(int X, int Y)> places)
	{
		var z = shown.Level;
		var there = shown.Cells.Where(cell => places.Contains((cell.X, cell.Y))).ToList();
		if (there.Count == 0) return;
		var standing = shown.Walls.Select(wall => new MapSide(wall.X, wall.Y, wall.Side)).Concat(shown.Panes.Select(pane => new MapSide(pane.X, pane.Y, pane.Side)))
			.Where(side => side.Side is not ("u" or "d")).Select(Owner).Distinct()
			.Where(side => MapSides.Beyond(SpaceKind, side.X, side.Y, side.Side) is var (beyondX, beyondY, _) && (places.Contains((side.X, side.Y)) || places.Contains((beyondX, beyondY)))).ToList();
		DrawSides(standing, z, MapWallBrush.Erase, "");
		foreach (var cell in there)
		{
			if (cell.Ground is not null) PlaceGround(cell, z, "");
			if (cell.Height is not null) PlaceHeight(cell, z, null);
			if (cell.Tile is not null) SetItem(cell.X, cell.Y, z, null);
			if (cell.Name is not null) NamePlace(cell.X, cell.Y, z, "");
		}
		PaintPlaces([.. there.Select(cell => (cell.X, cell.Y))], z, "");
	}

	/// <summary><paramref name="text"/> as a command takes it without working out softcode in it.</summary>
	private static string Literal(string text) => text.IndexOfAny(['\\', '%', '[', ']', '{', '}', '(', ')', ';']) < 0 ? text
		: string.Concat(text.Select(letter => "\\%[]{}();".Contains(letter) ? $"\\{letter}" : letter.ToString()));
}
