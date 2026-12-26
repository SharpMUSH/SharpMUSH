using MarkupString.Html;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library.API;

namespace SharpMUSH.Tests.Functions;

/// <summary>What mapdraw() draws. A map is written as its ways: <c>Gate n Square</c> is an exit north and the way back, <c>n&gt;</c> the exit alone.</summary>
public class RoomDrawingTests
{
	private static readonly Dictionary<string, string> Opposite = new()
	{
		["n"] = "s", ["s"] = "n", ["e"] = "w", ["w"] = "e", ["ne"] = "sw", ["sw"] = "ne", ["nw"] = "se", ["se"] = "nw", ["u"] = "d", ["d"] = "u",
	};

	/// <summary>Rooms are numbered in the order they are named, and each is a kind of its own drawn as its first letter.</summary>
	private static MapDto Map(string ways, string kind = MapKinds.Compass, Dictionary<string, double[]>? at = null, Dictionary<string, double[]>? sizes = null)
	{
		var names = new List<string>();
		var exits = new List<MapExitDto>();
		foreach (var name in at?.Keys ?? Enumerable.Empty<string>()) Id(name);
		foreach (var way in ways.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(way => way.Split(' ')))
		{
			var (from, to, name) = (Id(way[0]), Id(way[2]), way[1].TrimEnd('>'));
			exits.Add(new($"#{1000 + exits.Count}", name, [], from, to, null));
			if (!way[1].EndsWith('>')) exits.Add(new($"#{1000 + exits.Count}", Opposite.GetValueOrDefault(name, "back"), [], to, from, null));
		}
		var rooms = names.Select((name, index) => new MapRoomDto($"#{index + 1}", name, at?.GetValueOrDefault(name), sizes?.GetValueOrDefault(name))
		{
			Environment = name.ToLowerInvariant(),
		}).ToList();
		return new(new("#900", "Town", kind, null), null, rooms, exits, null, false);

		string Id(string name)
		{
			if (!names.Contains(name)) names.Add(name);
			return $"#{names.IndexOf(name) + 1}";
		}
	}

	private static RoomDrawing Draw(MapDto map, string centre = "#1", int width = 79, int height = 21) =>
		RoomDrawing.Of(map, MapCentre.OfRoom(centre), width, height, "@")!;

	private static RoomDrawing At(MapDto map, double x, double y, double z = 0, string mark = "@", int width = 79) =>
		RoomDrawing.Of(map, MapCentre.OfPosition(x, y, z), width, 21, mark)!;

	private static string Lines(params string[] lines) => string.Join('\n', lines);

	[Test]
	public async Task RoomsThatWouldShareACellAreDrawnApart()
	{
		var drawing = Draw(Map("Gate n Square, Square e Market, Market s Mill, Mill w Alley, Alley w Yard, Yard n Forge, Alley s Dock, Dock e Pier"));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines(
			"[F]",
			" |",
			" |  [S]-----[M]",
			" |   |       |",
			"[Y]--+--[A]-[M]",
			"     |   |",
			"     |  [D]-[P]",
			"     |",
			"    [@]"));
		await Assert.That(drawing.Rooms.Count).IsEqualTo(9);
		await Assert.That(drawing.Hidden).IsEmpty();
		await Assert.That(drawing.Missed).IsEmpty();
	}

	[Test]
	public async Task APositionIsMarkedWhetherOrNotARoomIsThere()
	{
		var map = Map("Gate e Hall", MapKinds.Coordinates, new() { ["Gate"] = [0, 0], ["Hall"] = [1, 0], ["Barn"] = [3, 1, 2] });
		await Assert.That(At(map, 1, 0).Text().ToPlainText().WithAsciiLines()).IsEqualTo("[G]-[@]");
		await Assert.That(At(map, 3, 0).Text().ToPlainText().WithAsciiLines()).IsEqualTo("[G]-[H]      @");
		await Assert.That(At(map, 3, 0, mark: "").Text().ToPlainText().WithAsciiLines()).IsEqualTo("[G]-[H]");
		await Assert.That(At(map, 0, 0, 2).Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines("            [B]", "", " @").Replace(" @", "@").Replace("            [", "           ["));
		await Assert.That(At(map, 5000, 0, width: 11).Text().ToPlainText().WithAsciiLines()).IsEqualTo("@");
	}

	[Test]
	public async Task APositionOnACompassMapIsACellTheDrawingGives()
	{
		var map = Map("Gate n Square, Square e Market");
		var market = At(map, 0, 0).Rooms.Single(room => room.Id == "#3");
		await Assert.That(At(map, market.X, market.Y).Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines("[S]-[@]", " |", "[G]"));
	}

	[Test]
	public async Task APositionOnAPictureMapIsItsPoint()
	{
		var map = Map("Ford e Shed", MapKinds.Graph, new() { ["Ford"] = [400, 300], ["Shed"] = [500, 300] });
		var drawing = At(map, 500, 300);
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo("[F]-[@]");
		await Assert.That(drawing.Rooms.Select(room => (room.X, room.Y))).IsEquivalentTo(new[] { (400.0, 300.0), (500.0, 300.0) });
	}

	[Test]
	public async Task ALoopIsClosedByALongerExit()
	{
		var drawing = Draw(Map("Inn e Baker, Baker e Smith, Smith e Bank, Bank s Court, Court s Jail, Jail w Church, Church n Park, Park n Inn"));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines(
			"[@]-[B]-[S]-[B]",
			" |           |",
			"[P]         [C]",
			" |           |",
			"[C]---------[J]"));
	}

	[Test]
	public async Task AnExitThatContradictsTheOthersIsListedInsteadOfDrawn()
	{
		var drawing = Draw(Map("Gate n Square, Square e Market, Market s Mill, Gate e Mill, Mill s> Square"));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines("[S]-[M]", " |   |", "[@]-[M]"));
		await Assert.That(drawing.Missed).IsEquivalentTo(new[] { ("#4", "#2") });
	}

	[Test]
	public async Task AContradictingExitBetweenRoomsThatAreJoinedIsListed()
	{
		var drawing = Draw(Map("Gate n Square, Square e> Gate"));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines("[S]", " |", "[@]"));
		await Assert.That(drawing.Missed).IsEquivalentTo(new[] { ("#2", "#1") });
	}

	[Test]
	public async Task RoomsStoredOnOneCellShareIt()
	{
		var drawing = Draw(Map("", MapKinds.Coordinates, new() { ["Gate"] = [0, 0], ["Vault"] = [0, 0], ["Barn"] = [1, 1] }));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines("    [B]", "", "{@}"));
		await Assert.That(drawing.Hidden).IsEquivalentTo(new[] { "#2" });
	}

	[Test]
	public async Task ALargeRoomCoversEveryCellItHas()
	{
		var drawing = Draw(Map("Gate e Hall", MapKinds.Coordinates, new() { ["Gate"] = [0, 0], ["Hall"] = [1, 0] }, new() { ["Hall"] = [2, 2] }));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo(Lines("    [     ]", "    [  H  ]", "[@]-[     ]"));
	}

	[Test]
	public async Task OnlyTheLevelOfTheCentreIsDrawn()
	{
		var map = Map("Gate e Hall, Hall u Loft, Loft e Attic");
		await Assert.That(Draw(map).Text().ToPlainText().WithAsciiLines()).IsEqualTo("[@]-[H]");
		var above = Draw(map, "#3");
		await Assert.That(above.Text().ToPlainText().WithAsciiLines()).IsEqualTo("[@]-[A]");
		await Assert.That(above.Level).IsEqualTo(1);
	}

	[Test]
	public async Task AMapLargerThanTheDrawingIsCutAroundTheCentre()
	{
		var street = string.Join(", ", Enumerable.Range(0, 60).Select(at => $"R{at} e R{at + 1}"));
		var drawing = Draw(Map(street), "#31", width: 40, height: 9);
		// The exits that go on past the edge are drawn up to it.
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).Contains("[@]").And.EndsWith("[R]").And.StartsWith("[R]-");
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines().Length).IsLessThanOrEqualTo(40);
		await Assert.That(drawing.Rooms.Count).IsEqualTo(10);
		await Assert.That(drawing.Rooms.Select(room => room.Id)).Contains("#31");
	}

	[Test]
	public async Task ACrowdedTownIsDrawnWithoutHidingARoomAndWithinItsSize()
	{
		// A street that winds back on itself over and over, so a grid of one-cell exits would stack its rooms.
		var turns = new[] { "n", "e", "s", "w", "w", "n", "e", "e", "s", "s", "w", "n" };
		var ways = string.Join(", ", Enumerable.Range(0, 200).Select(at => $"R{at} {turns[at % turns.Length]} R{at + 1}"));
		var drawing = Draw(Map(ways), "#100", width: 80, height: 21);
		var lines = drawing.Text().ToPlainText().WithAsciiLines().Split('\n');
		await Assert.That(lines.Length).IsLessThanOrEqualTo(21);
		await Assert.That(lines.Max(line => line.Length)).IsLessThanOrEqualTo(80);
		await Assert.That(drawing.Hidden).IsEmpty();
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines().Count(c => c == '[')).IsEqualTo(drawing.Rooms.Count);
	}

	[Test]
	public async Task ARoomOfAPictureMapMovesToAFreeCell()
	{
		var drawing = Draw(Map("Ford e Shed", MapKinds.Graph, new() { ["Ford"] = [400, 300], ["Shed"] = [420, 290] }));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo("[@]-[S]");
		await Assert.That(drawing.Hidden).IsEmpty();
	}

	[Test]
	public async Task ARoomTheMapDoesNotPlaceHasNoDrawing()
	{
		await Assert.That(RoomDrawing.Of(Map("Gate e Hall", MapKinds.Coordinates), MapCentre.OfRoom("#1"), 79, 21, "@")).IsNull();
	}

	[Test]
	public async Task AKindIsDrawnAsItsCharacterItsIconOrTheFirstLetterOfItsLabel()
	{
		var map = Map("Gate e Pier, Pier e Shop, Shop e Wood") with
		{
			Legend =
			[
				new("pier", "Open water", null, "waves") { Char = "~" },
				new("shop", "Shop", null, "$"),
				new("wood", "Forest", null, "forest"),
			],
		};
		var drawing = Draw(map);
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo("[@]-[~]-[$]-[F]");
		await Assert.That(drawing.Types.Select(type => (type.Char, type.Label))).IsEquivalentTo(new[] { ("G", "gate"), ("F", "Forest"), ("~", "Open water"), ("$", "Shop") });
	}

	[Test]
	[Arguments(MapSpaces.Hex, "    [N];     |;[N]  |  [N];   \\ | /;    [@];   / | \\;[S]  |  [S];     |;    [S]")]
	[Arguments(MapSpaces.PointyHex, "    [N]     [N];       \\   /;[W]-----[@]-----[E];       /   \\;    [S]     [S]")]
	public async Task AHexMapsExitsLeadTheWayTheyAreNamed(string space, string expected)
	{
		var ways = space == MapSpaces.Hex
			? "Middle n North, Middle ne Northeast, Middle se Southeast, Middle s South, Middle sw Southwest, Middle nw Northwest"
			: "Middle ne Northeast, Middle e East, Middle se Southeast, Middle sw Southwest, Middle w West, Middle nw Northwest";
		var drawing = Draw(Map(ways) with { Space = new(space, -5, -5, 5, 5, [0]) });
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo(expected.Replace(';', '\n'));
		await Assert.That(drawing.Missed).IsEmpty();
	}

	[Test]
	public async Task AnExitToARoomHiddenUnderAnotherIsListed()
	{
		var drawing = Draw(Map("Gate e Cellar", MapKinds.Coordinates, new() { ["Gate"] = [0, 0], ["Shop"] = [1, 0], ["Cellar"] = [1, 0] }));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo("[@] {S}");
		await Assert.That(drawing.Hidden).IsEquivalentTo(["#3"]);
		await Assert.That(drawing.Missed).IsEquivalentTo([("#1", "#3")]);
	}

	[Test]
	[Arguments(1_000_000)]
	[Arguments(int.MaxValue)]
	[Arguments(1e300)]
	public async Task ARoomStoredVeryFarAwayDoesNotStopTheDrawing(double far)
	{
		var drawing = Draw(Map("Gate e Tower, Gate n Square, Tower e Beacon", at: new() { ["Gate"] = [0, 0], ["Tower"] = [far, 0], ["Beacon"] = [far, far] }));
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).Contains("[@]").And.Contains("[S]");
	}

	[Test]
	public async Task ALargeRoomCutOffByTheDrawingKeepsItsCharacter()
	{
		var drawing = Draw(Map("", at: new() { ["Hall"] = [0, 0] }, sizes: new() { ["Hall"] = [2, 1] }), width: 3, height: 3);
		await Assert.That(drawing.Text().ToPlainText().WithAsciiLines()).IsEqualTo("[ @");
	}

	[Test]
	public async Task LinesAreBoxDrawingAndPlainForAClientWithoutUtf8()
	{
		var text = Draw(Map("Inn e Baker, Inn s Church, Church e Park, Inn se Park, Baker sw Church")).Text();
		await Assert.That(text.ToPlainText()).IsEqualTo(Lines("[@]─[B]", " │ ╳", "[C]─[P]"));
		await Assert.That(AsciiFold.Default.Fold(text).ToPlainText()).IsEqualTo(Lines("[@]-[B]", " | X", "[C]-[P]"));

		text = Draw(Map("Inn n Baker, Inn e Smith, Smith nw> Baker, Inn sw Park")).Text();
		await Assert.That(text.ToPlainText()).IsEqualTo(Lines("    [B]", "     │ ╲", "    [@]─[S]", "   ╱", "[P]"));
	}

	[Test]
	public async Task ARoomLooksAsItIsToldToUnlessItIsDrawn()
	{
		var drawing = Draw(Map("Gate e Hall", MapKinds.Coordinates, new() { ["Gate"] = [0, 0], ["Hall"] = [1, 0] }, new() { ["Hall"] = [2, 2] }));
		var looks = drawing.Rooms.ToDictionary(room => room, room => new RoomLook(HtmlMarkup.Tag("b"), HtmlMarkup.Tag("span", new HtmlAttribute("title", room.Name))));
		var hall = "<span title=\"Hall\">[     ]</span>";
		await Assert.That(drawing.Text(looks: looks).Render(MarkupFormat.Html)).IsEqualTo(Lines($"    {hall}",
			"    <span title=\"Hall\">[  <b>H</b>  ]</span>", $"<span title=\"Gate\">[<b>@</b>]</span>─{hall}"));
		await Assert.That(drawing.Text(new Dictionary<string, MString> { ["#1"] = MarkupText.Plain("(G)") }, looks: looks).ToPlainText()).EndsWith("(G)─[     ]");
	}

	[Test]
	public async Task TheLegendNamesARoomsLandmarkBeforeItsTerrain()
	{
		var map = Map("Gate e Forest, Forest e Field");
		var drawing = Draw(map with
		{
			Legend = [new("inn", "Inn", null, null) { Char = "I" }, new("forest", "Woods", null, null) { Char = "F" }],
			Rooms = [map.Rooms[0] with { Environment = "forest", Landmark = "inn" }, map.Rooms[1] with { Landmark = "tower" }, map.Rooms[2] with { Environment = null, Landmark = "well" }],
		});

		await Assert.That(drawing.Types.Select(type => type.Label)).IsEquivalentTo(["Inn", "Woods", "well"]);
	}
}
