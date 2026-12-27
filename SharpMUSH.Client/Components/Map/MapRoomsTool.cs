using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Client.Components.Map;

/// <summary>The rooms and exits a town or building added to the plan.</summary>
/// <param name="Rooms">The number of rooms.</param>
/// <param name="Exits">The number of exits.</param>
/// <param name="Alone">Whether the map has other rooms, but none of them is joined to these.</param>
public sealed record MadeCount(int Rooms, int Exits, bool Alone);

/// <summary>The state of the form that makes a town or a building on a map of rooms: the area, the settings, and the rooms it dug in the plan.</summary>
public sealed class MapRoomsTool() : MapAreaTool(new(MapSpaces.Square, -TownSide / 2, -TownSide / 2, TownSide, TownSide))
{
	/// <summary>The width and height of the area the form starts with for a town, and for a building.</summary>
	private const int TownSide = 9, BuildingSide = 5;

	private IReadOnlyList<string> _keys = [];

	/// <summary>What was made last, for the form to say while it is in the plan.</summary>
	public MadeCount? Made { get; private set; }

	/// <summary>The street names of the kind of town chosen last.</summary>
	private string _given = "";

	/// <summary>A kind of town was chosen before, by the form or by the builder, so that opening the form again keeps the settings.</summary>
	public bool Chosen => _given.Length > 0;

	public RoomRecipe Recipe { get; set; } = new(Next());

	/// <summary>The kind of town chosen last, one of <see cref="TownKinds"/>. Its settings may have been changed since.</summary>
	public string Town { get; private set; } = TownKinds.All[0].Id;

	/// <summary>The names of the streets, separated by commas, the first for the main street.</summary>
	public string Streets { get; set; } = "";

	/// <summary>What may stand in the middle of a square, the first that the tile set has a picture for.</summary>
	private static readonly string[] Centres = ["fountain", "statue", "well", "monument", "clock", "idol"];

	/// <summary>Uses the settings of a kind of town, and the seed there was.</summary>
	/// <param name="streets">The names its streets get, unless the builder has typed their own.</param>
	/// <param name="set">The tile set of the level; null for none.</param>
	public void Choose(TownKind town, string streets, TileMapSummaryDto? set)
	{
		Town = town.Id;
		if (Streets.Length == 0 || Streets == _given) Streets = _given = streets;
		Recipe = town.Set(Recipe) with { Centre = Centres.FirstOrDefault(centre => set?.Grounds.Any(ground => ground.Types.Contains(centre)) is true) ?? "" };
	}

	/// <summary>Opens the form. Unless something made is still in the plan, the area is beside the rooms of the level, to the east.</summary>
	public void Show(MapPlan plan, MapLayout drawn, int level)
	{
		Show();
		if (IsIn(plan)) return;
		var rooms = MapPlan.RoomsThere(drawn).Where(room => room.Key.Level == level).ToList();
		if (rooms.Count == 0) return;
		var joinable = rooms.Where(room => room.Value.Joinable).ToList();
		var edge = (joinable.Count > 0 ? joinable : rooms).MaxBy(room => (room.Key.X, room.Value.Street)).Key;
		Move(Area with { X = edge.X + 1, Y = edge.Y - Area.Height / 2 });
	}

	/// <summary>The area to outline on the map. It stays while another is being drawn over it.</summary>
	public override LandArea? Outline => Open ? Area : null;

	/// <summary>Changes between a town and a building. An area of the size the form starts with gets the other size, in the middle of its west side.</summary>
	public void Turn(string kind)
	{
		if (kind == Recipe.Kind) return;
		var (from, to) = kind == RoomKinds.Town ? (BuildingSide, TownSide) : (TownSide, BuildingSide);
		Recipe = Recipe with { Kind = kind };
		if (Area.Width == from && Area.Height == from) Move(Area with { Y = Area.Y + from / 2 - to / 2, Width = to, Height = to });
	}

	/// <summary>Keeps what was made last in the plan, and moves the area to where the next town or building fits, with another seed and the size the form starts with.</summary>
	public void StartNext(MapPlan plan, MapLayout drawn, int level)
	{
		Forget();
		Recipe = Recipe with { Seed = Next() };
		var side = Recipe.Kind == RoomKinds.Town ? TownSide : BuildingSide;
		Move(Area with { Width = side, Height = side });
		Show(plan, drawn, level);
	}

	/// <summary>Leaves what was made last in the plan as it is: what is made next does not replace it.</summary>
	private void Forget() => (_keys, Made) = ([], null);

	/// <summary>Whether any of the rooms made last are still in <paramref name="plan"/>, so that new settings replace them.</summary>
	public bool IsIn(MapPlan plan)
	{
		if (!_keys.Any(plan.Digs)) Forget();
		return _keys.Count > 0;
	}

	/// <summary>Removes the rooms made last from the plan.</summary>
	public void TakeOut(MapPlan plan)
	{
		// The last first: each room was dug from an earlier one.
		foreach (var key in _keys.Reverse().Where(plan.Digs)) plan.Remove(key);
		Forget();
	}

	/// <summary>Makes the town or building and adds it to the plan. Rooms made last that are still in the plan are replaced.</summary>
	/// <param name="name">Names a kind of room, given its part and type. Rooms of one kind are numbered when there are several.</param>
	/// <returns>What was added; null when there was no free cell for it.</returns>
	public MadeCount? Make(MapPlan plan, int level, Func<MadeRoom, string> name)
	{
		if (IsIn(plan)) TakeOut(plan);
		var drawn = new MapLayout(plan.Preview());
		// A compass map draws every room one cell large.
		var recipe = plan.Map.Map.Kind == MapKinds.Compass ? Recipe with { LargeRooms = false } : Recipe;
		var made = RoomMaker.Make(recipe, Area, level, MapPlan.RoomsThere(drawn));
		if (made.Rooms.Count == 0) return null;
		var before = plan.Builds;
		_keys = plan.DigMade(drawn, made, Names(made, name, drawn.Map.Rooms.Select(room => room.Name).ToList()));
		return Made = new(made.Rooms.Count, plan.Builds - before - made.Rooms.Count, drawn.Rooms.Values.Any(room => !room.Region) && made.Joins.Count == 0);
	}

	/// <summary>The names of the made rooms: a street's rooms all have the street's name, corridors and stairs have no numbers, and other rooms of one kind get numbers when there are several.</summary>
	private List<string> Names(MadeRooms made, Func<MadeRoom, string> name, IReadOnlyList<string> taken)
	{
		var streets = Streets.Split([',', '，', '、'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(street => MapPlan.RoomNameProblem(street) is null).ToList();
		var names = new string[made.Rooms.Count];
		foreach (var alike in made.Rooms.Index().GroupBy(room => Shared(room.Item)))
		{
			if (alike.Key is { } shared)
			{
				foreach (var (at, _) in alike) names[at] = shared;
				continue;
			}

			// Streets past the names given are one kind of room as well, numbered by street.
			foreach (var kind in alike.GroupBy(room => name(room.Item)))
			{
				var numbered = kind.GroupBy(room => room.Item.Part == MadeRoomPart.Street ? room.Item.Street : -1 - room.Index).ToList();
				foreach (var (rooms, called) in numbered.Zip(MapPlan.NewNames(kind.Key, numbered.Count, taken)))
					foreach (var (at, _) in rooms) names[at] = called;
			}
		}

		return [.. names];

		// The name a room has in common with all rooms of its street or kind.
		string? Shared(MadeRoom room) => room.Part switch
		{
			MadeRoomPart.Street when room.Street < streets.Count => streets[room.Street],
			MadeRoomPart.Corridor or MadeRoomPart.Stairs => name(room),
			_ => null,
		};
	}
}
