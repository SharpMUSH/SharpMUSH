using SharpMUSH.Client.Components.Map;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>
/// Compass maps whose exits do not fit together one cell at a time. A map is written as its ways, <c>Gate n Square</c>
/// for an exit north and the way back, or with <c>n&gt;</c> for the exit alone.
/// </summary>
public class CompassLayoutTests
{
	private static readonly Dictionary<string, string> Opposite = new()
	{
		["n"] = "s", ["s"] = "n", ["e"] = "w", ["w"] = "e", ["ne"] = "sw", ["sw"] = "ne", ["nw"] = "se", ["se"] = "nw", ["u"] = "d", ["d"] = "u",
	};

	private static MapDto Map(string ways, Dictionary<string, double[]>? stored = null, Dictionary<string, double[]>? sizes = null, string? here = null)
	{
		var names = new List<string>();
		var exits = new List<MapExitDto>();
		foreach (var way in ways.Split(',', StringSplitOptions.TrimEntries).Select(way => way.Split(' ')))
		{
			var (from, to, name) = (Id(way[0]), Id(way[2]), way[1].TrimEnd('>'));
			exits.Add(new($"#{1000 + exits.Count}", name, [], from, to, null));
			if (!way[1].EndsWith('>')) exits.Add(new($"#{1000 + exits.Count}", Opposite[name], [], to, from, null));
		}
		var rooms = names.Select((name, at) => new MapRoomDto($"#{at + 1}", name, stored?.GetValueOrDefault(name), sizes?.GetValueOrDefault(name))).ToList();
		return new(new("#900", "Town", MapKinds.Compass, null), null, rooms, exits, here is null ? null : Id(here), false);

		string Id(string name)
		{
			if (!names.Contains(name)) names.Add(name);
			return $"#{names.IndexOf(name) + 1}";
		}
	}

	private static Dictionary<string, (double X, double Y, int Z)> Cells(MapLayout layout) =>
		layout.Rooms.Values.ToDictionary(room => room.Room.Name, layout.Spot);

	private static bool Overlap(MapPlacement a, MapPlacement b) => a.Level == b.Level
		&& a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

	private static async Task NoRoomIsOnAnother(MapLayout layout)
	{
		var rooms = layout.Rooms.Values.ToList();
		var pairs = rooms.SelectMany((a, at) => rooms.Skip(at + 1).Where(b => Overlap(a, b)).Select(b => $"{a.Room.Name}/{b.Room.Name}"));
		await Assert.That(pairs).IsEmpty();
	}

	[Test]
	[Arguments("Gate n Square, Square e Market, Market s Mill, Mill w Alley, Alley w Yard, Yard n Forge, Alley s Dock, Dock e Pier")]
	[Arguments("Inn e Baker, Baker e Smith, Smith e Bank, Bank s Court, Court s Jail, Jail w Church, Church n Park, Park n Inn")]
	[Arguments("South n Middle, Middle n North, Middle e Hall, Hall n Stairs, Hall e Parlour, Stairs e Study, North e Shop, Shop e Cafe, South e Stable")]
	public async Task RoomsThatWouldMeetAreKeptApartAndEveryExitLeadsItsWay(string ways)
	{
		var layout = new MapLayout(Map(ways));

		await NoRoomIsOnAnother(layout);
		await Assert.That(layout.Map.Exits.Where(layout.Strays)).IsEmpty();
		foreach (var exit in layout.Map.Exits)
		{
			var (from, to) = (layout.Spot(layout.Rooms[exit.Source]), layout.Spot(layout.Rooms[exit.Destination!]));
			var step = CompassPlaces.Direction(exit);
			await Assert.That(step).IsEqualTo((Math.Sign(to.X - from.X), Math.Sign(to.Y - from.Y), Math.Sign(to.Z - from.Z)));
		}
	}

	[Test]
	public async Task RoomsThatFitOneCellApartStayThere()
	{
		var cells = Cells(new MapLayout(Map("Gate n Square, Square e Market, Square w Inn, Market s Mill, Mill w Gate, Gate d Cellar")));

		await Assert.That(cells["Square"]).IsEqualTo((0, 1, 0));
		await Assert.That(cells["Market"]).IsEqualTo((1, 1, 0));
		await Assert.That(cells["Inn"]).IsEqualTo((-1, 1, 0));
		await Assert.That(cells["Mill"]).IsEqualTo((1, 0, 0));
		await Assert.That(cells["Cellar"]).IsEqualTo((0, 0, -1));
	}

	[Test]
	public async Task TheMapIsTheSameWhereverTheReaderStands()
	{
		const string ways = "Gate n Square, Square e Market, Market s Mill, Mill w Alley, Alley w Yard, Yard n Forge, Shed e Barn";

		await Assert.That(Cells(new MapLayout(Map(ways, here: "Forge")))).IsEquivalentTo(Cells(new MapLayout(Map(ways, here: "Barn"))));
	}

	[Test]
	public async Task AStoredPlaceStaysAndTheRestMakesRoom()
	{
		var layout = new MapLayout(Map("Keep e Wall, Wall n Tower, Tower w Loft, Loft s Hall, Hall e Den",
			new() { ["Keep"] = [5, 5, 0], ["Tower"] = [6, 6, 0] }));

		var cells = Cells(layout);
		await Assert.That(cells["Keep"]).IsEqualTo((5, 5, 0));
		await Assert.That(cells["Tower"]).IsEqualTo((6, 6, 0));
		await NoRoomIsOnAnother(layout);
	}

	[Test]
	public async Task OfTwoRoomsStoredOnOneCellTheLowerDbrefKeepsIt()
	{
		var layout = new MapLayout(Map("Keep e Wall, Vault n Crypt", new() { ["Keep"] = [0, 0, 0], ["Vault"] = [0, 0, 0] }));

		await Assert.That(Cells(layout)["Keep"]).IsEqualTo((0, 0, 0));
		await NoRoomIsOnAnother(layout);
	}

	[Test]
	public async Task ARoomItsExitsPutOnAStoredOneMovesOut()
	{
		var layout = new MapLayout(Map("Attic out> Barn, Cellar e Attic, Attic e Dairy",
			new() { ["Barn"] = [0, 0, 0], ["Cellar"] = [-1, 0, 0], ["Dairy"] = [1, 0, 0] }));

		await NoRoomIsOnAnother(layout);
		await Assert.That(Cells(layout)["Barn"]).IsEqualTo((0.0, 0.0, 0));
	}

	[Test]
	public async Task RoomsStoredAtTheEdgeOfWhatANumberHoldsArePlaced()
	{
		var layout = new MapLayout(Map("Gate e Tower, Tower n Beacon", new() { ["Gate"] = [int.MaxValue - 2, 0, 0], ["Tower"] = [int.MaxValue, 0, 0] }));

		await Assert.That(layout.Rooms.Count).IsEqualTo(3);
	}

	[Test]
	public async Task ALargeRoomPushesItsNeighboursOut()
	{
		var layout = new MapLayout(Map("Arena e Tunnel, Arena n Stands, Tunnel e Street", sizes: new() { ["Arena"] = [2, 2] }));

		await NoRoomIsOnAnother(layout);
		await Assert.That(layout.Map.Exits.Where(layout.Strays)).IsEmpty();
	}

	[Test]
	public async Task AnExitTheOthersContradictStrays()
	{
		// East of the last room is the first, which the other two exits put west of it.
		var layout = new MapLayout(Map("Mouth e Fork, Fork e Pool, Pool e> Mouth"));

		await Assert.That(layout.Map.Exits.Where(layout.Strays).Select(exit => (exit.Name, exit.Source))).IsEquivalentTo([("e", "#3")])
			.Because("the exits with a way back are kept before one without");
		await NoRoomIsOnAnother(layout);
	}

	[Test]
	public async Task AHexMapsExitStraysWhenItsRoomIsNotOnThatLine()
	{
		var map = Map("Ford ne Bank, Bank s Reeds, Reeds ne> Ford", new() { ["Ford"] = [0, 0, 0] }) with { Space = new(MapSpaces.Hex, -5, -5, 5, 5, [0]) };

		var layout = new MapLayout(map);

		await Assert.That(layout.Map.Exits.Where(layout.Strays).Select(exit => (exit.Name, exit.Source))).IsEquivalentTo([("s", "#2"), ("n", "#3")])
			.Because("the ford's own exits place both rooms, two hexagons apart and not in line north to south");
	}

	[Test]
	public async Task ATownOfTwoThousandRoomsWithExitsThatDisagreeIsDrawnWithNoRoomOnAnother()
	{
		var random = new Random(7);
		var directions = Opposite.Keys.Take(8).ToArray();
		var ways = Enumerable.Range(1, 1999).Select(room => $"R{random.Next(Math.Max(0, room - 40), room)} {directions[random.Next(8)]} R{room}")
			.Concat(Enumerable.Range(0, 300).Select(_ => $"R{random.Next(1000)} {directions[random.Next(8)]} R{1000 + random.Next(1000)}"));

		var layout = new MapLayout(Map(string.Join(", ", ways)));

		var cells = layout.Rooms.Values.Select(layout.Spot).ToList();
		await Assert.That(cells.Distinct().Count()).IsEqualTo(2000);
	}

	[Test]
	public async Task InTownsWhoseExitsAgreeAlmostEveryExitLeadsItsWay()
	{
		var strays = 0;
		var exits = 0;
		foreach (var seed in Enumerable.Range(0, 30))
		{
			var layout = new MapLayout(Map(Town(rooms: 60, new Random(seed))));
			await NoRoomIsOnAnother(layout);
			strays += layout.Map.Exits.Count(layout.Strays);
			exits += layout.Map.Exits.Count;
		}

		await Assert.That(exits).IsGreaterThan(3000);
		await Assert.That(strays).IsLessThanOrEqualTo(exits / 200)
			.Because("a street longer than one cell, or beside a slanting one, only needs more room");
	}

	/// <summary>A town built on a grid, its streets one to three cells long, so that all its exits can be drawn the way they lead.</summary>
	private static string Town(int rooms, Random random)
	{
		(string Name, int X, int Y)[] directions = [("n", 0, 1), ("e", 1, 0), ("s", 0, -1), ("w", -1, 0), ("ne", 1, 1), ("nw", -1, 1), ("se", 1, -1), ("sw", -1, -1)];
		var at = new List<(int X, int Y)> { (0, 0) };
		var taken = new HashSet<(int, int)> { (0, 0) };
		var used = new HashSet<(int Room, string Way)>();
		var ways = new List<string>();
		while (at.Count < rooms)
		{
			var from = random.Next(Math.Max(0, at.Count - 20), at.Count);
			var (name, x, y) = directions[random.Next(random.Next(4) == 0 ? 8 : 4)];
			var cells = Enumerable.Range(1, random.Next(1, 4)).Select(step => (at[from].X + x * step, at[from].Y + y * step)).ToList();
			if (cells.Any(taken.Contains) || !used.Add((from, name))) continue;
			taken.UnionWith(cells);
			at.Add(cells[^1]);
			Open(from, name, at.Count - 1);
		}
		// Streets between rooms already standing in line with nothing between them.
		foreach (var (from, (name, x, y)) in Enumerable.Range(0, rooms).SelectMany(room => directions.Take(2).Select(way => (room, way))))
		{
			for (var step = 1; step < 4; step++)
			{
				var to = at.IndexOf((at[from].X + x * step, at[from].Y + y * step));
				if (to >= 0 && !used.Contains((from, name)) && !used.Contains((to, Opposite[name])) && random.Next(2) == 0) Open(from, name, to);
				if (to >= 0 || taken.Contains((at[from].X + x * step, at[from].Y + y * step))) break;
			}
		}
		return string.Join(", ", ways);

		void Open(int from, string name, int to)
		{
			used.Add((from, name));
			used.Add((to, Opposite[name]));
			ways.Add($"R{from} {name} R{to}");
		}
	}
}
