using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;

namespace SharpMUSH.Client.Components.Map;

/// <summary>
/// One command of a planned change, and how to tell that it worked: <see cref="Check"/> is read right after it, in the
/// same queue entry, and must give <see cref="Expect"/>, or a dbref when that is null. <c>{new:1}</c> in either stands
/// for the room the plan digs as <c>new:1</c>, once it exists.
/// </summary>
public sealed record MapStep(string Command, string Check, string? Expect)
{
	/// <summary>The step as <c>POST api/commands/batch</c> takes it.</summary>
	public PortalCommandStep Request => new(Command, Check, Expect);
}

/// <summary>A change a builder has planned: what it does, to which room, and the commands that make it, in order.</summary>
/// <param name="Room">The room it changes, or the key of the room it digs (<c>new:1</c>).</param>
/// <param name="Name">That room's name.</param>
public sealed record MapChange(string Key, MapChangeKind Kind, string Room, string Name, IReadOnlyList<MapStep> Steps)
{
	/// <summary>What the review names besides: a new name, the room a way leads to, a level's number.</summary>
	public string? Other { get; init; }

	/// <summary>How many places the change paints with each terrain type, the most first; empty when the review need not list them.</summary>
	public IReadOnlyList<(string Type, int Places)> Painted { get; init; } = [];

	/// <summary>The reality the change is for alone; null for every one.</summary>
	public string? Reality { get; init; }

	/// <summary>For a legend entry of one reality, how it is drawn there.</summary>
	public MapLegendDto? Legend { get; init; }

	/// <summary>For a room's sign, how it will be; null when the change takes it away.</summary>
	public MapMarkDto? Sign { get; init; }

	/// <summary>What it does to the sides of places.</summary>
	public IReadOnlyList<MapSideChange> Sides { get; init; } = [];

	/// <summary>For places marked as seen or not seen, which: a box on one level, or null for the whole map.</summary>
	public MapSeenBox? Seen { get; init; }

	/// <summary>The ways of a graph map it makes and removes.</summary>
	public IReadOnlyList<MapWayChange> Ways { get; init; } = [];

	/// <summary>The places of a graph map it adds.</summary>
	public IReadOnlyList<(int X, int Y, int Z)> Adds { get; init; } = [];

	/// <summary>The places of a graph map it moves; null when it moves none.</summary>
	public MapPlacesMoved? Moved { get; init; }
}

/// <summary>The places from (<paramref name="Left"/>, <paramref name="Bottom"/>) to (<paramref name="Right"/>, <paramref name="Top"/>) on one level.</summary>
public sealed record MapSeenBox(int Level, int Left, int Bottom, int Right, int Top)
{
	public bool Holds(int level, int x, int y) => level == Level && x >= Left && x <= Right && y >= Bottom && y <= Top;

	/// <summary>The box as <c>@world</c> takes it.</summary>
	public string Text => Left == Right && Bottom == Top ? $"{Left},{Bottom},{Level}" : $"{Left},{Bottom},{Level}:{Right},{Top}";
}

/// <summary>A change to one side of a place.</summary>
/// <param name="State">The state it gets, as <see cref="MapPlan.Side"/> takes it; null leaves it.</param>
/// <param name="Sight">Whether it can be seen through, as <see cref="MapPlan.SideSight"/> takes it; null leaves it.</param>
public sealed record MapSideChange(MapSide At, int Z, string? State, string? Reason, string? Sight);

public enum MapChangeKind
{
	Place,
	Unplace,
	Size,
	Add,
	Remove,
	Dig,
	Describe,
	Rename,
	RoomTile,
	RoomType,
	RoomLandmark,
	RoomStreets,
	RoomSign,
	Join,
	RenameExit,
	ExitStreet,
	RemoveExit,
	NameLevel,
	RenameMap,
	MoveMap,
	MapSetting,
	ResetSetting,
	Legend,
	CreateWorld,
	OpenWays,
	Paint,
	Land,
	Paste,
	Side,
	SideSight,
	Walls,
	NamePlace,
	HidePlace,
	PlaceGround,
	PlaceHeight,
	MovePlaces,
	PlaceRoom,
	Link,
	Unlink,
	Item,
	Reveal,
	Forget,
	Share,
}

/// <summary>
/// A builder's changes to one map, kept in the portal until they are applied: nothing is written before then. The plan
/// writes each change as the commands a builder would type, and shows the map as it will be once they have run. No UI
/// state, so the page and the tests share it.
/// </summary>
public sealed partial class MapPlan(MapDto map)
{
	private readonly List<MapChange> _changes = [];
	private readonly Dictionary<string, MapRoomDto> _dug = new();
	private readonly Dictionary<string, (string? From, string To, string? Back, string? Street)> _dugExits = new();
	private readonly Dictionary<string, MapRoomDto> _added = new();
	private readonly Dictionary<string, string> _dugDescriptions = new();
	private readonly Dictionary<string, (string From, string To, string Names, string? Back, string? Street)> _joins = new();
	private readonly Dictionary<string, string> _elsewhere = new();
	private int _next;

	/// <summary>The map as it was read: in <see cref="Reality"/>, or as it is for every one.</summary>
	public MapDto Map { get; private set; } = map;

	/// <summary>
	/// The reality that what is painted and set next is for alone; null for every one. Rooms, exits and the map's name, kind,
	/// size and place among the maps are the same in each.
	/// </summary>
	public string? Reality => Map.Reality;

	/// <summary>Goes on planning on <paramref name="map"/>, the same map read in another reality; what is planned stays.</summary>
	public void Turn(MapDto map) => (Map, Stored) = (map, null);

	/// <summary>How a function or <c>@world</c> names the map's land in <see cref="Reality"/>.</summary>
	private string Land => Reality is { } reality ? $"{Map.Map.Id}/{reality}" : Map.Map.Id;

	/// <summary>The key of a change that each reality may have one of.</summary>
	private string Scoped(string key) => Reality is { } reality ? $"{reality}/{key}" : key;

	/// <summary>What a setting is written as: cleared for one reality, the ordinary one must be told not to count there.</summary>
	private string Cleared(string value) => value.Length == 0 && Reality is not null ? MapRealities.None : value;

	/// <summary>What a written setting shows: nothing where it only keeps the ordinary one out.</summary>
	private string Own(string value) => Reality is not null && MapRealities.IsNone(value) ? "" : value;

	public IReadOnlyList<MapChange> Changes => _changes;

	private bool IsGraph => Map.Map.Kind == MapKinds.Graph;

	/// <summary>Puts <paramref name="room"/> at a cell (x, y on level z) or, on a graph map, at a point of its picture.</summary>
	public void Place(string room, double x, double y, int z = 0)
	{
		if (_dug.TryGetValue(room, out var dug))
		{
			Redig(room, dug with { Position = IsGraph ? [x, y] : [x, y, z] });
			return;
		}
		var target = Room(room);
		var steps = new List<MapStep>();
		if (IsGraph)
		{
			steps.Add(Set(room, "MAP`POS`X", Num(x)));
			steps.Add(Set(room, "MAP`POS`Y", Num(y)));
		}
		else
		{
			steps.Add(Set(room, "MAP`COORDS`X", Num(x)));
			steps.Add(Set(room, "MAP`COORDS`Y", Num(y)));
			if (z != 0 || target?.Position is [_, _, not 0, ..]) steps.Add(Set(room, "MAP`COORDS`Z", Num(z)));
		}
		Upsert(new($"place:{room}", MapChangeKind.Place, room, Name(room), steps));
	}

	/// <summary>
	/// Moves <paramref name="room"/> on the map as <paramref name="drawn"/>. A compass map's rooms follow the one that has
	/// a place, so where no other room joined to it has one, the nearest of them keeps the cell it is drawn on: otherwise
	/// they would all move along, and the map would look the same.
	/// </summary>
	public void Move(MapLayout drawn, string room, double x, double y, int z = 0)
	{
		if (Map.Map.Kind == MapKinds.Compass && drawn.Rooms.TryGetValue(room, out var from) && drawn.Spot(from) != (x, y, z))
		{
			var joined = Joined(drawn, room);
			if (joined.All(other => other.Room.Position is null) && joined.Find(other => other.Room.Editable) is { } nearest)
			{
				var (keptX, keptY, keptZ) = drawn.Spot(nearest);
				Place(nearest.Room.Id, keptX, keptY, keptZ);
			}
		}
		Place(room, x, y, z);
	}

	/// <summary>The rooms <paramref name="room"/> is joined to by exits, however many away, nearest first.</summary>
	private static List<MapPlacement> Joined(MapLayout drawn, string room)
	{
		var beside = drawn.Map.Exits.Where(exit => exit.Destination is not null)
			.SelectMany(exit => new[] { (From: exit.Source, To: exit.Destination!), (From: exit.Destination!, To: exit.Source) })
			.ToLookup(way => way.From, way => way.To);
		var found = new List<string> { room };
		var seen = new HashSet<string> { room };
		for (var at = 0; at < found.Count; at++) found.AddRange(beside[found[at]].Where(to => drawn.Rooms.ContainsKey(to) && seen.Add(to)));
		return [.. found.Skip(1).Select(id => drawn.Rooms[id]).Where(other => !other.Region)];
	}

	/// <summary>Takes away the cell stored for <paramref name="room"/> on a compass map, so its exits place it.</summary>
	public void Unplace(string room)
	{
		if (_dug.TryGetValue(room, out var dug))
		{
			Redig(room, dug with { Position = null });
			return;
		}
		if (Room(room)?.Position is null)
		{
			_changes.RemoveAll(change => change.Key == $"place:{room}");
			return;
		}
		Upsert(new($"place:{room}", MapChangeKind.Unplace, room, Name(room),
			[Set(room, "MAP`COORDS`X", ""), Set(room, "MAP`COORDS`Y", ""), Set(room, "MAP`COORDS`Z", "")]));
	}

	/// <summary>The smallest room on a grid, as a part of a cell: a cupboard beside a hall.</summary>
	public const double LeastSize = 0.25;

	/// <summary>Makes <paramref name="room"/> cover <paramref name="width"/> by <paramref name="height"/> cells, from <see cref="LeastSize"/> (pixels on a graph map); 1 by 1 clears it.</summary>
	public void Size(string room, double width, double height)
	{
		(width, height) = (Math.Max(LeastSize, width), Math.Max(LeastSize, height));
		var clear = IsGraph ? width <= 1 && height <= 1 : (width, height) == (1, 1);
		if (_dug.TryGetValue(room, out var dug))
		{
			Redig(room, dug with { Size = clear ? null : [width, height] });
			return;
		}
		Upsert(new($"size:{room}", MapChangeKind.Size, room, Name(room),
		[
			Set(room, "MAP`SIZE`W", clear ? "" : Num(width)),
			Set(room, "MAP`SIZE`H", clear ? "" : Num(height)),
		]));
	}

	/// <summary>
	/// Sets <paramref name="room"/>'s description: each line break written as <c>%r</c>, as a client would type it.
	/// Blank clears it.
	/// </summary>
	public void Describe(string room, string text)
	{
		var value = Description(text);
		if (_dug.ContainsKey(room))
		{
			if (value.Length == 0) _dugDescriptions.Remove(room);
			else _dugDescriptions[room] = value;
			Upsert(DigChange(room));
			return;
		}
		Upsert(new($"describe:{room}", MapChangeKind.Describe, room, Name(room), [Set(room, "DESCRIBE", value)]));
	}

	/// <summary>The description planned for <paramref name="room"/>, as it will be stored; null when the plan sets none.</summary>
	public string? PlannedDescription(string room) =>
		_dugDescriptions.GetValueOrDefault(room)
		?? _changes.FirstOrDefault(change => change.Key == $"describe:{room}")?.Steps[0].Expect;

	/// <summary>Renames <paramref name="room"/>, or a room the plan digs.</summary>
	public void Rename(string room, string name)
	{
		name = name.Trim();
		if (_dug.TryGetValue(room, out var dug))
		{
			Redig(room, dug with { Name = name });
			return;
		}
		_changes.RemoveAll(change => change.Key == $"rename:{room}");
		if (Map.Rooms.FirstOrDefault(stored => stored.Id == room)?.Name == name) return;
		var previous = Name(room);
		Upsert(new($"rename:{room}", MapChangeKind.Rename, room, previous, [new($"@name {room}={name}", $"name({room})", name)]) { Other = name });
	}

	/// <summary>
	/// Has a tile set draw <paramref name="room"/> as <paramref name="tile"/>: the id of one of its grounds, or a picture of any set
	/// (<see cref="TilePictureName"/>). Empty text leaves it to the room's type.
	/// </summary>
	public void SetRoomTile(string room, string tile)
	{
		_changes.RemoveAll(change => change.Key == $"tile:{room}");
		if ((Room(room)?.Tile ?? "") == tile) return;
		Upsert(new($"tile:{room}", MapChangeKind.RoomTile, room, Name(room), [Set(room, MapAttributes.Tile, tile)]) { Other = tile });
	}

	private const string TypeAttribute = "ENVIRONMENT";

	/// <summary>Gives <paramref name="room"/>, or a room the plan digs, the terrain <paramref name="type"/>, which the map's legend may draw its own way. Empty text clears it.</summary>
	public void SetRoomType(string room, string type)
	{
		type = type.Trim();
		if (_dug.TryGetValue(room, out var dug))
		{
			Redig(room, dug with { Environment = NullIfEmpty(type) });
			return;
		}
		_changes.RemoveAll(change => change.Key == $"type:{room}");
		if (string.Equals(Map.Rooms.FirstOrDefault(stored => stored.Id == room)?.Environment ?? "", type, StringComparison.OrdinalIgnoreCase)) return;
		Upsert(new($"type:{room}", MapChangeKind.RoomType, room, Name(room), [Set(room, TypeAttribute, type)]) { Other = type });
	}

	/// <summary>Stands <paramref name="landmark"/>, such as an inn, in <paramref name="room"/> or in a room the plan digs. Empty text clears it.</summary>
	public void SetRoomLandmark(string room, string landmark)
	{
		landmark = landmark.Trim();
		if (_dug.TryGetValue(room, out var dug))
		{
			Redig(room, dug with { Landmark = NullIfEmpty(landmark) });
			return;
		}
		_changes.RemoveAll(change => change.Key == $"landmark:{room}");
		if (string.Equals(Room(room)?.Landmark ?? "", landmark, StringComparison.OrdinalIgnoreCase)) return;
		Upsert(new($"landmark:{room}", MapChangeKind.RoomLandmark, room, Name(room), [Set(room, MapAttributes.Landmark, landmark)]) { Other = landmark });
	}

	/// <summary>
	/// Has a tile set draw the streets and paths of <paramref name="room"/>, or of a room the plan digs, in <paramref name="shape"/>, one of
	/// <see cref="StreetShapes"/>. Empty text gives them the shape the map has.
	/// </summary>
	public void SetRoomStreets(string room, string shape)
	{
		if (_dug.TryGetValue(room, out var dug))
		{
			Redig(room, dug with { Streets = NullIfEmpty(shape) });
			return;
		}
		_changes.RemoveAll(change => change.Key == $"streets:{room}");
		if ((Room(room)?.Streets ?? "") == shape) return;
		Upsert(new($"streets:{room}", MapChangeKind.RoomStreets, room, Name(room), [Set(room, MapAttributes.Streets, shape)]) { Other = shape });
	}

	/// <summary>
	/// Hangs a sign on <paramref name="room"/> that says what it offers, with an icon and a <c>tone()</c> colour, each empty for none.
	/// With neither <paramref name="label"/> nor <paramref name="icon"/> the sign is taken away.
	/// </summary>
	public void SetRoomSign(string room, string label, string icon, string tone)
	{
		(label, icon, tone) = (label.Trim(), icon.Trim(), tone.Trim());
		if (label.Length + icon.Length == 0) tone = "";
		_changes.RemoveAll(change => change.Key == $"sign:{room}");
		var stored = Map.Rooms.FirstOrDefault(there => there.Id == room)?.Sign;
		var steps = new List<MapStep>();
		if (label != Words(stored)) steps.Add(Set(room, MapAttributes.Mark, label));
		if (icon != (stored?.Icon ?? "")) steps.Add(Set(room, $"{MapAttributes.Mark}`ICON", icon));
		if (tone != (stored?.Tone ?? "")) steps.Add(Set(room, $"{MapAttributes.Mark}`TONE", tone));
		if (steps.Count == 0) return;
		var sign = label.Length + icon.Length == 0 ? null : new MapMarkDto(label.Length > 0 ? label : icon) { Icon = NullIfEmpty(icon), Tone = NullIfEmpty(tone) };
		Upsert(new($"sign:{room}", MapChangeKind.RoomSign, room, Name(room), steps) { Other = sign?.Label ?? "", Sign = sign });
	}

	/// <summary>The words written on <paramref name="sign"/>. One with none of its own is called by its icon's name, which is not written on it.</summary>
	public static string Words(MapMarkDto? sign) => sign is null || sign.Label == sign.Icon ? "" : sign.Label;

	/// <summary>
	/// What the changed rooms and exits are drawn as, as a JSON object: the ground or picture of each by dbref, where empty text lets the terrain and
	/// landmark decide, and its terrain and landmark, the shape of its streets, or the kind of street of an exit, by the dbref with <see cref="MapRoomKeys"/>. A map inside this one also has its place and size. The shape of the map's
	/// streets is there too. An empty string when none changes.
	/// </summary>
	public string RoomTiles()
	{
		var changed = _changes.Where(change => RoomKey(change) is not null).ToDictionary(change => RoomKey(change)!, change => change.Other!);
		foreach (var region in Map.Regions.Where(region => _changes.Any(change => change.Room == region.Id)))
		{
			var planned = Planned(region);
			if (!Same(planned.Position, region.Position)) changed[region.Id + MapRoomKeys.At] = Written(planned.Position);
			if (!Same(planned.Size, region.Size)) changed[region.Id + MapRoomKeys.Size] = Written(planned.Size);
		}
		if (PlannedStreets() is var streets && streets != Map.Streets) changed[MapRoomKeys.Streets] = streets ?? "";
		return changed.Count > 0 ? JsonSerializer.Serialize(changed) : "";

		static bool Same(double[]? one, double[]? other) => (one ?? []).SequenceEqual(other ?? []);
		static string Written(double[]? numbers) => string.Join(',', (numbers ?? []).Select(Num));
	}

	private static string? RoomKey(MapChange change) => change.Kind switch
	{
		MapChangeKind.RoomTile => change.Room,
		MapChangeKind.RoomType or MapChangeKind.ExitStreet => change.Room + MapRoomKeys.Terrain,
		MapChangeKind.RoomLandmark => change.Room + MapRoomKeys.Landmark,
		MapChangeKind.RoomStreets => change.Room + MapRoomKeys.Streets,
		_ => null,
	};

	/// <summary>
	/// Opens an exit <paramref name="names"/> from <paramref name="from"/>, a room on the map, to <paramref name="to"/>,
	/// and, when given, <paramref name="back"/> the other way. Either may be a room the plan digs. <paramref name="to"/>
	/// may be a room on another map or on none, by its dbref, called <paramref name="toName"/>. A tile set draws both exits
	/// as the kind of street <paramref name="street"/>, such as an alley; null for the ordinary one.
	/// </summary>
	public string Join(string from, string to, string names, string? back, string? toName = null, string? street = null)
	{
		var key = $"join:{++_next}";
		if (Room(to) is null && toName is not null) _elsewhere[to] = toName;
		_joins[key] = (from, to, names.Trim(), string.IsNullOrWhiteSpace(back) ? null : back.Trim(), street);
		Upsert(JoinChange(key));
		return key;
	}

	/// <summary>Gives the exit <paramref name="exit"/> new names: its name, then its aliases after <c>;</c>.</summary>
	public void RenameExit(string exit, string names)
	{
		var current = Map.Exits.FirstOrDefault(candidate => candidate.Id == exit);
		_changes.RemoveAll(change => change.Key == $"remove-exit:{exit}");
		Upsert(new($"rename-exit:{exit}", MapChangeKind.RenameExit, exit, current?.Name ?? exit,
			[new($"@name {exit}={names.Trim()}", $"name({exit})", First(names))])
		{ Other = First(names) });
	}

	/// <summary>
	/// Has a tile set draw <paramref name="exit"/> as the kind of street or path <paramref name="type"/>, such as an alley; empty text as its
	/// ordinary one. The way back is drawn as the same street, so one that has a kind of its own, or is given one in the plan, gets this one too.
	/// </summary>
	public void SetExitStreet(string exit, string type)
	{
		var opened = Preview().Exits.Where(Opens).ToList();
		if (Map.Exits.Concat(opened).FirstOrDefault(candidate => candidate.Id == exit) is not { } way) return;
		Set(way);
		foreach (var back in Map.Exits.Where(back => back.Editable).Concat(opened).Where(back => back.Source == way.Destination && back.Destination == way.Source && back.Id != exit && HasKind(back))) Set(back);

		bool HasKind(MapExitDto other) => other.Environment is not null || _changes.Any(change => change.Key == $"street:{other.Id}");

		void Set(MapExitDto changed)
		{
			if (Opened(changed.Id) is { } key)
			{
				if (_joins.TryGetValue(key, out var join))
				{
					_joins[key] = join with { Street = NullIfEmpty(type) };
					Upsert(JoinChange(key));
				}
				else
				{
					_dugExits[key] = _dugExits[key] with { Street = NullIfEmpty(type) };
					Upsert(DigChange(key));
				}

				return;
			}

			_changes.RemoveAll(change => change.Key == $"street:{changed.Id}");
			if (string.Equals(changed.Environment ?? "", type, StringComparison.OrdinalIgnoreCase)) return;
			Upsert(new($"street:{changed.Id}", MapChangeKind.ExitStreet, changed.Id, changed.Name, [MapPlan.Set(changed.Id, TypeAttribute, type)]) { Other = type });
		}
	}

	/// <summary>The kind of street <paramref name="exit"/> is drawn as once the plan has run: its own, or that of the way back; empty for the ordinary one.</summary>
	public string StreetOf(MapExitDto exit)
	{
		return Own(exit) ?? Map.Exits.Concat(Preview().Exits.Where(Opens)).Where(back => back.Source == exit.Destination && back.Destination == exit.Source).Select(Own).FirstOrDefault(type => type is not null) ?? "";

		string? Own(MapExitDto way) =>
			Opened(way.Id) is { } key ? _joins.TryGetValue(key, out var join) ? join.Street : _dugExits[key].Street
			: _changes.FirstOrDefault(change => change.Key == $"street:{way.Id}") is { } planned ? NullIfEmpty(planned.Other!) : NullIfEmpty(way.Environment ?? "");
	}

	/// <summary>Whether <paramref name="exit"/> is one the plan opens.</summary>
	public bool Opens(MapExitDto exit) => Opened(exit.Id) is not null;

	/// <summary>The key of the change that opens <paramref name="exit"/>, which <see cref="Preview"/> names after it; null for an exit that is there already.</summary>
	private string? Opened(string exit) =>
		exit.LastIndexOf(':') is > 0 and var end && exit[..end] is var key && (_joins.ContainsKey(key) || _dugExits.ContainsKey(key)) ? key : null;

	/// <summary>Destroys the exit <paramref name="exit"/>.</summary>
	public void RemoveExit(string exit)
	{
		var current = Map.Exits.FirstOrDefault(candidate => candidate.Id == exit);
		_changes.RemoveAll(change => change.Key == $"rename-exit:{exit}" || change.Key == $"street:{exit}");
		Upsert(new($"remove-exit:{exit}", MapChangeKind.RemoveExit, exit, current?.Name ?? exit,
			[new($"@destroy {exit}", $"or(not(valid({exit})),hasflag({exit},GOING))", "1")]));
	}

	/// <summary>Names level <paramref name="level"/> of the map; blank leaves it numbered.</summary>
	public void NameLevel(int level, string name)
	{
		var number = level.ToString(CultureInfo.InvariantCulture);
		Upsert(new(Scoped($"level:{number}"), MapChangeKind.NameLevel, number, name.Trim(),
			[Set(Map.Map.Id, MapRealities.Branch(Reality, $"MAP`LEVEL`{number}"), Cleared(name.Trim()))])
		{ Other = number, Reality = Reality });
	}

	/// <summary>Renames the map object.</summary>
	public void RenameMap(string name)
	{
		var id = Map.Map.Id;
		_changes.RemoveAll(change => change.Key == "map:name");
		if (Map.Map.Name == name.Trim()) return;
		Upsert(new("map:name", MapChangeKind.RenameMap, id, Map.Map.Name, [new($"@name {id}={name.Trim()}", $"name({id})", name.Trim())])
		{ Other = name.Trim() });
	}

	/// <summary>
	/// Zones the map to <paramref name="parent"/>, another map, so it shows inside it as a region; null takes it out of
	/// any. <paramref name="parentName"/> is how the review names it.
	/// </summary>
	public void MoveMap(string? parent, string? parentName)
	{
		var id = Map.Map.Id;
		Upsert(new("map:parent", MapChangeKind.MoveMap, id, Map.Map.Name,
			[new($"@chzone {id}={parent ?? "none"}", $"num(zone({id}))", parent ?? "#-1")])
		{ Other = parentName ?? "" });
	}

	/// <summary>The map's picture, by its address; empty takes it away.</summary>
	public void SetBackdrop(string url) => SetMap("backdrop", MapAttributes.Backdrop, Cleared(url.Trim()));

	/// <summary>The map's size: cells on a grid, the picture's pixels on a picture map.</summary>
	public void SetMapSize(double width, double height)
	{
		var id = Map.Map.Id;
		Upsert(new("map:size", MapChangeKind.MapSetting, id, MapAttributes.Size, [Set(id, MapAttributes.Width, Num(width)), Set(id, MapAttributes.Height, Num(height))])
		{ Other = $"{Num(width)} × {Num(height)}" });
	}

	/// <summary>The level the map opens on for someone who is not on it; null leaves it at the ground.</summary>
	public void SetDefaultLevel(int? level) =>
		SetMap("level", MapAttributes.Level, level?.ToString(CultureInfo.InvariantCulture) ?? Cleared(""));

	/// <summary>
	/// How the legend draws <paramref name="type"/>: its label, a <c>tone()</c> colour's name and an icon name or a
	/// character or two. An empty value clears that part. For one reality only what it has otherwise than now is written.
	/// </summary>
	/// <param name="tile">The ground or way of the map's tile set it is drawn as; empty leaves that to the set, and null is not set.</param>
	/// <param name="sight">How it affects the view, as <see cref="MapSight.Kind"/> reads it; empty when it does not block the view, and null is not set.</param>
	/// <param name="height">How high its ground is, as a number; empty for none, and null is not set.</param>
	public void SetLegend(string type, string label, string tone, string icon, string? tile = null, string? sight = null, string? height = null)
	{
		var id = Map.Map.Id;
		var key = type.Trim().ToUpperInvariant();
		if (Reality is not null)
		{
			SetRealityLegend(key, type.Trim(), label.Trim(), tone.Trim(), icon.Trim(), tile?.Trim(), sight, height);
			return;
		}
		Upsert(new($"legend:{key}", MapChangeKind.Legend, id, type.Trim(),
		[
			Set(id, $"{MapAttributes.Legend}`{key}`LABEL", label.Trim()),
			Set(id, $"{MapAttributes.Legend}`{key}`TONE", tone.Trim()),
			Set(id, $"{MapAttributes.Legend}`{key}`ICON", icon.Trim()),
			.. tile is null ? (MapStep[])[] : [Set(id, $"{MapAttributes.Legend}`{key}`TILE", tile.Trim())],
			.. sight is null ? (MapStep[])[] : [Set(id, $"{MapAttributes.Legend}`{key}`{MapSight.LegendSight}", sight)],
			.. height is null ? (MapStep[])[] : [Set(id, $"{MapAttributes.Legend}`{key}`{MapSight.LegendHeight}", height)],
		])
		{ Other = label.Trim() });
	}

	private void SetRealityLegend(string key, string type, string label, string tone, string icon, string? tile, string? sight, string? height)
	{
		var id = Map.Map.Id;
		var stored = Map.Legend.FirstOrDefault(entry => string.Equals(entry.Type, type, StringComparison.OrdinalIgnoreCase));
		// What is planned for every reality counts here too, where this one has nothing of its own.
		var shared = _changes.FirstOrDefault(planned => planned.Key == $"legend:{key}");
		var steps = new List<MapStep>();
		Differ("LABEL", label, stored is null || stored.Label == stored.Type ? "" : stored.Label);
		Differ("TONE", tone, stored?.Tone ?? "");
		Differ("ICON", icon, stored?.Icon ?? "");
		if (tile is not null) Differ("TILE", tile, stored?.Tile ?? "");
		if (sight is not null) Differ(MapSight.LegendSight, sight, stored?.Sight ?? "");
		if (height is not null) Differ(MapSight.LegendHeight, height, HeightText(stored?.Height));
		var change = Scoped($"legend:{key}");
		if (steps.Count == 0)
		{
			_changes.RemoveAll(planned => planned.Key == change);
			return;
		}
		Upsert(new(change, MapChangeKind.Legend, id, type, steps)
		{
			Other = label,
			Reality = Reality,
			Legend = new MapLegendDto(stored?.Type ?? type.ToLowerInvariant(), label.Length > 0 ? label : stored?.Type ?? type, NullIfEmpty(tone.ToLowerInvariant()), NullIfEmpty(icon))
			{
				Char = stored?.Char,
				Tile = tile is null ? stored?.Tile : NullIfEmpty(tile.ToLowerInvariant()),
				Sight = sight is null ? stored?.Sight : NullIfEmpty(sight),
				Height = height is null ? stored?.Height : HeightOf(height),
			},
		});

		void Differ(string field, string value, string now)
		{
			var setting = $"{MapAttributes.Legend}`{key}`{field}";
			if (!OwnSettings.Contains(setting) && shared?.Steps.FirstOrDefault(step => step.Check == Set(id, setting, "").Check)?.Expect is { } planned) now = planned;
			if (!string.Equals(value, now, StringComparison.OrdinalIgnoreCase) || field == "LABEL" && value != now)
				steps.Add(Set(id, MapRealities.Branch(Reality, setting), Cleared(value)));
		}
	}

	/// <summary>A kind's height as its setting is written: empty for none.</summary>
	public static string HeightText(int? height) => height?.ToString(CultureInfo.InvariantCulture) ?? "";

	private static int? HeightOf(string text) => text.Length == 0 ? null : MapSight.Height(text);

	/// <summary>
	/// Takes away what <see cref="Reality"/> alone has for <paramref name="setting"/>, named as the ordinary attribute, so that counts there
	/// again; a change planned to it for this reality is dropped.
	/// </summary>
	public void ResetSetting(string setting)
	{
		if (Reality is null) return;
		var step = Set(Map.Map.Id, MapRealities.Branch(Reality, setting), "");
		foreach (var change in _changes.Where(change => change.Reality == Reality && change.Steps.Any(planned => planned.Check == step.Check)).ToList())
		{
			MapStep[] left = [.. change.Steps.Where(planned => planned.Check != step.Check)];
			if (left.Length == 0) _changes.Remove(change);
			else _changes[_changes.IndexOf(change)] = change with { Steps = left, Legend = Without(change.Legend, setting) };
		}
		Upsert(new(Scoped($"reset:{setting}"), MapChangeKind.ResetSetting, Map.Map.Id, setting, [step]) { Reality = Reality });
	}

	/// <summary>A planned legend entry with the field <paramref name="setting"/> names as the map has it.</summary>
	private MapLegendDto? Without(MapLegendDto? planned, string setting)
	{
		if (planned is null) return null;
		var stored = Map.Legend.FirstOrDefault(entry => string.Equals(entry.Type, planned.Type, StringComparison.OrdinalIgnoreCase));
		return setting[(setting.LastIndexOf('`') + 1)..] switch
		{
			"LABEL" => planned with { Label = stored?.Label ?? planned.Type },
			"TONE" => planned with { Tone = stored?.Tone },
			"ICON" => planned with { Icon = stored?.Icon },
			"TILE" => planned with { Tile = stored?.Tile },
			MapSight.LegendSight => planned with { Sight = stored?.Sight },
			MapSight.LegendHeight => planned with { Height = stored?.Height },
			_ => planned,
		};
	}

	/// <summary>The settings <see cref="Reality"/> has of its own once the plan has run, as the ordinary attributes they take the place of.</summary>
	public IEnumerable<string> OwnSettings =>
		Map.OwnSettings.Where(setting => Changed($"reset:{setting}") is null);

	/// <summary>
	/// The tile set the map's places are drawn with, <c>package/set</c>; <see cref="NoTiles"/> draws them plain, and empty
	/// leaves it to the map around this one.
	/// </summary>
	public void SetTiles(string set) => SetMap("tiles", MapAttributes.Tiles, set.Trim());

	/// <summary>The tile set <paramref name="level"/> is drawn with; <see cref="NoTiles"/> draws it plain, and empty leaves it to the whole map's.</summary>
	public void SetLevelTiles(int level, string set) =>
		SetMap(string.Create(CultureInfo.InvariantCulture, $"{LevelSetKey}{level}"), MapAttributes.LevelTiles(level), set.Trim());

	/// <summary>The palette those pictures are shown in: its id, or softcode that gives one; empty for the set's own colours.</summary>
	public void SetPalette(string palette) => SetMap("palette", MapAttributes.Palette, Cleared(palette.Trim()));

	/// <summary>A palette the map defines itself, for <see cref="SetPalette"/> to name by <paramref name="id"/>; null takes it away.</summary>
	public void SetOwnPalette(string id, MapPaletteSpec? palette) =>
		SetMap($"{OwnPaletteKey}{id}", $"{MapAttributes.Palettes}`{id.ToUpperInvariant()}", palette?.Write() ?? Cleared(""));

	/// <summary>
	/// An effect over the map's pictures: JSON for <see cref="MapEffectSpec"/>, softcode that gives it, or <see cref="MapEffectSpec.None"/> to
	/// leave out one of the map around it; empty takes it away.
	/// </summary>
	public void SetEffect(string id, string text) =>
		SetMap($"{EffectKey}{id}", $"{MapAttributes.Effects}`{id.ToUpperInvariant()}", OneLine(text));

	/// <summary>Softcode or JSON typed over several lines as the one line a command takes.</summary>
	private static string OneLine(string text) => string.Join(' ', text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

	/// <summary>A picture the map brings itself, for places to name <c>own/&lt;id&gt;</c>; null takes it away.</summary>
	public void SetOwnPicture(string id, MapPictureSpec? picture) =>
		SetMap($"{OwnPictureKey}{id}", $"{MapAttributes.Pictures}`{id.ToUpperInvariant()}", picture?.Write() ?? Cleared(""));

	/// <summary>Whether the map's walls can be seen through, <see cref="MapSight.Clear"/> or <see cref="MapSight.Blocked"/>.</summary>
	public void SetWallSight(string sight) => SetMap("sight:wall", MapSight.WallAttribute, sight);

	/// <summary>Whether the map's locked sides can be seen through, <see cref="MapSight.Clear"/> or <see cref="MapSight.Blocked"/>.</summary>
	public void SetLockSight(string sight) => SetMap("sight:lock", MapSight.LockAttribute, sight);

	/// <summary>
	/// How many places far characters see, on a map that shows each of them only the places they have seen; null shows everyone every place.
	/// </summary>
	public void SetExplore(int? places) =>
		SetMap("explore", MapSight.ExploreAttribute, places is { } far ? Math.Clamp(far, 1, MapSight.MostExplore).ToString(CultureInfo.InvariantCulture) : Cleared(""));

	/// <summary>
	/// Marks <paramref name="places"/> (null for the whole map) as seen or not seen by <paramref name="character"/>, or for everyone when that is empty.
	/// </summary>
	public void Mark(string character, MapSeenBox? places, bool seen)
	{
		var (land, who) = (places is null ? Land : $"{Land}/{places.Text}", character.Length == 0 ? "" : $"pmatch({character})");
		var one = places is null ? null : $"worldexplored({Land},{who},{places.Left} {places.Bottom} {places.Level})";
		// A place that is no longer marked still counts as seen while the character sees it, or when it is marked for everyone.
		var check = (seen, one) switch
		{
			(true, { } place) => place,
			(true, null) => $"eq(worldexplored({Land},{who},count),worldexplored({Land},{who},total))",
			(false, { } place) => $"t(member(0 1,{place}))",
			_ => $"isint(worldexplored({Land},{who}))",
		};
		Upsert(new($"seen:{++_next}", seen ? MapChangeKind.Reveal : MapChangeKind.Forget, Map.Map.Id, character,
			[new($"@world/{(seen ? "reveal" : "forget")} {land}{(character.Length == 0 ? "" : $"={character}")}", check, "1")])
		{ Other = places?.Text, Seen = places, Reality = Reality });
	}

	/// <summary>Marks every place <paramref name="from"/> has seen as seen by <paramref name="to"/> too.</summary>
	public void ShareSeen(string from, string to) =>
		Upsert(new($"seen:{++_next}", MapChangeKind.Share, Map.Map.Id, to,
			[new($"@world/share {Land}={from},{to}", $"isint(worldexplored({Land},pmatch({to})))", "1")])
		{ Other = from, Reality = Reality });

	/// <summary>
	/// The places of <paramref name="cells"/> that <paramref name="character"/> (empty for everyone) will not have seen once the plan has run, from the places
	/// marked for them, <paramref name="own"/>, and for everyone, <paramref name="common"/>. What another character shares is known only once it is applied.
	/// </summary>
	public MapExploredDto Unseen(MapCellsDto cells, string character, MapMarksDto own, MapMarksDto common)
	{
		var of = (cells, character, own, common);
		if (_shownUnseen is { } shown && shown.Of == of && AsPlanned(shown.Plan)) return shown.Unseen;
		var planned = PlannedUnseen(cells, character, own, common);
		_shownUnseen = (of, Planning(), planned);
		return planned;
	}

	private MapExploredDto PlannedUnseen(MapCellsDto cells, string character, MapMarksDto own, MapMarksDto common)
	{
		var all = Places(common);
		var theirs = character.Length == 0 ? all : Places(own);
		foreach (var change in _changes.Where(change => change.Kind is MapChangeKind.Reveal or MapChangeKind.Forget && (change.Reality is null || change.Reality == Reality)))
		{
			var marks = change.Name.Length == 0 ? all : string.Equals(change.Name, character, StringComparison.OrdinalIgnoreCase) ? theirs : null;
			if (marks is null) continue;
			for (var y = cells.Bottom; y <= cells.Top; y++)
			{
				for (var x = cells.Left; x <= cells.Right; x++)
				{
					if (change.Seen is { } box && !box.Holds(cells.Level, x, y)) continue;
					if (change.Kind == MapChangeKind.Reveal) marks.Add((x, y));
					else marks.Remove((x, y));
				}
			}
		}
		var unseen = new List<MapRunDto>();
		for (var y = cells.Top; y >= cells.Bottom; y--)
		{
			for (var x = cells.Left; x <= cells.Right; x++)
			{
				if (theirs.Contains((x, y)) || all.Contains((x, y))) continue;
				if (unseen.Count > 0 && unseen[^1] is var last && last.Y == y && last.To == x - 1) unseen[^1] = last with { To = x };
				else unseen.Add(new(y, x, x));
			}
		}
		return new(unseen, []);

		static HashSet<(int X, int Y)> Places(MapMarksDto marks) =>
			[.. marks.Seen.SelectMany(run => Enumerable.Range(run.From, run.To - run.From + 1).Select(x => (x, run.Y)))];
	}

	private const string LevelSetKey = "leveltiles:", OwnPaletteKey = "palettes:", EffectKey = "effects:", OwnPictureKey = "pictures:";

	/// <summary>The number the pictures' chances are taken from: another draws the same land with its trees and houses elsewhere.</summary>
	public void SetSeed(int seed) => SetMap("seed", MapAttributes.Seed, seed.ToString(CultureInfo.InvariantCulture));

	/// <summary>How many tiles there are from one room of a map of rooms to the next: one of <see cref="TileRoomsSpec.Spacings"/>.</summary>
	public void SetSpacing(int spacing) =>
		SetMap("spacing", MapAttributes.Spacing, spacing == TileRoomsSpec.Spacing ? Cleared("") : spacing.ToString(CultureInfo.InvariantCulture));

	/// <summary>The shape of the streets and paths of every room that has none of its own: one of <see cref="StreetShapes"/>.</summary>
	public void SetStreets(string shape) => SetMap("streets", MapAttributes.Streets, shape == StreetShapes.Straight ? Cleared("") : shape);

	private string? PlannedStreets() => Changed("map:streets") is { } streets ? StreetShapes.Read(Own(Value(streets))) : Map.Streets;

	/// <summary>The tile set of a map that is drawn plain whatever the map around it uses.</summary>
	public const string NoTiles = MapTilesDto.Plain;

	/// <summary>The tile set settings once the plan has run.</summary>
	private MapTilesDto? PlannedTiles()
	{
		if (Map.Tiles is not { } tiles) return null;
		var own = Changed("map:tiles") is { } set ? NullIfEmpty(Value(set)) : tiles.OwnSet;
		var drawn = own ?? tiles.InheritedSet;
		var levels = Planned(LevelSetKey, tiles.OwnLevelSets, level => level.Level.ToString(CultureInfo.InvariantCulture),
			(level, planned) => new(int.Parse(level, CultureInfo.InvariantCulture), planned));
		return tiles with
		{
			OwnSet = own,
			Set = drawn is null || MapTilesDto.IsPlain(drawn) ? null : drawn,
			OwnLevelSets = levels,
			LevelSets = MapTilesDto.Levels(levels, own, tiles.InheritedLevelSets),
			OwnPalette = Changed("map:palette") is { } palette ? NullIfEmpty(Own(Value(palette))) : tiles.OwnPalette,
			OwnPalettes = Planned(OwnPaletteKey, tiles.OwnPalettes, own => own.Id, (id, text) => new(id, text)),
			OwnPictures = Planned(OwnPictureKey, tiles.OwnPictures, own => own.Id, (id, text) => new(id, text)),
			OwnEffects = Planned(EffectKey, tiles.OwnEffects, own => own.Id, (id, text) => new(id, text)),
			Seed = Changed("map:seed") is { } seed ? int.Parse(Value(seed), CultureInfo.InvariantCulture) : tiles.Seed,
		};
	}

	/// <summary>What the map keeps under names of its own, as the changes whose keys start with <paramref name="kind"/> leave it.</summary>
	private IReadOnlyList<T> Planned<T>(string kind, IReadOnlyList<T> stored, Func<T, string> id, Func<string, string, T> made)
	{
		var prefix = Scoped($"map:{kind}");
		var planned = _changes.Where(change => change.Key.StartsWith(prefix, StringComparison.Ordinal))
			.ToDictionary(change => change.Key[prefix.Length..], change => Value(change), StringComparer.Ordinal);
		return planned.Count == 0
			? stored
			: [.. stored.Where(own => !planned.ContainsKey(id(own)))
				.Concat(planned.Where(change => (kind == OwnPaletteKey ? Own(change.Value) : change.Value).Length > 0).Select(change => made(change.Key, change.Value)))
				.OrderBy(id, StringComparer.Ordinal)];
	}

	private void SetMap(string key, string attribute, string value)
	{
		var id = Map.Map.Id;
		Upsert(new(Scoped($"map:{key}"), MapChangeKind.MapSetting, id, attribute, [Set(id, MapRealities.Branch(Reality, attribute), value)])
		{ Other = attribute == MapAttributes.Effects || attribute.EndsWith("`TILES", StringComparison.Ordinal) ? value : Own(value), Reality = Reality });
	}

	/// <summary>
	/// Makes the map a world map, which keeps its places itself (<c>@world/create</c>), of square places or of hexagons.
	/// </summary>
	public void CreateWorld(string space = MapSpaces.Square)
	{
		var id = Map.Map.Id;
		var command = space == MapSpaces.Square ? $"@world/create {id}" : $"@world/create {id}={space}";
		Upsert(new("world:create", MapChangeKind.CreateWorld, id, Map.Map.Name,
			[new(command, $"worldmap({id})", space)]));
	}

	/// <summary>
	/// Opens the direction exits that walk the map (world-grid's <c>+map/exits</c>), one for each way out of its places;
	/// the map must be a room.
	/// </summary>
	public void OpenWays()
	{
		var id = Map.Map.Id;
		Upsert(new("world:ways", MapChangeKind.OpenWays, id, Map.Map.Name,
			[new($"+map/exits {id}", $"gte(words(lexits({id})),words(worldmap({id},ways)))", "1")]));
	}

	/// <summary>The state of a side that is in one reality as it is in every other.</summary>
	public const string OrdinarySide = "ordinary";

	/// <summary>
	/// A command that gives a place <paramref name="value"/>, which <c>worldcell()</c> with <paramref name="cell"/> then tells. Taken away
	/// for one reality, the place has what it has in every other there.
	/// </summary>
	private MapStep Painted(string command, string cell, string value) => value.Length == 0 && Reality is not null
		? new(command, $"comp(worldcell({Land},{cell}),worldcell({Map.Map.Id},{cell}))", "0")
		: new(command, $"worldcell({Land},{cell})", value);

	/// <summary>
	/// Sets side <paramref name="side"/> of place (x, y, z): <c>open</c>, <c>wall</c>, <c>oneway</c> or <c>lock</c> (which
	/// keeps the key it has), with the reason a refused mover is told. The check reads the way out through it, which is <c>none</c> or <c>closed</c> when the place
	/// beyond is unpainted or closed, whatever the side holds. For one reality, <see cref="OrdinarySide"/> takes what it alone has there away.
	/// </summary>
	public void Side(int x, int y, int z, string side, string state, string reason)
	{
		var id = Map.Map.Id;
		var at = Place(x, y, z);
		var value = state == OrdinarySide ? "" : reason.Trim().Length > 0 ? $"{state},{reason.Trim()}" : state;
		Last(new(Spot(Scoped($"side:{at}/{side}")), MapChangeKind.Side, id, $"{at}/{side}",
			[new($"@world/wall {Land}/{at}/{side}={value}", StateCheck(x, y, z, side, state), "1")])
		{ Other = state, Reality = Reality, Sides = [new(new(x, y, side), z, state, NullIfEmpty(reason.Trim()), null)] });
	}

	/// <summary>Whether side <paramref name="side"/> of place (x, y, z) has been set to <paramref name="state"/>, as softcode that gives 1.</summary>
	private string StateCheck(int x, int y, int z, string side, string state)
	{
		var (id, way) = (Map.Map.Id, $"{x},{y},{z},{side}");
		return state == OrdinarySide
			// Where only this reality has a place or a way, there is no ordinary one to be the same as.
			? $"cor(strmatch(worldway({id},{way}),none),not(comp(worldway({Land},{way}),worldway({id},{way}))))"
			: $"t(match({state} none closed,worldway({Land},{way})))";
	}

	/// <summary>
	/// Whether side <paramref name="side"/> of place (x, y, z) can be seen through, whether or not a wall is there: <see cref="MapSight.Clear"/> or
	/// <see cref="MapSight.Blocked"/>. Empty leaves it to the map's rules or, for one reality, to what the side ordinarily does.
	/// </summary>
	public void SideSight(int x, int y, int z, string side, string sight)
	{
		var at = Place(x, y, z);
		var (check, expected) = SightCheck(x, y, z, side, sight);
		Last(new(Scoped($"sight:{at}/{side}"), MapChangeKind.SideSight, Map.Map.Id, $"{at}/{side}",
			[new($"@world/sight {Land}/{at}/{side}={sight}", check, expected)])
		{ Other = sight, Reality = Reality, Sides = [new(new(x, y, side), z, null, null, sight)] });
	}

	/// <summary>The softcode that checks a side's view setting was saved, and the result it should give.</summary>
	private (string Check, string Expected) SightCheck(int x, int y, int z, string side, string sight)
	{
		string Now(string land) => $"grab(worldcell({land},{x},{y},{z},panes),{side}:*)";
		return sight.Length > 0 ? (Now(Land), $"{side}:{sight}")
			: Reality is null ? (Now(Land), "")
			: ($"comp({Now(Land)},{Now(Map.Map.Id)})", "0");
	}

	/// <summary>
	/// Draws <paramref name="brush"/> on <paramref name="sides"/> of places on level <paramref name="z"/>, as one change: a command for each
	/// straight run of them. A side that is that way already is left out; false when that is all of them.
	/// </summary>
	/// <param name="reason">What a mover refused there is told; empty keeps the reason a side has, unless it is a copied one.</param>
	/// <param name="literal">The reason was read from the map, not typed: softcode in it is not worked out, and empty takes away the one a side has.</param>
	public bool DrawSides(IEnumerable<MapSide> sides, int z, MapWallBrush brush, string reason, bool literal = false)
	{
		var now = Stored is { } read && read.Level == z ? Preview(read) : null;
		var walls = now is null ? [] : WallsBySide(now);
		var panes = now?.Panes.ToDictionary(pane => new MapSide(pane.X, pane.Y, pane.Side), pane => pane.Sight) ?? [];
		var why = brush.Refuses ? reason.Trim() : "";
		var changes = new List<MapSideChange>();
		foreach (var side in sides)
		{
			var sight = panes.GetValueOrDefault(Owner(side)) ?? "";
			var states = !Stands(side);
			var sees = brush.Sight is not null && (brush.State == OrdinarySide || sight != brush.Sight);
			if (states || sees) changes.Add(new(side, z, states ? brush.State : null, states ? NullIfEmpty(why) : null, sees ? brush.Sight : null));
		}
		if (changes.Count == 0) return false;

		var value = why.Length > 0 ? $"{brush.State},{(literal ? Literal(why) : why)}" : brush.State == OrdinarySide ? "" : brush.State;
		var steps = new List<MapStep>();
		foreach (var (box, side) in Runs(changes.Where(change => change.State is not null), z))
			steps.Add(new($"@world/wall {Land}/{box.Text}/{side}={value}", StateCheck(box.X, box.Y, z, side, brush.State), "1"));
		foreach (var (box, side) in Runs(changes.Where(change => change.Sight is not null), z))
		{
			var (check, expected) = SightCheck(box.X, box.Y, z, side, brush.Sight!);
			steps.Add(new($"@world/sight {Land}/{box.Text}/{side}={brush.Sight}", check, expected));
		}
		Upsert(new($"walls:{++_next}", MapChangeKind.Walls, Map.Map.Id, changes.Count.ToString(CultureInfo.InvariantCulture), steps)
		{ Other = brush.Key, Reality = Reality, Sides = changes });
		return true;

		bool Stands(MapSide side)
		{
			// Whether one reality has something of its own there is not known from what stands there.
			if (brush.State == OrdinarySide || now is null || !Known(now, side)) return false;
			if (walls.GetValueOrDefault(Owner(side)) is not { } wall) return brush.State == "open";
			return wall.Kind == brush.State && (why.Length == 0 && !literal || why == (wall.Reason ?? ""))
				&& (wall.Kind != MapWallKinds.OneWay || (wall.X, wall.Y, wall.Side) == (side.X, side.Y, side.Side));
		}
	}

	/// <summary>The one-way doors among <paramref name="sides"/> of level <paramref name="z"/>, each with the place it leads out of.</summary>
	public IReadOnlyList<MapSide> OneWays(IReadOnlySet<MapSide> sides, int z) =>
		sides.Count == 0 || Stored is not { } read || read.Level != z ? [] :
		[.. Preview(read).Walls.Where(wall => wall.Kind == MapWallKinds.OneWay).Select(wall => new MapSide(wall.X, wall.Y, wall.Side)).Where(wall => sides.Contains(Owner(wall)))];

	/// <summary>Makes <paramref name="sides"/>, which are selected on level <paramref name="z"/>, what <paramref name="brush"/> draws. A one-way door there keeps its direction.</summary>
	public bool ChangeSides(IReadOnlySet<MapSide> sides, int z, MapWallBrush brush, string reason)
	{
		var leads = OneWays(sides, z);
		return DrawSides(leads.Concat(sides.Except(leads.Select(Owner))), z, brush, reason);
	}

	/// <summary>Makes the one-way doors among <paramref name="sides"/> lead the other way.</summary>
	public bool TurnSides(IReadOnlySet<MapSide> sides, int z) =>
		DrawSides(OneWays(sides, z).Select(side => MapSides.Beyond(SpaceKind, side.X, side.Y, side.Side)).Select(side => new MapSide(side.X, side.Y, side.Side)),
			z, MapWallBrush.OneWay with { Sight = null }, "");

	private string SpaceKind => Map.Space?.Kind ?? MapSpaces.Square;

	private MapSide Owner(MapSide side)
	{
		var (x, y, owned) = MapSides.Owner(SpaceKind, side.X, side.Y, side.Side);
		return new(x, y, owned);
	}

	/// <summary>Whether <paramref name="cells"/> reach the side: what stands beyond the window read is not known.</summary>
	private bool Known(MapCellsDto cells, MapSide side)
	{
		var (beyondX, beyondY, _) = MapSides.Beyond(SpaceKind, side.X, side.Y, side.Side);
		return Within(side.X, side.Y) || Within(beyondX, beyondY);

		bool Within(int x, int y) => x >= cells.Left && x <= cells.Right && y >= cells.Bottom && y <= cells.Top;
	}

	private Dictionary<MapSide, MapWallDto> WallsBySide(MapCellsDto cells) =>
		cells.Walls.GroupBy(wall => Owner(new(wall.X, wall.Y, wall.Side))).ToDictionary(group => group.Key, group => group.First());

	/// <summary>
	/// <paramref name="changes"/> as the fewest straight runs of places with the same side set, along x or along y: a drag along
	/// a row of places is one command.
	/// </summary>
	private IEnumerable<((int X, int Y, string Text) Box, string Side)> Runs(IEnumerable<MapSideChange> changes, int z)
	{
		// A side set both ways is the same but for a one-way's, which leads out of the place it is drawn on.
		var sides = changes.Select(change => change.State == MapWallKinds.OneWay ? change.At : Owner(change.At)).Distinct();
		foreach (var group in sides.GroupBy(side => side.Side))
		{
			var (along, up) = (Row(group, side => (side.Y, side.X)), Row(group, side => (side.X, side.Y)));
			foreach (var run in along.Count <= up.Count ? along : up)
			{
				var (from, to) = (run[0], run[^1]);
				var text = run.Count == 1 ? Place(from.X, from.Y, z) : $"{Place(from.X, from.Y, z)}:{to.X},{to.Y}";
				yield return ((from.X, from.Y, text), group.Key);
			}
		}

		static List<List<MapSide>> Row(IEnumerable<MapSide> sides, Func<MapSide, (int Line, int Step)> along)
		{
			var runs = new List<List<MapSide>>();
			foreach (var side in sides.OrderBy(along))
			{
				var (line, step) = along(side);
				if (runs.Count > 0 && along(runs[^1][^1]) == (line, step - 1)) runs[^1].Add(side);
				else runs.Add([side]);
			}
			return runs;
		}
	}

	/// <summary>
	/// <paramref name="cells"/> with the sides of their places as the plan leaves them, each change over the ones before it. What a side
	/// put back as it ordinarily is will have there is not known, so it keeps what it has on show.
	/// </summary>
	private MapCellsDto PlannedSides(MapCellsDto cells)
	{
		var planned = _changes.Where(change => change.Reality == Reality).SelectMany(change => change.Sides).Where(side => side.Z == cells.Level).ToList();
		if (planned.Count == 0) return cells;
		var walls = WallsBySide(cells);
		var panes = cells.Panes.ToDictionary(pane => new MapSide(pane.X, pane.Y, pane.Side));
		foreach (var (at, _, state, reason, sight) in planned)
		{
			var owner = Owner(at);
			if (state == "open") walls.Remove(owner);
			else if (state is not (null or OrdinarySide)) walls[owner] = new(at.X, at.Y, at.Side, state, reason);
			if (sight is { Length: 0 }) panes.Remove(owner);
			else if (sight is not null) panes[owner] = new(owner.X, owner.Y, owner.Side, sight);
		}
		return cells with { Walls = [.. walls.Values], Panes = [.. panes.Values] };
	}

	/// <summary>
	/// On a graph map, makes the way <paramref name="names"/> out of place (x, y, z) to (toX, toY, toZ), and the way back
	/// named <paramref name="back"/> unless that is empty.
	/// </summary>
	public void Link(int x, int y, int z, int toX, int toY, int toZ, string names, string back)
	{
		var (given, returning) = (Names(names), Names(back));
		var way = new MapWayChange(x, y, z, Way(given), given, toX, toY, toZ);
		Upsert(LinkChange(Spot(Scoped($"link:{Place(x, y, z)}/{way.Way}")), way, NullIfEmpty(returning)));
	}

	/// <summary>
	/// On a graph map, removes the way <paramref name="way"/> out of place (x, y, z); the way back stays. Taken away for one
	/// reality, an ordinary way of that name shows there again.
	/// </summary>
	public void Unlink(int x, int y, int z, string way)
	{
		var id = Map.Map.Id;
		var at = Place(x, y, z);
		// A way that only the plan makes is gone once the plan does not make it.
		if (Unplan(x, y, z, way) && Settled && Stored is { } read && read.Level == z && !read.Links.Any(link => (link.X, link.Y, link.Way) == (x, y, way))) return;
		var to = $"{at},{way},to";
		var (check, expected) = Reality is null ? ($"worldway({Land},{to})", "") : ($"comp(worldway({Land},{to}),worldway({id},{to}))", "0");
		Last(new(Spot(Scoped($"unlink:{at}/{way}")), MapChangeKind.Unlink, id, $"{at}/{way}",
			[new($"@world/link {Land}/{at}/{way}", check, expected)])
		{ Reality = Reality, Ways = [new(x, y, z, way, null, 0, 0, 0)] });
	}

	/// <summary>A way's names as <c>@world/link</c> takes them: trimmed, <c>;</c> between them.</summary>
	private static string Names(string names) =>
		string.Join(";", names.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

	/// <summary>The name a place knows a way by: its first, in lower case, each run of spaces one <c>_</c>.</summary>
	private static string Way(string names) =>
		string.Join("_", names.Split(';')[0].ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

	/// <summary>Names place (x, y, z); empty leaves it with none, whatever it is called in the other realities.</summary>
	public void NamePlace(int x, int y, int z, string name)
	{
		var id = Map.Map.Id;
		var at = Place(x, y, z);
		var key = Spot(Scoped($"place-name:{at}"));
		if (Settled && StoredAt(x, y, z) is { } stored && (stored.Name ?? "") == name.Trim())
		{
			_changes.RemoveAll(change => change.Key == key);
			return;
		}

		Upsert(new(key, MapChangeKind.NamePlace, id, at,
			[new($"@world/place {Land}/{at}={Literal(Cleared(name.Trim()))}", $"worldcell({Land},{x},{y},{z},name)", name.Trim())])
		{ Other = name.Trim(), Reality = Reality });
	}

	/// <summary>Calls place (x, y, z) in <see cref="Reality"/> what it is ordinarily called.</summary>
	public void ResetPlaceName(int x, int y, int z)
	{
		var at = Place(x, y, z);
		Upsert(new(Spot(Scoped($"place-name:{at}")), MapChangeKind.NamePlace, Map.Map.Id, at,
			[Painted($"@world/place {Land}/{at}=", $"{x},{y},{z},name", "")])
		{ Reality = Reality });
	}

	/// <summary>Hides place (x, y, z) from whoever may not examine the map, or shows it again.</summary>
	public void HidePlace(int x, int y, int z, bool hidden)
	{
		var id = Map.Map.Id;
		var at = Place(x, y, z);
		// Shown in one reality alone, a place that is hidden in the others must say so.
		var value = hidden ? "true" : Reality is null ? "null" : "false";
		Upsert(new(Spot(Scoped($"place-hidden:{at}")), MapChangeKind.HidePlace, id, at,
			[new($"@world/data/merge {Land}/{at}={{\"render\":{{\"hidden\":{value}}}}}",
				$"t(strmatch(worldcell({Land},{x},{y},{z},data),*\"hidden\":true*))", hidden ? "1" : "0")])
		{ Other = hidden ? "1" : "", Reality = Reality });
	}

	private const string ItemKey = "item:";

	private readonly Dictionary<(string? Reality, int X, int Y, int Z), MapItemSpot> _items = new();

	/// <summary>The places as the map holds them, where the page has read them: putting back what one of them has is no change.</summary>
	public MapCellsDto? Stored { get; set; }

	private MapCellDto? StoredAt(int x, int y, int z) => Stored is { } read && read.Level == z ? read.Cells.FirstOrDefault(cell => cell.X == x && cell.Y == y) : null;

	/// <summary>
	/// Stands picture <paramref name="tile"/>, of any tile set or the map's own (<see cref="TilePictureName"/>), on place
	/// (x, y, z), <paramref name="size"/> times as large as on maps of its own set; null takes away what stands there.
	/// </summary>
	public void SetItem(int x, int y, int z, string? tile, double size = 1)
	{
		var id = Map.Map.Id;
		var at = Place(x, y, z);
		var spot = new MapItemSpot(x, y, tile, Math.Clamp(Math.Round(size, 2), MapItemSpot.LeastSize, MapItemSpot.MostSize));
		if (StoredAt(x, y, z) is { } stored && stored.Tile == tile && (tile is null || (stored.TileSize ?? 1) == spot.Size))
		{
			_changes.RemoveAll(change => change.Key == Scoped($"{ItemKey}{at}"));
			return;
		}

		_items[(Reality, x, y, z)] = spot;
		// In one reality a null leaves the ordinary picture and its size to show, so taking either away is written out.
		var given = tile is null ? Reality is null ? "null" : "\"\"" : $"\"{tile}\"";
		var scale = tile is null || (spot.Size == 1 && Reality is null) ? "null" : Num(spot.Size);
		Upsert(new(Scoped($"{ItemKey}{at}"), MapChangeKind.Item, id, at,
			[new($"@world/data/merge {Land}/{at}={{\"render\":{{\"tile\":{given},\"tile_size\":{scale}}}}}",
				tile is null
					? Reality is null ? $"t(strmatch(worldcell({Land},{x},{y},{z},data),*\"tile\":*))" : $"not(strmatch(worldcell({Land},{x},{y},{z},data),*\"tile\":\"\"*))"
					: $"t(strmatch(worldcell({Land},{x},{y},{z},data),*\"tile\":\"{tile}\"*))", tile is null ? "0" : "1")])
		{ Other = tile ?? "", Reality = Reality });
	}

	private const string UnderKey = "under:";

	private readonly Dictionary<(string? Reality, int X, int Y, int Z), MapItemSpot> _unders = new();

	/// <summary>
	/// Puts a terrain type or ground under the road, bridge or picture on <paramref name="place"/> of level <paramref name="z"/>;
	/// empty gives it that of the land around it.
	/// </summary>
	public void PlaceGround(MapCellDto place, int z, string ground)
	{
		var id = Map.Map.Id;
		var (x, y) = (place.X, place.Y);
		var at = Place(x, y, z);
		var stored = StoredAt(x, y, z);
		if (stored is not null && (stored.Ground ?? "") == ground)
		{
			_changes.RemoveAll(change => change.Key == Scoped($"{UnderKey}{at}"));
			return;
		}

		_unders[(Reality, x, y, z)] = new(x, y, (stored ?? place).Tile, (stored ?? place).TileSize ?? 1) { Under = ground };
		// In one reality a null leaves the ordinary ground to show, so taking it away is written out.
		var given = ground.Length > 0 ? $"\"{ground}\"" : Reality is null ? "null" : "\"\"";
		Upsert(new(Scoped($"{UnderKey}{at}"), MapChangeKind.PlaceGround, id, at,
			[new($"@world/data/merge {Land}/{at}={{\"render\":{{\"ground\":{given}}}}}",
				ground.Length > 0 || Reality is not null
					? $"t(strmatch(worldcell({Land},{x},{y},{z},data),*\"ground\":\"{ground}\"*))"
					: $"t(strmatch(worldcell({Land},{x},{y},{z},data),*\"ground\":*))", ground.Length > 0 || Reality is not null ? "1" : "0")])
		{ Other = ground, Reality = Reality });
	}

	private const string HeightKey = "height:";

	private readonly Dictionary<(string? Reality, int X, int Y, int Z), MapItemSpot> _raised = new();

	/// <summary>Gives <paramref name="place"/> of level <paramref name="z"/> a height of its own; null leaves it as high as its terrain type.</summary>
	public void PlaceHeight(MapCellDto place, int z, int? height)
	{
		var id = Map.Map.Id;
		var (x, y) = (place.X, place.Y);
		var at = Place(x, y, z);
		var stored = StoredAt(x, y, z);
		if (stored is not null && stored.Height == height)
		{
			_changes.RemoveAll(change => change.Key == Scoped($"{HeightKey}{at}"));
			return;
		}

		var written = HeightText(height);
		_raised[(Reality, x, y, z)] = new(x, y, (stored ?? place).Tile, (stored ?? place).TileSize ?? 1) { Height = written };
		// In one reality a null leaves the ordinary height to count, so taking it away is written out.
		var given = height is null ? Reality is null ? "null" : "\"\"" : written;
		Upsert(new(Scoped($"{HeightKey}{at}"), MapChangeKind.PlaceHeight, id, at,
			[new($"@world/data/merge {Land}/{at}={{\"render\":{{\"height\":{given}}}}}",
				height is not null ? $"json_query(worldcell({Land},{x},{y},{z},data),get,render,height)"
					: $"isnum(json_query(worldcell({Land},{x},{y},{z},data),get,render,height))", height is not null ? written : "0")])
		{ Other = written, Reality = Reality });
	}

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

	/// <summary>What the plan leaves standing on the places of level <paramref name="z"/> that it changes, the ground it puts under them, and their heights.</summary>
	public IReadOnlyList<MapItemSpot> Items(int z)
	{
		var spots = Planned(_items, ItemKey).ToDictionary(spot => (spot.X, spot.Y));
		foreach (var under in Planned(_unders, UnderKey))
			spots[(under.X, under.Y)] = spots.TryGetValue((under.X, under.Y), out var item) ? item with { Under = under.Under } : under;
		foreach (var raised in Planned(_raised, HeightKey))
			spots[(raised.X, raised.Y)] = spots.TryGetValue((raised.X, raised.Y), out var item) ? item with { Height = raised.Height } : raised;
		return [.. spots.Values];

		IEnumerable<MapItemSpot> Planned(Dictionary<(string? Reality, int X, int Y, int Z), MapItemSpot> given, string key) =>
			given.Where(spot => spot.Key.Reality == Reality && spot.Key.Z == z && Changed($"{key}{Place(spot.Key.X, spot.Key.Y, z)}") is not null).Select(spot => spot.Value);
	}

	/// <summary><paramref name="cells"/> with the terrain, items and names the plan puts on them, and what it does to movement and sight at their sides.</summary>
	public MapCellsDto Preview(MapCellsDto cells)
	{
		if (_shownCells is { } shown && ReferenceEquals(shown.Of, cells) && AsPlanned(shown.Plan)) return shown.Cells;
		var planned = Planned(cells);
		_shownCells = (cells, Planning(), planned);
		return planned;
	}

	/// <summary>
	/// The places, the map and the land not seen as last worked out, and the plan each was worked out for. The page asks for them each time it
	/// draws, and working them out goes through every place and room.
	/// </summary>
	private (MapCellsDto Of, (MapDto Map, MapChange[] Changes) Plan, MapCellsDto Cells)? _shownCells;
	private ((MapDto Map, MapChange[] Changes) Plan, MapDto Map)? _shownMap;
	private ((MapCellsDto Cells, string Character, MapMarksDto Own, MapMarksDto Common) Of, (MapDto Map, MapChange[] Changes) Plan, MapExploredDto Unseen)? _shownUnseen;

	private (MapDto Map, MapChange[] Changes) Planning() => (Map, [.. _changes]);

	/// <summary>Whether the plan is still as it was in <paramref name="then"/>. A change is never altered, only put in place of another.</summary>
	private bool AsPlanned((MapDto Map, MapChange[] Changes) then) => ReferenceEquals(then.Map, Map) && then.Changes.Length == _changes.Count
		&& !then.Changes.Where((change, at) => !ReferenceEquals(change, _changes[at])).Any();

	private MapCellsDto Planned(MapCellsDto cells)
	{
		if (SpaceKind == MapSpaces.Graph) return PlannedPlaces(cells);
		cells = PlannedSides(Ground(cells).Over(cells));
		var items = Items(cells.Level).ToDictionary(item => (item.X, item.Y));
		var names = _changes.Where(change => change is { Kind: MapChangeKind.NamePlace, Other: not null } && change.Reality == Reality).ToDictionary(change => change.Name, change => change.Other!, StringComparer.Ordinal);
		if (items.Count == 0 && names.Count == 0) return cells;
		return cells with { Cells = [.. cells.Cells.Select(Shown)] };

		MapCellDto Shown(MapCellDto cell)
		{
			if (items.TryGetValue((cell.X, cell.Y), out var item)) cell = cell with { Tile = item.Tile, TileSize = item.Tile is null || item.Size == 1 ? null : item.Size, Ground = item.Under is null ? cell.Ground : NullIfEmpty(item.Under), Height = item.Height is null ? cell.Height : HeightOf(item.Height) };
			return names.TryGetValue(Place(cell.X, cell.Y, cells.Level), out var name) ? cell with { Name = NullIfEmpty(name) } : cell;
		}
	}

	/// <summary>Places <paramref name="room"/> on place (x, y, z) to stay; empty takes the placed room off it.</summary>
	public void PlaceRoom(int x, int y, int z, string room)
	{
		var id = Map.Map.Id;
		var at = Place(x, y, z);
		Upsert(new(Spot($"place-room:{at}"), MapChangeKind.PlaceRoom, id, at,
			[new($"@world/room {id}/{at}={room.Trim()}", $"num(worldcell({id},{x},{y},{z},room))", room.Trim().Length > 0 ? room.Trim().Split(':')[0] : "#-1")])
		{ Other = room.Trim() });
	}

	private static string Place(int x, int y, int z) => $"{x},{y},{z}";

	/// <summary>How many objects the plan makes, each counted against the builder's quota: a room per dig, an exit per way.</summary>
	public int Builds =>
		_dugExits.Values.Sum(exit => exit.From is null ? 1 : exit.Back is null ? 2 : 3) + _joins.Values.Sum(join => join.Back is null ? 1 : 2);

	/// <summary>Zones <paramref name="room"/> to this map.</summary>
	public void Add(MapRoomDto room)
	{
		_changes.RemoveAll(change => change.Key == $"remove:{room.Id}");
		Upsert(new($"add:{room.Id}", MapChangeKind.Add, room.Id, room.Name,
			[new($"@chzone {room.Id}={Map.Map.Id}", $"zone({room.Id})", Map.Map.Id)]));
		_added[room.Id] = room;
	}

	/// <summary>
	/// Takes <paramref name="room"/> off this map, or drops it from the plan when the plan digs or adds it. The rooms dug from a room that is
	/// dropped stay where they are drawn, and lose the exits that joined them to it.
	/// </summary>
	public void Remove(string room)
	{
		if (_dug.ContainsKey(room))
		{
			var next = _dugExits.Where(exit => exit.Value.From == room).Select(exit => exit.Key).ToList();
			var drawn = next.Count > 0 ? new MapLayout(Preview()) : null;
			_dug.Remove(room);
			_dugExits.Remove(room);
			_dugDescriptions.Remove(room);
			// A way to or from it would have nowhere to go.
			foreach (var (key, _) in _joins.Where(join => join.Value.From == room || join.Value.To == room).ToList())
			{
				_joins.Remove(key);
				_changes.RemoveAll(change => change.Key == key);
			}
			_changes.RemoveAll(change => change.Room == room);
			foreach (var key in next)
			{
				_dugExits[key] = (null, "", null, null);
				if (drawn!.Rooms.TryGetValue(key, out var stays) && stays.Placed && drawn.Spot(stays) is var (x, y, z)) Place(key, x, y, z);
				else Upsert(DigChange(key));
			}
			return;
		}
		_changes.RemoveAll(change => change.Room == room);
		if (_added.Remove(room)) return;
		_changes.Add(new($"remove:{room}", MapChangeKind.Remove, room, Name(room),
			[new($"@chzone {room}=none", $"zone({room})", "#-1")]));
	}

	/// <summary>
	/// Digs a room called <paramref name="name"/> at (x, y, z), with an exit <paramref name="exitTo"/> to it from
	/// <paramref name="from"/> and, when given, <paramref name="exitBack"/> back. With no <paramref name="from"/>, the
	/// first room of an empty map, it is dug with no exit. With <paramref name="byExits"/>, no place is stored for it: the
	/// exits of a compass map put it there. A tile set draws the exits as the kind of street <paramref name="street"/>, as with
	/// <see cref="Join"/>. Returns the key the new room has in the plan.
	/// </summary>
	public string Dig(string name, double x, double y, int z, string? from, string exitTo, string? exitBack, bool byExits = false, string? street = null)
	{
		var key = $"new:{++_next}";
		_dug[key] = new(key, name, byExits ? null : IsGraph ? [x, y] : [x, y, z], null) { Editable = true };
		_dugExits[key] = from is null
			? (null, "", null, null)
			: (from, exitTo, string.IsNullOrWhiteSpace(exitBack) ? null : exitBack.Trim(), street);
		Upsert(DigChange(key));
		return key;
	}

	/// <summary>
	/// Drops the change <paramref name="key"/>, and the later changes that only make sense with it: with a dig those to its room, and on a graph map
	/// those to places it adds or moves and to ways it makes.
	/// </summary>
	public void Drop(string key)
	{
		if (_changes.FirstOrDefault(change => change.Key == key) is not { } change) return;
		if (change.Kind == MapChangeKind.Dig)
		{
			Remove(change.Room);
			return;
		}
		var at = _changes.IndexOf(change);
		_changes.RemoveAt(at);
		DropFollowing(change, at);
		if (change.Kind == MapChangeKind.Join) _joins.Remove(change.Key);
		if (change.Kind == MapChangeKind.Add) _added.Remove(change.Room);
	}

	/// <summary>The map as it will be once every change has run: rooms moved, sized, added, dug or gone.</summary>
	public MapDto Preview()
	{
		if (_shownMap is { } shown && AsPlanned(shown.Plan)) return shown.Map;
		var planned = PlannedMap();
		_shownMap = (Planning(), planned);
		return planned;
	}

	private MapDto PlannedMap()
	{
		var removed = _changes.Where(change => change.Kind == MapChangeKind.Remove).Select(change => change.Room).ToHashSet();
		var rooms = Map.Rooms.Concat(_added.Values).Where(room => !removed.Contains(room.Id)).Select(Planned)
			.Concat(_dug.Values.Select(room => room with { Environment = room.Environment?.ToLowerInvariant(), Landmark = room.Landmark?.ToLowerInvariant() })).ToList();
		var gone = _changes.Where(change => change.Kind == MapChangeKind.RemoveExit).Select(change => change.Room).ToHashSet();
		var renamed = _changes.Where(change => change.Kind == MapChangeKind.RenameExit)
			.ToDictionary(change => change.Room, change => change.Steps[0].Command[(change.Steps[0].Command.IndexOf('=') + 1)..]);
		var streets = _changes.Where(change => change.Kind == MapChangeKind.ExitStreet).ToDictionary(change => change.Room, change => change.Other!);
		var exits = Map.Exits.Where(exit => !removed.Contains(exit.Source) && !gone.Contains(exit.Id))
			.Select(exit => renamed.TryGetValue(exit.Id, out var names) ? exit with { Name = First(names), Aliases = Rest(names) } : exit)
			.Select(exit => streets.TryGetValue(exit.Id, out var street) ? exit with { Environment = NullIfEmpty(street) } : exit)
			.ToList();
		foreach (var (key, (from, to, back, street)) in _dugExits)
		{
			if (from is null) continue;
			exits.Add(new($"{key}:to", First(to), Rest(to), from, key, null) { Environment = street });
			if (back is not null) exits.Add(new($"{key}:back", First(back), Rest(back), key, from, null));
		}
		foreach (var (key, (from, to, names, back, street)) in _joins)
		{
			exits.Add(new($"{key}:to", First(names), Rest(names), from, to, null) { DestinationName = Name(to), Environment = street });
			if (back is not null) exits.Add(new($"{key}:back", First(back), Rest(back), to, from, null));
		}
		var levels = new Dictionary<int, string>(Map.LevelNames);
		foreach (var change in _changes.Where(change => change.Kind == MapChangeKind.NameLevel && change.Reality == Reality))
		{
			var level = int.Parse(change.Room, CultureInfo.InvariantCulture);
			if (change.Name.Length == 0) levels.Remove(level);
			else levels[level] = change.Name;
		}
		return Map with
		{
			Map = Map.Map with
			{
				Name = Changed("map:name") is { } renaming ? Value(renaming) : Map.Map.Name,
				Parent = Changed("map:parent") is { } moving ? (Value(moving) == "#-1" ? null : Value(moving)) : Map.Map.Parent,
			},
			Rooms = rooms,
			Regions = [.. Map.Regions.Select(Planned)],
			Exits = exits,
			LevelNames = levels,
			Backdrop = Changed("map:backdrop") is { } backdrop ? NullIfEmpty(Own(Value(backdrop))) : Map.Backdrop,
			Size = Changed("map:size") is { } size
				? [double.Parse(Value(size), CultureInfo.InvariantCulture), double.Parse(Value(size, 1), CultureInfo.InvariantCulture)]
				: Map.Size,
			Level = Changed("map:level") is { } opening
				? int.TryParse(Value(opening), CultureInfo.InvariantCulture, out var number) ? number : null
				: Map.Level,
			Legend = PlannedLegend(),
			Tiles = PlannedTiles(),
			Spacing = Changed("map:spacing") is { } spacing ? int.TryParse(Own(Value(spacing)), CultureInfo.InvariantCulture, out var apart) ? apart : TileRoomsSpec.Spacing : Map.Spacing,
			Streets = PlannedStreets(),
			Sight = Map.Sight is { } sight
				? new(Changed("map:sight:wall") is { } wall ? NullIfEmpty(Own(Value(wall))) : sight.Wall,
					Changed("map:sight:lock") is { } locked ? NullIfEmpty(Own(Value(locked))) : sight.Lock)
				{ Explore = Changed("map:explore") is { } explore ? MapSight.Explore(Own(Value(explore))) : sight.Explore }
				: null,
			Space = PlannedSpace(),
		};
	}

	/// <summary>
	/// What the builder should look at before applying: a room on the map, planned or not, that no exit leads into.
	/// Only rooms they may change are named, so a map they share does not nag them about rooms of others; a room standing on
	/// a place is reached by the map's own ways.
	/// </summary>
	public IReadOnlyList<MapRoomDto> NoWayIn()
	{
		var preview = Preview();
		// Rooms dug side by side lead to each other, and are still cut off when none of them is joined to a room that is there already.
		var ways = preview.Exits.Where(exit => exit.Destination is not null).ToLookup(exit => exit.Source, exit => exit.Destination!);
		var known = preview.Rooms.Select(room => room.Id).Where(id => !_dug.ContainsKey(id)).ToList();
		if (known.Count == 0) known = [.. preview.Rooms.Take(1).Select(room => room.Id)];
		var joined = known.ToHashSet();
		for (var at = 0; at < known.Count; at++) known.AddRange(ways[known[at]].Where(joined.Add));
		var reached = preview.Exits.Where(exit => exit.Destination is not null && exit.Destination != exit.Source)
			.Select(exit => exit.Destination!).ToHashSet();
		return [.. preview.Rooms.Where(room => room is { Editable: true, OnPlace: false, EnteredFromOutside: false } && room.Id != Map.Here && (!reached.Contains(room.Id) || _dug.ContainsKey(room.Id) && !joined.Contains(room.Id)))];
	}

	/// <summary>
	/// The exits of <paramref name="map"/> that lead to another room on it with no way back a player would look for: no
	/// exit back at all, or, for an exit named for a direction (<c>East</c>), none named for the opposite one (<c>West</c>).
	/// </summary>
	public static IReadOnlyList<MissingWayBack> OneWay(MapDto map)
	{
		// A truncated map may leave the way back out; it is not known to be missing.
		if (map.Truncated) return [];
		var rooms = map.Rooms.Select(room => room.Id).ToHashSet();
		var ways = map.Exits.ToLookup(exit => (exit.Source, exit.Destination));
		var missing = new List<MissingWayBack>();
		foreach (var exit in map.Exits.Where(exit => exit.Destination is { } to && to != exit.Source && rooms.Contains(to)))
		{
			var backs = ways[(exit.Destination!, exit.Source)];
			if (!backs.Any()) missing.Add(new(exit, null));
			else if (CompassPlaces.Direction(exit) is (var x, var y, var z) && !backs.Any(back => Names(back).Any(name => CompassPlaces.Direction(back with { Name = name, Aliases = [] }) == (-x, -y, -z))))
				missing.Add(new(exit, First(WayBackNames(exit))));
		}
		return missing;
	}

	private static IEnumerable<string> Names(MapExitDto exit) => [exit.Name, .. exit.Aliases];

	/// <summary>
	/// The names the way back through <paramref name="exit"/> takes: the opposite direction, <c>West;w</c> for
	/// <c>East</c>, when one of its names is a compass direction; empty when none is.
	/// </summary>
	public static string WayBackNames(MapExitDto exit) =>
		CompassPlaces.Direction(exit) is (var dx, var dy, var dz) && DirectionNames(dx, dy, dz) is { Back: var back } ? back : "";

	/// <summary>
	/// The exit names a dig in direction (dx, dy, dz) gets: <c>East;e</c> there and <c>West;w</c> back. Null when the
	/// step is no compass direction.
	/// </summary>
	public static (string To, string Back)? DirectionNames(int dx, int dy, int dz) => (Math.Sign(dx), Math.Sign(dy), Math.Sign(dz)) switch
	{
		(0, 1, 0) => ("North;n", "South;s"),
		(0, -1, 0) => ("South;s", "North;n"),
		(1, 0, 0) => ("East;e", "West;w"),
		(-1, 0, 0) => ("West;w", "East;e"),
		(1, 1, 0) => ("Northeast;ne", "Southwest;sw"),
		(-1, -1, 0) => ("Southwest;sw", "Northeast;ne"),
		(-1, 1, 0) => ("Northwest;nw", "Southeast;se"),
		(1, -1, 0) => ("Southeast;se", "Northwest;nw"),
		(0, 0, 1) => ("Up;u", "Down;d"),
		(0, 0, -1) => ("Down;d", "Up;u"),
		_ => null,
	};

	/// <summary>
	/// Why <paramref name="names"/> cannot name an exit, or null when it can: it is empty, or one of its names is
	/// <c>in</c> or <c>i</c> (<c>i</c> is inventory), or holds a character the command line would split on.
	/// </summary>
	public static string? ExitNameProblem(string? names)
	{
		if (string.IsNullOrWhiteSpace(names)) return "empty";
		var parts = names.Split(';', StringSplitOptions.TrimEntries);
		if (parts.Any(part => part.Length == 0)) return "empty";
		if (parts.Any(part => part.Equals("in", StringComparison.OrdinalIgnoreCase) || part.Equals("i", StringComparison.OrdinalIgnoreCase))) return "in";
		return parts.Any(part => part.IndexOfAny([',', '=', '[', ']', '%', '\\']) >= 0) ? "character" : null;
	}

	/// <summary>
	/// Why <paramref name="name"/> cannot name a dug room, or null when it can: it is empty, or holds a character
	/// <c>@dig</c> would read as more than a name.
	/// </summary>
	public static string? RoomNameProblem(string? name)
	{
		if (string.IsNullOrWhiteSpace(name)) return "empty";
		return name.IndexOfAny(['=', '[', ']', '%', '\\']) >= 0 ? "character" : null;
	}

	/// <summary>Whether <paramref name="value"/> is a dbref or an objid (<c>#84:1793148715366</c>), as a dig's first step must give.</summary>
	public static bool IsDbref(string? value) => PortalCommandStep.IsDbref(value);

	/// <summary>
	/// Whether <paramref name="step"/> worked, by what its check read: a dbref where it expects one, an error where it
	/// expects <c>#-1</c> (no zone), and otherwise the value it expects, an objid read as its dbref.
	/// </summary>
	public static bool Worked(MapStep step, string? read) => step.Request.Worked(read);

	/// <summary>
	/// <paramref name="text"/> with each dug room it names by token (<c>{new:1}</c>) given as the objid in
	/// <paramref name="made"/>, once that room exists.
	/// </summary>
	public static string Resolve(string text, IReadOnlyDictionary<string, string> made) =>
		PortalCommandStep.Resolve(text, made);

	/// <summary>
	/// <paramref name="command"/> as the review shows it: the token of a new room is shown as the room's name in angle brackets, and a long command
	/// is cut short.
	/// </summary>
	public string Show(string command) =>
		TokenPattern().Replace(command.Length > MostShown ? $"{command[..MostShown]}…" : command, match => _dug.TryGetValue(match.Groups[1].Value, out var room) ? $"<{room.Name}>" : match.Value);

	/// <summary>The most characters of a command that the review shows. The command for a large area can have tens of thousands.</summary>
	private const int MostShown = 600;

	private static string Token(string key) => $"{{{key}}}";

	[GeneratedRegex(@"\{(new:\d+)\}")]
	private static partial Regex TokenPattern();

	private MapChange DigChange(string key)
	{
		var room = _dug[key];
		var (from, to, back, street) = _dugExits[key];
		var self = Token(key);
		var steps = new List<MapStep>
		{
			new($"@dig {room.Name}", "%>", null),
			new($"@chzone {self}={Map.Map.Id}", $"zone({self})", Map.Map.Id),
		};
		if (room.Position is { } position && IsGraph)
		{
			steps.Add(Set(self, "MAP`POS`X", Num(position[0])));
			steps.Add(Set(self, "MAP`POS`Y", Num(position[1])));
		}
		else if (room.Position is { } cell)
		{
			steps.Add(Set(self, "MAP`COORDS`X", Num(cell[0])));
			steps.Add(Set(self, "MAP`COORDS`Y", Num(cell[1])));
			if ((int)cell[2] is not 0) steps.Add(Set(self, "MAP`COORDS`Z", Num(cell[2])));
		}
		if (room.Size is [var width, var height, ..])
		{
			steps.Add(Set(self, "MAP`SIZE`W", Num(width)));
			steps.Add(Set(self, "MAP`SIZE`H", Num(height)));
		}
		if (room.Environment is { } type) steps.Add(Set(self, TypeAttribute, type));
		if (room.Landmark is { } landmark) steps.Add(Set(self, MapAttributes.Landmark, landmark));
		if (room.Streets is { } streets) steps.Add(Set(self, MapAttributes.Streets, streets));
		if (room.Tile is { } tile) steps.Add(Set(self, MapAttributes.Tile, tile));
		if (room.Sign is { } sign)
		{
			if (Words(sign) is { Length: > 0 } words) steps.Add(Set(self, MapAttributes.Mark, words));
			if (sign.Icon is { } icon) steps.Add(Set(self, $"{MapAttributes.Mark}`ICON", icon));
			if (sign.Tone is { } tone) steps.Add(Set(self, $"{MapAttributes.Mark}`TONE", tone));
		}
		if (from is not null)
		{
			var source = _dug.ContainsKey(from) ? Token(from) : from;
			// @open gives the exit it made even when linking it, or opening the way back, failed: ask for both.
			var linked = $"strmatch(num(loc(%>)),num({self}))";
			var check = string.IsNullOrEmpty(back) ? linked : $"and({linked},strmatch(num(loc(lexits({self}))),num({source})))";
			steps.Add(new($"@open {to}={self},{back ?? ""},{source}", check, "1"));
			if (street is not null) steps.Add(StreetStep(source, street));
		}
		if (_dugDescriptions.TryGetValue(key, out var description)) steps.Add(Set(self, "DESCRIBE", description));
		return new(key, MapChangeKind.Dig, key, room.Name, steps);
	}

	/// <summary>
	/// A join's <c>@open</c>, checked as a dig's is: the exit it made leads to the room, and when there is a way back, the
	/// newest exit in that room leads back.
	/// </summary>
	private MapChange JoinChange(string key)
	{
		var (from, to, names, back, street) = _joins[key];
		var source = _dug.ContainsKey(from) ? Token(from) : from;
		var destination = _dug.ContainsKey(to) ? Token(to) : to;
		var linked = $"strmatch(num(loc(%>)),num({destination}))";
		var check = back is null ? linked : $"and({linked},strmatch(num(loc(first(lexits({destination})))),num({source})))";
		var steps = new List<MapStep> { new($"@open {names}={destination},{back ?? ""},{source}", check, "1") };
		if (street is not null) steps.Add(StreetStep(source, street));
		return new(key, MapChangeKind.Join, from, Name(from), steps)
		{
			Other = Name(to),
		};
	}

	/// <summary>Gives the exit just opened in <paramref name="source"/> its kind of street. It is the first in its room, and the way back is drawn as the same street.</summary>
	private static MapStep StreetStep(string source, string street) =>
		new($"&{TypeAttribute} [first(lexits({source}))]={street}", $"get(first(lexits({source}))/{TypeAttribute})", street);

	private void Redig(string key, MapRoomDto room)
	{
		_dug[key] = room;
		Upsert(DigChange(key));
	}

	/// <summary>Plans <paramref name="change"/> after every other, so that it counts over what was drawn on the same side before.</summary>
	private void Last(MapChange change)
	{
		_changes.RemoveAll(existing => existing.Key == change.Key);
		Upsert(change);
	}

	/// <summary>Adds <paramref name="change"/>, in place of an earlier one with its key, so a room moved twice moves once.</summary>
	private void Upsert(MapChange change)
	{
		// What is set again after it was reset stays set.
		if (change is { Kind: not MapChangeKind.ResetSetting, Reality: not null })
			_changes.RemoveAll(planned => planned.Kind == MapChangeKind.ResetSetting && planned.Reality == change.Reality
				&& change.Steps.Any(step => step.Check == planned.Steps[0].Check));
		var at = _changes.FindIndex(existing => existing.Key == change.Key);
		if (at >= 0) _changes[at] = change;
		else _changes.Add(change);
	}

	private MapRoomDto Planned(MapRoomDto room)
	{
		if (room is { OnPlace: true, Position: [var x, var y, ..] stands } && !Settled && Moved(((int)x, (int)y, stands.Length > 2 ? (int)stands[2] : 0)) is var at)
			room = room with { Position = [at.X, at.Y, at.Z] };
		foreach (var change in _changes.Where(change => change.Room == room.Id))
		{
			room = change.Kind switch
			{
				MapChangeKind.Rename => room with { Name = change.Steps[0].Expect! },
				MapChangeKind.Place => room with { Position = Values(change, IsGraph ? ["MAP`POS`X", "MAP`POS`Y"] : ["MAP`COORDS`X", "MAP`COORDS`Y", "MAP`COORDS`Z"]) },
				MapChangeKind.Unplace => room with { Position = null },
				MapChangeKind.RoomType => room with { Environment = NullIfEmpty(change.Other!.ToLowerInvariant()) },
				MapChangeKind.RoomLandmark => room with { Landmark = NullIfEmpty(change.Other!.ToLowerInvariant()) },
				MapChangeKind.RoomStreets => room with { Streets = NullIfEmpty(change.Other!) },
				MapChangeKind.RoomTile => room with { Tile = NullIfEmpty(change.Other!) },
				MapChangeKind.RoomSign => room with { Marks = [.. change.Sign is { } sign ? [sign] : Array.Empty<MapMarkDto>(), .. room.Marks.Where(mark => mark.Package is not null)] },
				MapChangeKind.Size => room with { Size = Values(change, ["MAP`SIZE`W", "MAP`SIZE`H"]) is [> 0, > 0, ..] size ? size : null },
				_ => room,
			};
		}
		return room;
	}

	/// <summary>The numbers <paramref name="change"/> sets, attribute by attribute: one it leaves out is 0, and with none, null.</summary>
	private static double[]? Values(MapChange change, string[] attributes)
	{
		var set = change.Steps.Select(step => step.Command).Where(command => command.StartsWith('&')).ToList();
		var values = attributes.Select(attribute => set.FirstOrDefault(command => command.StartsWith($"&{attribute} ", StringComparison.Ordinal)))
			.Select(command => command?[(command.IndexOf('=') + 1)..])
			.Select(value => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0)
			.ToArray();
		return set.All(command => command.EndsWith('=')) ? null : values;
	}

	/// <summary>The change <paramref name="key"/> names: the one for <see cref="Reality"/>, where each reality may have one.</summary>
	private MapChange? Changed(string key) =>
		_changes.FirstOrDefault(change => change.Key == (key is "map:name" or "map:parent" or "map:size" ? key : Scoped(key)));

	private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

	/// <summary>What step <paramref name="step"/> of <paramref name="change"/> sets.</summary>
	private static string Value(MapChange change, int step = 0) => change.Steps[step].Expect ?? "";

	/// <summary>
	/// The legend with each planned entry in place of the stored one. An entry with nothing set leaves the type to the
	/// maps this one is zoned to: their entry shows, and the type is left out when none names it.
	/// </summary>
	private IReadOnlyList<MapLegendDto> PlannedLegend()
	{
		var legend = Map.Legend.ToDictionary(entry => entry.Type.ToUpperInvariant(), StringComparer.Ordinal);
		foreach (var change in _changes.Where(change => change.Kind == MapChangeKind.Legend && change.Reality == Reality))
		{
			if (change.Legend is { } there)
			{
				legend[change.Name.ToUpperInvariant()] = there;
				continue;
			}
			var (label, tone, icon) = (Value(change), Value(change, 1), Value(change, 2));
			var type = change.Name.ToUpperInvariant();
			var own = legend.GetValueOrDefault(type) is { Inherited: false } stands ? stands : null;
			var tile = Field(change, "TILE") ?? own?.Tile ?? "";
			var sight = Field(change, MapSight.LegendSight) ?? own?.Sight ?? "";
			var height = Field(change, MapSight.LegendHeight) ?? HeightText(own?.Height);
			if (label.Length == 0 && tone.Length == 0 && icon.Length == 0 && tile.Length == 0 && sight.Length == 0 && height.Length == 0)
			{
				if (legend.GetValueOrDefault(type) is { } stored && (stored.Inherited ? stored : stored.Parent) is { } above) legend[type] = above;
				else legend.Remove(type);
			}
			else legend[type] = new MapLegendDto(legend.GetValueOrDefault(type)?.Type ?? change.Name.ToLowerInvariant(),
				label.Length > 0 ? label : change.Name, NullIfEmpty(tone.ToLowerInvariant()), NullIfEmpty(icon))
			{ Tile = NullIfEmpty(tile.ToLowerInvariant()), Sight = NullIfEmpty(sight), Height = HeightOf(height) };
		}
		return [.. legend.Values];

		// A field that was not offered has no step of its own.
		static string? Field(MapChange change, string field) =>
			change.Steps.FirstOrDefault(step => step.Check.EndsWith($"`{field})", StringComparison.Ordinal))?.Expect;
	}

	private MapRoomDto? Room(string id) =>
		Map.Rooms.FirstOrDefault(room => room.Id == id) ?? Map.Regions.FirstOrDefault(region => region.Id == id) ?? _added.GetValueOrDefault(id) ?? _dug.GetValueOrDefault(id);

	private string Name(string id) => Room(id)?.Name ?? _elsewhere.GetValueOrDefault(id) ?? id;

	private static MapStep Set(string room, string attribute, string value) =>
		new($"&{attribute} {room}={value}", $"get({room}/{attribute})", value);

	private static string First(string names) => names.Split(';', StringSplitOptions.TrimEntries)[0];

	private static IReadOnlyList<string> Rest(string names) => [.. names.Split(';', StringSplitOptions.TrimEntries).Skip(1)];

	private static string Num(double value) => (value == 0 ? 0 : value).ToString("0.##", CultureInfo.InvariantCulture);

	/// <summary>A description as one command line takes it: trimmed, each line break as <c>%r</c>.</summary>
	private static string Description(string text) =>
		string.Join("%r", text.Replace("\r\n", "\n").Replace('\r', '\n').Trim().Split('\n').Select(line => line.TrimEnd()));
}

/// <summary>
/// An exit with no way back a player would look for: none at all when <paramref name="Expected"/> is null, else none
/// named <paramref name="Expected"/>, the opposite of the exit's direction.
/// </summary>
public sealed record MissingWayBack(MapExitDto Exit, string? Expected);

/// <summary>The result of one change of an applied plan.</summary>
/// <param name="Error">The game's message when a step failed.</param>
public sealed record MapApplied(string Title, MapAppliedState State, string? Error)
{
	/// <summary>The commands that undo the painting; empty when it painted nothing.</summary>
	public IReadOnlyList<MapStep> Undo { get; init; } = [];
}

/// <summary>How applying a plan went.</summary>
/// <param name="Applied">The result of each change, in the order they run.</param>
/// <param name="Made">The objid of each room that was dug, by its key in the plan.</param>
/// <param name="Left">The keys of the changes that did not run, or not to their end, which stay planned.</param>
public sealed record MapRun(IReadOnlyList<MapApplied> Applied, IReadOnlyDictionary<string, string> Made, IReadOnlySet<string> Left);

public enum MapAppliedState
{
	Done,
	Failed,
	NotRun,
}

/// <summary>The attributes on a map object that say how the World map draws it.</summary>
public static class MapAttributes
{
	public const string Backdrop = "MAP`BACKDROP";
	public const string Size = "MAP`SIZE";
	public const string Width = "MAP`SIZE`W";
	public const string Height = "MAP`SIZE`H";
	public const string Level = "MAP`LEVEL";
	public const string Legend = "MAP`LEGEND";
	public const string Tiles = "MAP`TILES";

	/// <summary>The tile set of one level.</summary>
	public static string LevelTiles(int level) => string.Create(CultureInfo.InvariantCulture, $"{Level}`{level}`TILES");

	/// <summary>What a room is drawn as, on the room.</summary>
	public const string Tile = "MAP`TILE";

	/// <summary>What stands on a room's terrain, on the room.</summary>
	public const string Landmark = "MAP`LANDMARK";

	/// <summary>What a room offers, on the room.</summary>
	public const string Mark = "MAP`MARK";
	public const string Palette = "MAP`PALETTE";
	public const string Palettes = "MAP`PALETTE";
	public const string Effects = "MAP`EFFECT";
	public const string Pictures = "MAP`PICTURES";
	public const string Seed = "MAP`SEED";

	/// <summary>How many tiles apart rooms are, on the map.</summary>
	public const string Spacing = "MAP`SPACING";

	/// <summary>Whether streets and paths are straight or bend, on a room or on the map.</summary>
	public const string Streets = "MAP`STREETS";

	/// <summary>The settings the map's land was last made with (<see cref="LandRecipe"/>).</summary>
	public const string Land = "MAP`SEED`LAND";
}
