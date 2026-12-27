using SharpMUSH.Library.Maps;
using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Components.Map;

/// <summary>Undo and redo for the whole plan, and what is left of a plan that ran only in part.</summary>
public sealed partial class MapPlan
{
	/// <summary>The most steps that can be undone.</summary>
	private const int MostKept = 100;

	private sealed record State(MapChange[] Changes, KeyValuePair<string, MapRoomDto>[] Dug, KeyValuePair<string, (string? From, string To, string? Back, string? Street)>[] DugExits,
		KeyValuePair<string, MapRoomDto>[] Added, KeyValuePair<string, string>[] Descriptions, KeyValuePair<string, (string From, string To, string Names, string? Back, string? Street)>[] Joins,
		KeyValuePair<string, string>[] Elsewhere, KeyValuePair<(string? Reality, int X, int Y, int Z), MapItemSpot>[] Items,
		KeyValuePair<(string? Reality, int X, int Y, int Z), MapItemSpot>[] Unders, KeyValuePair<(string? Reality, int X, int Y, int Z), MapItemSpot>[] Raised, KeyValuePair<string, Paints>[] Paints);

	private readonly List<State> _undone = [];
	private readonly List<State> _before = [];
	private State _kept = new([], [], [], [], [], [], [], [], [], [], []);

	/// <summary>How many times the plan was put back or forward. A form that keeps what was typed starts again when it changes.</summary>
	public int Turns { get; private set; }

	public bool CanUndo => _before.Count > 0;

	public bool CanRedo => _undone.Count > 0;

	/// <summary>Keeps the plan as it is, as one step to undo. Nothing is kept when no change was made since the last time.</summary>
	public void Keep()
	{
		if (Same(_kept.Changes, _changes)) return;
		_before.Add(_kept);
		if (_before.Count > MostKept) _before.RemoveAt(0);
		_undone.Clear();
		_kept = Now();
	}

	/// <summary>Takes back the last step; false when there is none.</summary>
	public bool Undo()
	{
		Keep();
		return Turn(_before, _undone);
	}

	/// <summary>Makes the step taken back last again; false when there is none.</summary>
	public bool Redo()
	{
		Keep();
		return Turn(_undone, _before);
	}

	private bool Turn(List<State> from, List<State> to)
	{
		if (from.Count == 0) return false;
		to.Add(_kept);
		_kept = from[^1];
		from.RemoveAt(from.Count - 1);
		Restore(_kept);
		Turns++;
		return true;
	}

	private static bool Same(MapChange[] kept, List<MapChange> now) => kept.Length == now.Count && kept.Zip(now).All(pair => pair is var (a, b)
		&& (ReferenceEquals(a, b) || a.Key == b.Key && a.Steps.SequenceEqual(b.Steps)));

	private State Now() => new([.. _changes], [.. _dug], [.. _dugExits], [.. _added], [.. _dugDescriptions], [.. _joins], [.. _elsewhere], [.. _items], [.. _unders], [.. _raised], [.. _paints]);

	private void Restore(State state)
	{
		_changes.Clear();
		_changes.AddRange(state.Changes);
		Put(_dug, state.Dug);
		Put(_dugExits, state.DugExits);
		Put(_added, state.Added);
		Put(_dugDescriptions, state.Descriptions);
		Put(_joins, state.Joins);
		Put(_elsewhere, state.Elsewhere);
		Put(_items, state.Items);
		Put(_unders, state.Unders);
		Put(_raised, state.Raised);
		Put(_paints, state.Paints);

		static void Put<TKey, TValue>(Dictionary<TKey, TValue> into, KeyValuePair<TKey, TValue>[] from) where TKey : notnull
		{
			into.Clear();
			foreach (var (key, value) in from) into[key] = value;
		}
	}

	/// <summary>
	/// The changes that are left when the plan ran only in part, as a plan on <paramref name="map"/>, the map read again since. A room that was
	/// dug is that room from here on, and what its digging did not get to is planned for it.
	/// </summary>
	/// <param name="made">The objid of each room that was dug, by its key in this plan.</param>
	/// <param name="left">The keys of the changes that did not run, or not to their end.</param>
	public MapPlan Left(MapDto map, IReadOnlyDictionary<string, string> made, IReadOnlySet<string> left)
	{
		var plan = new MapPlan(map) { _next = _next };
		plan.Restore(Now());
		var begun = _dug.Keys.Where(key => left.Contains(key) && made.ContainsKey(key)).ToList();
		plan._changes.RemoveAll(change => !left.Contains(change.Key) || begun.Contains(change.Key));
		foreach (var key in _dug.Keys.Where(key => !left.Contains(key) || begun.Contains(key)))
		{
			plan._dug.Remove(key);
			plan._dugExits.Remove(key);
			plan._dugDescriptions.Remove(key);
		}
		foreach (var key in _joins.Keys.Where(key => !left.Contains(key))) plan._joins.Remove(key);
		foreach (var key in _added.Keys.Where(key => !left.Contains($"add:{key}"))) plan._added.Remove(key);
		foreach (var (key, exit) in plan._dugExits.ToList())
			if (exit.From is { } from) plan._dugExits[key] = exit with { From = Real(from) };
		foreach (var (key, (from, to, names, back, street)) in plan._joins.ToList())
		{
			plan._joins[key] = (Real(from), Real(to), names, back, street);
			// An exit that was opened, but not its way back, or that did not get its kind of street.
			if (New(Real(from), Real(to), names) is not { } opened) continue;
			if (back is not null && New(Real(to), Real(from), back) is null) plan._joins[key] = (Real(to), Real(from), back, null, null);
			else
			{
				plan._joins.Remove(key);
				plan._changes.RemoveAll(change => change.Key == key);
			}
			if (street is not null) plan.SetExitStreet(opened.Id, street);
		}
		for (var at = 0; at < plan._changes.Count; at++)
		{
			plan._changes[at] = plan._changes[at] switch
			{
				{ Kind: MapChangeKind.Dig, Key: var key } => plan.DigChange(key),
				{ Kind: MapChangeKind.Join, Key: var key } => plan.JoinChange(key),
				var other => other,
			};
		}
		var after = plan._changes.ToList();
		plan._changes.Clear();
		foreach (var key in begun) Finish(key, Real(key));
		plan._changes.AddRange(after);
		plan._kept = plan.Now();
		return plan;

		// Plans what the room that key became still lacks, going by the map as it is.
		void Finish(string key, string room)
		{
			var (dug, (from, to, back, street)) = (_dug[key], _dugExits[key]);
			var stored = map.Rooms.FirstOrDefault(there => there.Id == room);
			if (stored is null) plan.Add(new(room, dug.Name, null, null) { Editable = true });
			if (dug.Position is { } position && stored?.Position?.SequenceEqual(position) != true) plan.Place(room, position[0], position[1], IsGraph ? 0 : (int)position[2]);
			if (dug.Size is [var width, var height, ..] && stored?.Size?.SequenceEqual([width, height]) != true) plan.Size(room, width, height);
			if (dug.Environment is { } type) plan.SetRoomType(room, type);
			if (dug.Landmark is { } landmark) plan.SetRoomLandmark(room, landmark);
			if (dug.Streets is { } streets) plan.SetRoomStreets(room, streets);
			if (dug.Tile is { } tile) plan.SetRoomTile(room, tile);
			if (dug.Sign is { } sign) plan.SetRoomSign(room, Words(sign), sign.Icon ?? "", sign.Tone ?? "");
			if (from is not null)
			{
				var (source, ways) = (Real(from), map.Exits);
				if (ways.FirstOrDefault(exit => exit.Source == source && exit.Destination == room) is not { } opened) plan.Join(source, room, to, back, street: street);
				else
				{
					if (back is not null && !ways.Any(exit => exit.Source == room && exit.Destination == source)) plan.Join(room, source, back, null, street: street);
					if (street is not null) plan.SetExitStreet(opened.Id, street);
				}
			}
			if (_dugDescriptions.TryGetValue(key, out var description))
				plan.Upsert(new($"describe:{room}", MapChangeKind.Describe, room, dug.Name, [Set(room, "DESCRIBE", description)]));
		}

		// The exit that running the plan opened from one room to the other under these names.
		MapExitDto? New(string from, string to, string names) => map.Exits.FirstOrDefault(exit =>
			exit.Source == from && exit.Destination == to && exit.Name == First(names) && !Map.Exits.Any(old => old.Id == exit.Id));

		string Real(string room) => made.TryGetValue(room, out var id) ? id.Split(':')[0] : room;
	}
}
