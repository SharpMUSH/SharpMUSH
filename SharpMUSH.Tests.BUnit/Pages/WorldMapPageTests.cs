using Microsoft.AspNetCore.Components.Web;
using System.Globalization;
using System.Net;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components.Map;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Portal.Maps;
using SharpMUSH.Library.Models.Portal.Setup;
using SharpMUSH.Plugins.Map3D;
using SharpMUSH.Plugins.Tabletop.View;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>The slice of <c>api/maps</c> the /map page reads: a harbour with a door to the city.</summary>
internal sealed class WorldMapApiHandler : HttpMessageHandler
{
	public static readonly MapSummaryDto City = new("#51", "City", MapKinds.Graph, null);
	public static readonly MapSummaryDto Harbour = new("#50", "Harbour", MapKinds.Coordinates, "#51");
	public static readonly MapSummaryDto Caves = new("#52", "Caves", MapKinds.Coordinates, "#50");

	public static readonly MapDto HarbourMap = new(Harbour, null,
		[
			new("#10", "Quay", [0, 0, 0], null),
			new("#11", "Lighthouse", [0, 1, 0], null),
			new("#12", "Lamp room", [0, 1, 1], null),
			new("#13", "Shed", null, null),
		],
		[
			new("#30", "North", ["n"], "#10", "#11", null),
			new("#31", "South", ["s"], "#11", "#10", null),
			new("#32", "Up", ["u"], "#11", "#12", null),
			new("#33", "Road", [], "#10", "#20", City),
		],
		"#10", Truncated: false)
	{
		LevelNames = new Dictionary<int, string> { [1] = "Lantern deck" },
	};

	/// <summary>The city, with the harbour drawn on it as a region the sailor is inside.</summary>
	public static readonly MapDto CityMap = new(City, [400, 300], [new("#20", "Square", [80, 80], null)], [], null, Truncated: false)
	{
		Regions = [new("#50", "Harbour", [250, 150], [120, 80])],
		HereRegion = "#50",
	};

	/// <summary>Caves under the harbour that open on the sewers, a visitor's level, below the sailor's.</summary>
	public static readonly MapDto CavesMap = new(Caves, null,
		[new("#40", "Drain", [0, 0, -1], null), new("#41", "Grotto", [0, 0, 0], null)], [], null, Truncated: false)
	{
		Level = -1,
		LevelNames = new Dictionary<int, string> { [-1] = "Sewers" },
	};

	/// <summary>An island drawn on a picture: one pin, one room with a size of its own.</summary>
	public static readonly MapDto IsleMap = new(new("#53", "Isle", MapKinds.Graph, null), [900, 640],
		[new("#60", "Ford", [470, 390], null), new("#61", "Saltpans", [600, 520], [120, 80])], [], null, Truncated: false)
	{
		Backdrop = "/api/wiki-assets/7/isle.webp",
	};

	/// <summary>The island as a builder who controls it and its rooms sees it, with the salt pans stored past its east edge.</summary>
	public static readonly MapDto IsleWorksMap = IsleMap with
	{
		Map = new("#65", "Isle works", MapKinds.Graph, null),
		Rooms = [new("#60", "Ford", [470, 390], null) { Editable = true }, new("#61", "Saltpans", [880, 520], [120, 80]) { Editable = true }],
		CanEdit = true,
	};

	/// <summary>The same island with a picture from an http address, which the portal never loads.</summary>
	public static readonly MapDto PlainIsleMap = IsleMap with { Map = new("#54", "Plain isle", MapKinds.Graph, null), Backdrop = "http://example.com/isle.png" };

	/// <summary>The harbour as a builder who controls it and its rooms sees it.</summary>
	public static readonly MapDto WorksMap = HarbourMap with
	{
		Map = new("#55", "Harbour works", MapKinds.Coordinates, null),
		Rooms = [.. HarbourMap.Rooms.Select(room => room with { Editable = true })],
		Exits = [.. HarbourMap.Exits.Select(exit => exit with { Editable = exit.Id != "#32" })],
		CanEdit = true,
	};

	/// <summary>Two rooms a long way apart, which a builder controls: edit mode offers only the cells beside each.</summary>
	public static readonly MapDto FarMap = new(new("#56", "Far reaches", MapKinds.Coordinates, null), null,
		[new("#70", "Near", [0, 0, 0], null) { Editable = true }, new("#71", "Far", [10000, 10000, 0], null) { Editable = true }], [], "#70",
		Truncated: false)
	{
		CanEdit = true,
	};

	/// <summary>A shore whose legend draws water blue with an icon and sand with a glyph, and names a kind no room is.</summary>
	public static readonly MapDto ShoreMap = new(new("#57", "Shore", MapKinds.Coordinates, null), null,
		[
			new("#80", "Shallows", [0, 0, 0], null) { Environment = "water" },
			new("#81", "Beach", [1, 0, 0], null) { Environment = "sand" },
			new("#82", "Hut", [2, 0, 0], null),
		], [], null, Truncated: false)
	{
		Legend =
		[
			new("sand", "Sand", null, "∴"), new("water", "Open water", "blue", "water"), new("forest", "Forest", "green", "forest"),
		],
	};

	/// <summary>The way up to the lighthouse: one step, from the quay.</summary>
	public static readonly MapRouteDto ToLighthouse = new([new("#30", "North", "#10", "#11", "Lighthouse", Harbour)], "walk North");

	/// <summary>The lines run through <c>POST api/commands</c> and <c>api/commands/batch</c>, in order.</summary>
	public List<string> Commands { get; } = [];

	/// <summary>How many commands each <c>api/commands/batch</c> held.</summary>
	public List<int> Batches { get; } = [];

	/// <summary>How many commands of the next batch run before the game refuses more for coming too fast; null for all.</summary>
	public int? BusyAfter { get; set; }

	/// <summary>How many times from now a batch runs, or has run, and its answer is lost on the way.</summary>
	public int AnswersLost { get; set; }

	/// <summary>The answers of the batches that ran, by the id they were sent under.</summary>
	private readonly Dictionary<string, PortalCommandBatchResponse> _ran = [];

	/// <summary>What <c>api/maps/55</c> refuses with, when it does.</summary>
	public HttpStatusCode? WorksRefused { get; set; }

	/// <summary>Whether <c>api/maps/55</c> answers 500.</summary>
	public bool WorksFail { get; set; }

	/// <summary>What <c>api/maps/here</c> answers; null answers 404.</summary>
	public MapHereDto? Here { get; set; }

	/// <summary>A pier with two sailors on it, and a ladder down to a room on no map.</summary>
	public static readonly MapDto PierMap = new(new("#58", "Pier", MapKinds.Coordinates, null), null,
		[new("#83", "Pier head", [0, 0, 0], null) { Figures = [new("#7:1", "Ada"), new("#8:1", "Bram")], Marks = [new("Chandlery") { Icon = "shop", Tone = "green" }] }],
		[new("#34", "Ladder", [], "#83", "#84", null) { DestinationName = "Boat" }], null, Truncated: false);

	/// <summary>Wilds whose places a map source stores, 41 cells a side over two levels, with one room standing at the middle.</summary>
	public static readonly MapDto WildsMap = new(new("#59", "Wilds", MapKinds.Coordinates, null), null,
		[new("#85", "Camp", [0, 0, 0], null) { OnPlace = true }], [], "#85", Truncated: false)
	{
		Space = new(MapSpaces.Square, -20, -20, 20, 20, [0, 1]),
		Legend = [new("forest", "Forest", "green", "forest"), new("water", "Deep water", "blue", "~")],
	};

	/// <summary>The wilds again as a hex map, the steppe.</summary>
	public static readonly MapDto SteppeMap = WildsMap with { Map = new("#62", "Steppe", MapKinds.Coordinates, null), Space = new(MapSpaces.Hex, -20, -20, 20, 20, [0]) };

	/// <summary>The wilds again as a pointy hex map, the fen: the camp and a pool east of it, nothing walled.</summary>
	/// <summary>
	/// The wilds again as a graph map, the downs: the camp, a barrow two cells east and a shrine on the level above.
	/// The road leads from the camp to the barrow and back; the barrow's way to the shrine is walled; the shrine is
	/// up a way to another level, which the drawing leaves out.
	/// </summary>
	public static readonly MapDto DownsMap = WildsMap with { Map = new("#64", "Downs", MapKinds.Coordinates, null), Space = new(MapSpaces.Graph, -20, -20, 20, 20, [0, 1]) };

	public static MapCellsDto DownsCells(int left, int bottom, int right, int top) => new(0, left, bottom, right, top,
		[.. new MapCellDto[] { new(0, 0, "forest") { Room = "#85" }, new(3, 0, "forest") { Name = "Barrow" } }
			.Where(cell => cell.X >= left && cell.X <= right && cell.Y >= bottom && cell.Y <= top)], [], false)
	{
		Links =
		[
			new(0, 0, "old_road", "Old Road;road", 3, 0, 0, null, null),
			new(3, 0, "back", "Back;b", 0, 0, 0, null, null),
			new(3, 0, "shrine_path", "Shrine Path", 0, 3, 0, MapWallKinds.Wall, "Brambles."),
			new(0, 0, "stair", "Stair", 0, 0, 1, null, null),
			new(0, 0, "cellar", "Cellar", 0, 0, -1, null, null),
		],
	};

	public static readonly MapDto FenMap = WildsMap with { Map = new("#63", "Fen", MapKinds.Coordinates, null), Space = new(MapSpaces.PointyHex, -20, -20, 20, 20, [0]) };

	/// <summary>
	/// The steppe's places: the camp, and the ford north-east of it. The camp's north-east side is a wall, its south-east
	/// side locked, its north side one way out, and its north-west side a wall, listed as the south-east side of the place
	/// it shares it with.
	/// </summary>
	public static MapCellsDto SteppeCells(int left, int bottom, int right, int top) => new(0, left, bottom, right, top,
		[new(0, 0, "forest") { Room = "#85" }, new(1, 0, "water") { Name = "Ford" }, new(-1, 1, "forest")],
		[new(0, 0, "ne", MapWallKinds.Wall, "Reeds."), new(0, 0, "se", MapWallKinds.Lock, "A gate."), new(0, 0, "n", MapWallKinds.OneWay, null),
			new(-1, 1, "se", MapWallKinds.Wall, null)],
		false);

	/// <summary>The wilds in three realities: a mire grows over the ford in the umbra, where Bram stands.</summary>
	public static MapDto MoorMap(string? reality) => WildsMap with
	{
		Map = new("#66", "Moor", MapKinds.Coordinates, null),
		Rooms = [new("#85", "Camp", [0, 0, 0], null) { Figures = [new("#7:1", "Ada") { Faded = reality == "umbra" }, new("#8:1", "Bram") { Faded = reality != "umbra" }] }],
		Legend = reality == "umbra" ? [new("forest", "Spirit wood", "purple", "forest"), new("mire", "Mire", "green", "~")] : WildsMap.Legend,
		Realities = [new("normal", "normal"), new("umbra", "The Umbra"), new("dream", "The Dreaming")],
		Reality = reality,
		OwnSettings = reality == "umbra" ? ["MAP`LEGEND`FOREST`LABEL"] : [],
		CanEdit = true,
	};

	/// <summary>The reads of the moor and its places, as their queries, and what was put in <c>api/preferences</c>.</summary>
	public List<string> MoorAsked { get; } = [];

	/// <summary>When set, a read of the moor waits for it.</summary>
	public Task? MoorWaits { get; set; }

	/// <summary>The beginning of the reads of the moor that fail from now on; null when none do.</summary>
	public string? MoorFails { get; set; }

	/// <summary>Whether the list of tile sets answers with an error.</summary>
	public bool TileSetsFail { get; set; }
	public List<string> Preferred { get; } = [];

	/// <summary>The windows of the wilds' places read, as their queries.</summary>
	public List<string> CellsAsked { get; } = [];

	/// <summary>When set, a read of the wilds' level 1 waits for it.</summary>
	public TaskCompletionSource? LevelOneHeld { get; set; }

	/// <summary>What a window of the wilds holds on <paramref name="level"/>.</summary>
	public static MapCellsDto WildsCells(int level, int left, int bottom, int right, int top) => level == 0
		? new(0, left, bottom, right, top,
			[.. new MapCellDto[]
			{
				new(0, 0, "forest") { Room = "#85" },
				new(1, 0, "water") { Closed = true, Reason = "Too deep to wade." },
				new(0, 1, "forest")
				{
					Name = "Old Mill", Image = "/api/wiki-assets/7/mill.webp", People = 1,
					Info = [new("Owner", "Miller Bram"), new("Grinds", "Barley")],
				},
			}.Where(cell => cell.X >= left && cell.X <= right && cell.Y >= bottom && cell.Y <= top)],
			[new(0, 0, "n", MapWallKinds.Wall, null), new(0, 0, "e", MapWallKinds.Lock, "The gate is barred."), new(1, 0, "w", MapWallKinds.OneWay, null),
				new(0, 1, "d", MapWallKinds.Lock, "A trapdoor.")],
			false)
		: new(1, left, bottom, right, top, [new(0, 0, "forest") { Name = "Lookout" }], [], false);

	/// <summary>What the sailor has seen of the wilds; null when they are shown all of it.</summary>
	public MapExploredDto? WildsExplored { get; set; }

	/// <summary>What is marked as seen on the wilds, by character, empty for everyone; a character who is not here answers 404.</summary>
	public Dictionary<string, MapMarksDto> WildsMarks { get; } = [];

	/// <summary>How far characters see on the wilds, as whoever may edit it is told; null when it shows everyone every place.</summary>
	public int? WildsExplore { get; set; }

	/// <summary>Whether the viewer controls the wilds, so may plan changes to its places.</summary>
	public bool WildsEditable { get; set; }

	/// <summary>How many places stand north of the Downs' own, in rows of a hundred.</summary>
	public int DownsMore { get; set; }

	/// <summary>How many more objects the builder of the harbour works may build; null for no quota.</summary>
	public int? BuildsLeft { get; set; }

	/// <summary>What an <c>@open</c>'s check reads: 1 when both exits were opened and linked.</summary>
	public string OpenReads { get; set; } = "1";

	/// <summary>What <c>api/maps/overlays</c> answers, and the assembly they are in; none until a test adds one.</summary>
	public IReadOnlyList<MapOverlayDto> Overlays { get; set; } = [];
	public byte[]? OverlayAssembly { get; set; }

	/// <summary>The views <c>api/maps/views</c> answers; none until a test adds one.</summary>
	public IReadOnlyList<MapViewDto> Views { get; set; } = [];

	/// <summary>The assembly at a view's address; null answers 404.</summary>
	public byte[]? ViewAssembly { get; set; }

	/// <summary>The wilds' tile set settings; null, as from a game whose maps have none, until a test gives them some.</summary>
	public MapTilesDto? WildsTiles { get; set; }

	/// <summary>The tile sets of the harbour works.</summary>
	public MapTilesDto? WorksTiles { get; set; }

	public IReadOnlyList<MapLegendDto> WildsLegend { get; set; } = WildsMap.Legend;

	/// <summary>A place with an item, added to the wilds' stored places.</summary>
	public MapCellDto? WildsItem { get; set; }

	/// <summary>The reads of the wilds' pictures, as their queries.</summary>
	public List<string> PicturesAsked { get; } = [];

	/// <summary>The effects a builder's page asked to see over the wilds' pictures.</summary>
	public List<MapEffectsRequest> EffectsTried { get; } = [];
	public IReadOnlyList<TileMapSummaryDto> TileSets { get; set; } = [Overworld];
	public IReadOnlyList<MapEffectKind> EffectKinds { get; set; } = [];

	/// <summary>Holds the wilds' pictures back until it completes, once a test sets it.</summary>
	public IReadOnlyList<int>? PicturesReach { get; set; }

	/// <summary>The floor that shows through the pictures; null for none.</summary>
	public MapPicturesDto? PicturesUnder { get; set; }
	public TaskCompletionSource? PicturesHeld { get; set; }

	/// <summary>Holds the list of tile sets back until it completes, once a test sets it.</summary>
	public TaskCompletionSource? TileSetsHeld { get; set; }

	/// <summary>The buildings in the harbour's pictures. One whose room the page asks to open is open, and with <c>all</c> every one is.</summary>
	public IReadOnlyList<MapBuildingDto> Buildings { get; set; } = [];

	/// <summary>The pictures of the maps inside.</summary>
	public IReadOnlyList<MapRegionPictureDto> RegionPictures { get; set; } = [];

	/// <summary>Holds the preview of a marker back until it completes, once a test sets it.</summary>
	public TaskCompletionSource? MarkerHeld { get; set; }
	public bool MarkerFails { get; set; }

	/// <summary>A set that draws forest and not water, in two palettes.</summary>
	public static readonly TileMapSummaryDto Overworld = new("land/overworld", "Overworld", "land", "/api/tile-maps/land/overworld/preview",
		[new("woods", ["forest"]) { Category = "plants" }, new("grass", ["grass"]) { Category = "ground" }], [new("day", "Day"), new("night", "Night")])
	{ Rooms = true, GroundPictures = "/api/tile-maps/land/overworld/grounds.webp" };

	/// <summary>Whether <c>api/preferences</c> takes what is put in it.</summary>
	public bool KeepsPreferences { get; set; }

	/// <summary>The stairs that the pictures of a level name; null for none.</summary>
	public Func<int, IReadOnlyList<MapStairDto>>? StairsOf { get; set; }

	/// <summary>What <c>api/maps/50</c> answers in place of the harbour, once the sailor walked.</summary>
	public MapDto? HarbourNow { get; set; }

	/// <summary>Who is where in the harbour; the server fails while null.</summary>
	public MapNowDto? Now { get; set; }

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath.TrimStart('/');
		if (path == "api/commands/eval" && request.Content is not null)
		{
			var asked = await request.Content.ReadFromJsonAsync<PortalEvalRequest>(cancellationToken);
			return Json(new PortalCommandResponse([], asked!.Expression switch
			{
				"u(#83/SPIRIT`DESC)" => "Planks, tar\nand gulls.",
				"get(#11/DESCRIBE)" => "Whitewashed.%rA lamp above.",
				{ } rows when rows.StartsWith("worldrows(", StringComparison.Ordinal) => RowsBefore,
				_ => "",
			}, false));
		}
		if (path == "api/commands" && request.Content is not null)
		{
			var sent = await request.Content.ReadFromJsonAsync<PortalCommandRequest>(cancellationToken);
			Commands.Add(sent!.Command);
			return Json(new PortalCommandResponse([], Read(sent), false));
		}
		if (path == "api/commands/batch" && request.Content is not null)
		{
			var sent = (await request.Content.ReadFromJsonAsync<PortalCommandBatchRequest>(cancellationToken))!;
			Batches.Add(sent.Steps.Count);
			if (_ran.TryGetValue(sent.Id!, out var known)) return Answered(known);
			var answers = new List<PortalCommandResponse>();
			var kept = new Dictionary<string, string>();
			foreach (var step in sent.Steps)
			{
				if (BusyAfter == answers.Count)
				{
					BusyAfter = null;
					return Json(new PortalCommandBatchResponse(answers, "Too many commands.", true));
				}
				var command = PortalCommandStep.Resolve(step.Command, kept);
				Commands.Add(command);
				var read = Read(new(command, PortalCommandStep.Resolve(step.Result, kept)));
				answers.Add(new([], read, false));
				if (!step.Worked(read)) break;
				if (step.Keep is { } name) kept[name] = read!;
			}
			return Answered(_ran[sent.Id!] = new(answers));

			HttpResponseMessage Answered(PortalCommandBatchResponse response) => AnswersLost-- > 0 ? throw new HttpRequestException("The connection was closed.") : Json(response);
		}
		if (path == "api/maps/50/now") return Now is { } now ? Json(now) : new(HttpStatusCode.InternalServerError);
		if (path == "api/maps/55" && WorksRefused is { } refused) return new(refused);
		if (path == "api/maps/55" && WorksFail) return new(HttpStatusCode.InternalServerError);
		if (path == "api/maps/62/cells")
		{
			var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
			return Json(SteppeCells(int.Parse(query["left"]!), int.Parse(query["bottom"]!), int.Parse(query["right"]!), int.Parse(query["top"]!)));
		}
		if (path == "api/maps/64/cells")
		{
			var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
			var downs = DownsCells(int.Parse(query["left"]!), int.Parse(query["bottom"]!), int.Parse(query["right"]!), int.Parse(query["top"]!));
			return Json(downs with { Cells = [.. downs.Cells, .. Enumerable.Range(0, DownsMore).Select(at => new MapCellDto(at % 100, 10 + at / 100, "moor"))] });
		}
		if (path == "api/preferences/portal.map" && request.Content is not null)
		{
			Preferred.Add(await request.Content.ReadAsStringAsync(cancellationToken));
			return KeepsPreferences ? Json(new PreferenceGroupResponse("portal.map", "portal", "character", "World map", "", null, [], null)) : new(HttpStatusCode.NotFound);
		}
		if (path is "api/maps/66" or "api/maps/66/cells")
		{
			MoorAsked.Add($"{path[9..]}{request.RequestUri.Query}");
			if (path == "api/maps/66" && MoorWaits is { } waits) await waits;
			if (MoorFails is { } fails && MoorAsked[^1].StartsWith(fails, StringComparison.Ordinal)) return new(HttpStatusCode.InternalServerError);
			var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
			var reality = query["reality"];
			if (path == "api/maps/66") return Json(MoorMap(reality switch { "*" => null, null => "normal", _ => reality }));
			return Json(new MapCellsDto(0, int.Parse(query["left"]!), int.Parse(query["bottom"]!), int.Parse(query["right"]!), int.Parse(query["top"]!),
				[new(0, 0, "forest") { Room = "#85" }, new(1, 0, reality == "umbra" ? "mire" : "water") { Name = "Ford" }], [], false)
			{
				Elsewhere = [new(1, 0, reality == "umbra" ? ["normal", "dream"] : ["umbra"]), new(3, 3, ["dream"])],
			});
		}
		if (path == "api/maps/63/cells")
		{
			var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
			return Json(new MapCellsDto(0, int.Parse(query["left"]!), int.Parse(query["bottom"]!), int.Parse(query["right"]!), int.Parse(query["top"]!),
				[new(0, 0, "forest") { Room = "#85" }, new(1, 0, "water") { Name = "Pool" }], [], false));
		}
		if (path == "api/maps/59/cells")
		{
			CellsAsked.Add(request.RequestUri.Query);
			var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
			if (query["level"] == "1" && LevelOneHeld is { } held) await held.Task;
			var cells = WildsCells(int.Parse(query["level"]!), int.Parse(query["left"]!), int.Parse(query["bottom"]!),
				int.Parse(query["right"]!), int.Parse(query["top"]!));
			return Json((WildsItem is { } item && item.X >= cells.Left && item.X <= cells.Right && item.Y >= cells.Bottom && item.Y <= cells.Top
				? cells with { Cells = [.. cells.Cells, item] }
				: cells) with
			{ Explored = WildsExplored });
		}
		if (path == "api/maps/59/seen")
		{
			var character = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["character"] ?? "";
			return WildsMarks.TryGetValue(character, out var marks) ? Json(marks) : new(HttpStatusCode.NotFound);
		}
		if (path is "api/maps/59/pictures" or "api/maps/50/pictures")
		{
			PicturesAsked.Add(request.RequestUri.Query);
			if (PicturesHeld is { } held) await held.Task;
			var open = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["open"];
			var level = int.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["level"] ?? "0");
			return Json(new MapPicturesDto("land/overworld", level, MapPicturesDto.PictureSide, 4,
				[new("day", "Day", "000000ffffff", null), new("night", "Night", "000000000040", null)], "day", ["forest"],
				[new(0, 0, "/api/map-pictures/abc.webp")])
			{ Reach = PicturesReach, Regions = RegionPictures, CellTiles = path == "api/maps/50/pictures" ? TileRoomsSpec.Spacing : 1, Buildings = [.. Buildings.Select(building => building with { Open = open == MapBuildingDto.All || building.Rooms.Contains(open) })], Stairs = StairsOf?.Invoke(level) ?? [], Under = PicturesUnder });
		}
		if (path == "api/maps/59/effects")
		{
			EffectsTried.Add((await request.Content!.ReadFromJsonAsync<MapEffectsRequest>(cancellationToken))!);
			return Json(new MapEffectsDto([16, 0, 0, -16], [new([new("tint", new Dictionary<string, MapSetting> { ["colour"] = "#141830", ["strength"] = 40 })])]));
		}
		if (path == "api/maps/marker")
		{
			if (MarkerFails) return new(HttpStatusCode.InternalServerError);
			if (MarkerHeld is { } held) await held.Task;
		}
		if (path == "api/tile-maps" && TileSetsHeld is { } sets) await sets.Task;
		return path switch
		{
			"api/tile-maps/land/overworld/pictures" => Json(new TilePicturesDto("/api/tile-maps/land/overworld/pictures.webp", 64, 32,
				[new("keep", 0, 0, 32, 32, 1, 2, ["castle"]) { Category = "buildings", Tags = ["stone", "large"] },
					new("mill", 33, 0, 16, 16, 2, 1, ["village"]) { Category = "buildings", Tags = ["wood", "moving"] },
					new("oak", 33, 17, 16, 15, 1, 1, ["forest"]) { Category = "plants", Tags = ["tree"] }])),
			"api/tile-maps" when TileSetsFail => new(HttpStatusCode.InternalServerError),
			"api/tile-maps" => Json(new TileMapsResponse(TileSets) { EffectKinds = EffectKinds }),
			"api/maps/marker" => Json(new MapMarkerDto(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["picture"]!, 1) { Address = "/api/map-pictures/mark.webp", Width = 1, Height = 1 }),
			"api/maps" => Json(new[] { City, Harbour, Caves }),
			"api/maps/50" => Json(HarbourNow ?? HarbourMap),
			"api/maps/51" => Json(CityMap),
			"api/maps/52" => Json(CavesMap),
			"api/maps/53" => Json(IsleMap),
			"api/maps/54" => Json(PlainIsleMap),
			"api/maps/55" => Json(WorksMap with { BuildsLeft = BuildsLeft, Tiles = WorksTiles }),
			"api/maps/56" => Json(FarMap),
			"api/maps/57" => Json(ShoreMap),
			"api/maps/58" => Json(PierMap),
			"api/maps/59" => Json(WildsMap with { CanEdit = WildsEditable, Tiles = WildsTiles, Legend = WildsLegend, Sight = WildsEditable ? new(null, null) { Explore = WildsExplore } : null }),
			"api/maps/62" => Json(SteppeMap with { CanEdit = WildsEditable }),
			"api/maps/63" => Json(FenMap with { CanEdit = WildsEditable }),
			"api/maps/64" => Json(DownsMap with { CanEdit = WildsEditable }),
			"api/maps/65" => Json(IsleWorksMap),
			"api/maps/views" => Json(Views),
			"api/maps/overlays" => Json(Overlays),
			"api/plugins/tabletop/ui/Tabletop.dll" when OverlayAssembly is { } assembly =>
				new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(assembly) },
			"api/tabletops" => Json(new TabletopList([], null, true)),
			"api/plugins/map-3d/ui/Map3D.dll" when ViewAssembly is { } assembly =>
				new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(assembly) },
			"api/maps/here" when Here is { } here => Json(here),
			"api/maps/route/11" => Json(ToLighthouse),
			"api/maps/route/10" => Json(new MapRouteDto([], null)),
			// The pier's sailors see it as the spirit layer describes it.
			"api/maps/description/83" => Json(new MapDescriptionDto("SPIRIT`DESC")),
			"api/wiki-assets/library" => Json(new[] { new LibraryAssetInfo("8", "chart.png", "/api/wiki-assets/8/chart.png", "image/png", 10, DateTimeOffset.UnixEpoch, null, false) }),
			_ => new HttpResponseMessage(HttpStatusCode.NotFound),
		};
	}

	/// <summary>The result of <c>worldrows()</c> on the test map before land is made.</summary>
	public const string RowsBefore = "f:forest|3f";

	/// <summary>The terrain that <c>worldcell()</c> returns after <paramref name="command"/> has painted its rows.</summary>
	private static string? Painted(string command, string check)
	{
		var (at, rows) = (Numbers(command[(command.IndexOf('/', "@world/paint/rows".Length) + 1)..command.IndexOf('=')]), command[(command.IndexOf('=') + 1)..]);
		var place = Numbers(check[(check.IndexOf(',') + 1)..^1]);
		return LandRows.Read(rows, LandMaker.MostPlaces, _ => true).Expect<LandRows>().Places
			.First(one => (at[0] + one.Right, at[1] - one.Down) == (place[0], place[1])).Type;

		static int[] Numbers(string text) => [.. text.Split(',').Select(number => int.Parse(number, CultureInfo.InvariantCulture))];
	}

	private int _dug;

	/// <summary>What a command's check reads in a game where every command works: <c>@dig</c> makes #90, then #91 and so on.</summary>
	private string Read(PortalCommandRequest sent) => sent.Result switch
	{
		"%>" when sent.Command.StartsWith("@dig", StringComparison.Ordinal) => $"#{90 + _dug++}:1793148715366",
		"%>" => "#91:1793148715367",
		_ when sent.Command.StartsWith("@open", StringComparison.Ordinal) => OpenReads,
		{ } check when check.StartsWith("zone(", StringComparison.Ordinal) => "#55:1793148715000",
		{ } check when check.StartsWith("worldcell(", StringComparison.Ordinal) => Painted(sent.Command, check),
		{ } check when check.StartsWith("worldrows(", StringComparison.Ordinal) => sent.Command[(sent.Command.IndexOf('=') + 1)..],
		{ } check when check.StartsWith("get(", StringComparison.Ordinal) => sent.Command[(sent.Command.IndexOf('=') + 1)..],
		_ => "#11",
	};

	private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
}

public class WorldMapPageTests : TrackingBunitContext
{
	private readonly WorldMapApiHandler _api = new();

	private readonly IAccountAuthState _auth = Substitute.For<IAccountAuthState>();

	private readonly IConnectionStateService _hub = Substitute.For<IConnectionStateService>();

	private void Arrange(bool acting = true, bool keeping = false)
	{
		var api = Track(new HttpClient(_api) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(api);
		var auth = _auth;
		auth.ActiveCharacter.Returns(acting ? new AccountAuthService.CharacterSummary(5, 100, "Sailor", "") : null);
		var serverInfo = new StubServerInfoService(false, features: [GameFeatures.WorldMap]);

		Services
			.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton(auth)
			.AddSingleton(_hub)
			.AddSingleton<ServerInfoService>(serverInfo)
			.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>()
			.AddSingleton(sp => new WorldMapService(sp.GetRequiredService<IHttpClientFactory>(), serverInfo, keeping ? new KeptMaps(JSInterop.JSRuntime, auth) : null))
			.AddSingleton(sp => new GameCommandService(sp.GetRequiredService<IHttpClientFactory>()))
			.AddLogging()
			.AddSingleton(TestPlaySession.Create())
			.AddSingleton<PluginComponentLoader>()
			.AddSingleton<WikiAssetService>()
			.AddSingleton<TimeProvider>(new SkippedTime());
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	/// <summary>What the tab kept of a map before the browser was reloaded.</summary>
	private void Keep(string address, MapDto map) => JSInterop.Setup<string?>("SharpMUSH.mapKept", call => call.Arguments[1] is string asked && asked == address)
		.SetResult(System.Text.Json.JsonSerializer.Serialize(map, System.Text.Json.JsonSerializerOptions.Web));

	[Test]
	public async Task AMapKeptFromBeforeAReloadGivesWayToTheOneTheGameHasNow()
	{
		Arrange(keeping: true);
		Keep("api/maps/50", WorldMapApiHandler.HarbourMap with { Rooms = [new("#10", "Old quay", [0, 0, 0], null)], Exits = [] });

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));

		cut.WaitForAssertion(() => cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Lighthouse")));
		await Assert.That(cut.Markup).DoesNotContain("Old quay");
	}

	[Test]
	[Arguments(HttpStatusCode.NotFound)]
	[Arguments(HttpStatusCode.Forbidden)]
	public async Task AKeptMapTheGameRefusesLeavesThePage(HttpStatusCode status)
	{
		Arrange(keeping: true);
		Keep("api/maps/55", WorldMapApiHandler.WorksMap);
		_api.WorksRefused = status;

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));

		cut.WaitForAssertion(() => cut.Find(".kit-empty"));
		await Assert.That(cut.FindAll(".map-room")).IsEmpty();
	}

	[Test]
	public async Task EditingAfterAReloadStartsFromTheMapTheGameHasNow()
	{
		Arrange(keeping: true);
		Keep("api/maps/55", WorldMapApiHandler.WorksMap with { Rooms = [new("#10", "Old quay", [0, 0, 0], null) { Editable = true }], Exits = [] });
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room"));

		await cut.FindAll("button").First(button => button.TextContent.Contains("NavMapEdit")).ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-frame--editing"));
		await Assert.That(cut.Markup).DoesNotContain("Old quay");
		await Assert.That(cut.FindAll(".map-room").Any(room => room.TextContent.Contains("Lighthouse"))).IsTrue();
	}

	[Test]
	public async Task ARoomIsDrawnInItsKindsToneWithItsIconAndTheLegendNamesTheKindsOnShow()
	{
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 57));
		cut.WaitForAssertion(() => cut.Find(".map-legend"));

		await Assert.That(cut.FindAll("rect.map-box--toned").Select(box => box.GetAttribute("style")))
			.IsEquivalentTo(["--room-tone: var(--hue-blue);"]).Because("sand has no tone and the hut has no kind");
		var shallows = cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Shallows"));
		await Assert.That(shallows.QuerySelector(".map-room-icon")).IsNotNull();
		await Assert.That(shallows.GetAttribute("aria-label")).IsEqualTo("Shallows, Open water");
		await Assert.That(cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Beach")).TextContent).Contains("∴");
		var kinds = cut.FindAll(".map-legend li").Select(kind => kind.TextContent).ToList();
		await Assert.That(kinds).Count().IsEqualTo(2).Because("no room on the shore is forest");
		await Assert.That(kinds[0]).Contains("Sand");
		await Assert.That(kinds[1]).Contains("Open water");
		await Assert.That(cut.Find(".map-credit").TextContent).Contains("NavMapIconCredit(Lorc)")
			.Because("the icons are CC BY: whoever drew the water icon is credited, and not the forest's artist, whose icon is not shown");
		await Assert.That(cut.Find(".map-credit a").GetAttribute("href")).IsEqualTo("https://game-icons.net");
	}

	[Test]
	public async Task WithNoMapChosenTheMapYouAreOnOpens()
	{
		_api.Here = new("#10", "Quay", WorldMapApiHandler.Harbour);
		Arrange();

		Render<SharpMUSH.Client.Pages.WorldMap>();

		var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
		await Assert.That(nav.Uri).EndsWith("/map/50");
	}

	/// <summary>Lets the waits of a page be over when a test says so.</summary>
	private sealed class HeldTime : TimeProvider
	{
		private readonly List<(TimerCallback Callback, object? State)> _timers = [];

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			lock (_timers) _timers.Add((callback, state));
			return Substitute.For<ITimer>();
		}

		public void Pass()
		{
			List<(TimerCallback Callback, object? State)> due;
			lock (_timers) due = [.. _timers];
			foreach (var (callback, state) in due) callback(state);
		}
	}

	[Test]
	public async Task PeopleAreSeenWalkingWhileTheMapStaysOpen()
	{
		_api.Now = new("#10", [new("#10", [new("#5:100", "Sailor") { You = true }, new("#7:1", "Ada")], []), new("#13", [], [new("Regatta") { Link = "/scenes/4", Package = "scene-map" }])]);
		Arrange();
		var time = new HeldTime();
		Services.AddSingleton<TimeProvider>(time);
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room"));
		await Assert.That(cut.FindAll(".map-person")).IsEmpty();

		time.Pass();
		cut.WaitForAssertion(() => cut.Find(".map-person"));
		await Assert.That(cut.FindAll(".map-person").Select(person => person.TextContent.Trim())).IsEquivalentTo(["AAda"]).Because("the marker stands for the reader");
		await Assert.That(cut.FindAll(".map-sign")).Count().IsEqualTo(1);
		var stood = cut.Find(".map-person").GetAttribute("style");

		_api.Now = new("#10", [new("#11", [new("#7:1", "Ada")], [])]);
		time.Pass();
		cut.WaitForState(() => cut.Find(".map-person").GetAttribute("style") != stood);
		await Assert.That(cut.FindAll(".map-sign")).IsEmpty();
		await Assert.That(cut.FindAll(".map-people--still")).IsEmpty().Because("she is seen walking there");

		_api.Now = null;
		time.Pass();
		await Assert.That(cut.FindAll(".map-person")).Count().IsEqualTo(1).Because("one answer that fails changes nothing");
	}

	[Test]
	public async Task ARoomMadeOnAMapTheReaderOnlyLooksAtLeavesThemThere()
	{
		_api.HarbourNow = WorldMapApiHandler.HarbourMap with { Here = null };
		Arrange();
		_api.Here = new("#20", "Square", WorldMapApiHandler.City);
		var time = new HeldTime();
		Services.AddSingleton<TimeProvider>(time);
		var nav = Services.GetRequiredService<NavigationManager>();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room"));
		var address = nav.Uri;

		_api.HarbourNow = _api.HarbourNow with { Rooms = [.. _api.HarbourNow.Rooms, new("#14", "Pier", [1, 0, 0], null) { Figures = [new("#7:1", "Ada")] }] };
		_api.Now = new(null, [new("#14", [new("#7:1", "Ada")], [])]);
		time.Pass();

		cut.WaitForAssertion(() => cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Pier")));
		await Assert.That(cut.FindAll(".map-person")).Count().IsEqualTo(1);
		await Assert.That(nav.Uri).IsEqualTo(address).Because("the reader chose this map, and their character stands on another");
	}

	/// <summary>The page on the harbour works, with the marker dialog open from the reader's own room.</summary>
	private async Task<IRenderedComponent<Bunit.Rendering.ContainerFragment>> ChoosingAMarkerAsync(MapMarkerDto? marker)
	{
		_api.HarbourNow = WorldMapApiHandler.HarbourMap with { Marker = marker };
		Arrange();
		var cut = Render(builder =>
		{
			builder.OpenComponent<MudBlazor.MudDialogProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<SharpMUSH.Client.Pages.WorldMap>(1);
			builder.AddAttribute(2, nameof(SharpMUSH.Client.Pages.WorldMap.Id), (int?)50);
			builder.CloseComponent();
		});
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.Find(".map-room--here").ClickAsync();
		// The click ends when the dialog closes, so it is not waited for.
		_ = cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapMarkerChange").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-marker-body"));
		return cut;
	}

	private static AngleSharp.Dom.IElement DialogButton(IRenderedComponent<Bunit.Rendering.ContainerFragment> cut, string label) =>
		cut.FindAll(".map-marker-dialog button").First(button => button.TextContent.Trim() == label);

	[Test]
	public async Task TheMarkerStandsOnTheReadersOwnRoom()
	{
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));

		cut.WaitForAssertion(() => cut.Find(".map-marker"));
		await Assert.That(cut.FindAll(".map-marker").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".map-marker").GetAttribute("aria-hidden")).IsEqualTo("true").Because("the room says in words that the reader is in it");
	}

	[Test]
	public async Task TheMarkerStandsOnThePictureOfTheMapTheReaderIsIn()
	{
		_api.RegionPictures = [new("#60", 128, -64, 32, 48)];
		_api.HarbourNow = new(new("#50", "Stars", MapKinds.Coordinates, null), null, [new("#10", "Sun", [0, 0, 0], null)], [], null, false)
		{
			Tiles = Tiles("land/overworld"),
			Regions = [new("#60", "Orla", [2, 0, 0], null)],
			HereRegion = "#60",
		};
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => { cut.Find("a.map-room--pictured"); cut.Find(".map-marker"); });

		// The middle of the place at (2, 0), in the drawing's own units: places are 96 wide, and the first begins at (0, -96).
		var drawing = Numbers(cut.Find("svg.map-svg").GetAttribute("viewBox")!);
		var at = Numbers(cut.Find(".map-marker").GetAttribute("style")!);
		await Assert.That(drawing[0] + at[0] / 100 * drawing[2]).IsEqualTo(2.5 * 96).Within(0.1);
		await Assert.That(drawing[1] + at[1] / 100 * drawing[3]).IsEqualTo(-0.5 * 96).Within(0.1);

		static double[] Numbers(string text) => [.. System.Text.RegularExpressions.Regex.Matches(text, @"-?\d+(\.\d+)?").Select(match => double.Parse(match.Value, System.Globalization.CultureInfo.InvariantCulture))];
	}

	[Test]
	public async Task ALargeMarkerInTheTopLeftRoomIsInsideTheDrawing()
	{
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null, [new("#10", "Gate", [0, 0, 0], null)], [], "#10", false) { Marker = new("", 3) };
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-marker"));

		var corner = cut.Find(".map-figure").GetAttribute("data-origin")!.Split(',').Select(at => double.Parse(at, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
		// The room is a box from (0, -96), and the crystal stands 6 in from its corner, 35/32 of 144 pixels high and 24/32 wide.
		await Assert.That(corner[2]).IsEqualTo(1);
		await Assert.That(corner[1]).IsLessThanOrEqualTo(-90 - 157.5);
		await Assert.That(corner[0]).IsLessThanOrEqualTo(6 - 54);
	}

	[Test]
	public async Task AnImageIsKeptAsTheMarker()
	{
		_api.KeepsPreferences = true;
		var cut = await ChoosingAMarkerAsync(new("https://example.com/me.gif", 1.5) { Address = "https://example.com/me.gif" });

		await DialogButton(cut, "Save").ClickAsync();

		cut.WaitForAssertion(() => { if (cut.FindAll(".map-marker-body").Count > 0) throw new InvalidOperationException("still open"); });
		await Assert.That(_api.Preferred.Single()).Contains("\"marker\":\"https://example.com/me.gif\"").And.Contains("\"marker_size\":1.5");
	}

	[Test]
	public async Task GoingBackToTheCrystalEmptiesTheMarker()
	{
		_api.KeepsPreferences = true;
		var cut = await ChoosingAMarkerAsync(new("https://example.com/me.gif", 1));

		await DialogButton(cut, "NavMapMarkerCrystal").ClickAsync();
		await DialogButton(cut, "Save").ClickAsync();

		cut.WaitForAssertion(() => { if (_api.Preferred.Count == 0) throw new InvalidOperationException("not kept"); });
		await Assert.That(_api.Preferred.Single()).Contains("\"marker\":\"\"");
	}

	[Test]
	public async Task AMarkerThatIsNotKeptSaysSoAndLeavesTheDialogOpen()
	{
		var cut = await ChoosingAMarkerAsync(null);

		await DialogButton(cut, "Save").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-marker-problem"));
		await Assert.That(cut.Find(".map-marker-problem").TextContent).Contains("NavMapMarkerFailed");
	}

	[Test]
	[Arguments("javascript://alert")]
	[Arguments("ftp://example.com/me.gif")]
	public async Task AnAddressThePortalDoesNotShowCannotBeKept(string address)
	{
		var cut = await ChoosingAMarkerAsync(new(address, 1) { Address = address });

		await Assert.That(DialogButton(cut, "Save").HasAttribute("disabled")).IsTrue();
		await Assert.That(cut.Find("#map-marker-file-note").TextContent).Contains("NavMapMarkerAddress");
	}

	private static Task ChooseTileAsync(IRenderedComponent<Bunit.Rendering.ContainerFragment> cut) =>
		cut.InvokeAsync(() => cut.FindComponent<MapPicturePicker>().Instance.OnChoose.InvokeAsync(new("land/overworld/keep", "Keep", "", null, 0, 0, false)));

	[Test]
	public async Task ATileSetPictureIsKeptOnceTheGameHasDrawnIt()
	{
		_api.KeepsPreferences = true;
		_api.MarkerHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var cut = await ChoosingAMarkerAsync(null);
		await DialogButton(cut, "NavMapMarkerTile").ClickAsync();

		var chosen = ChooseTileAsync(cut);
		cut.WaitForAssertion(() => { if (!DialogButton(cut, "Save").HasAttribute("disabled")) throw new InvalidOperationException("can be saved before the picture is here"); });
		_api.MarkerHeld.SetResult();
		await chosen;
		await DialogButton(cut, "Save").ClickAsync();

		cut.WaitForAssertion(() => { if (cut.FindAll(".map-marker-body").Count > 0) throw new InvalidOperationException("still open"); });
		await Assert.That(cut.FindComponent<MapMarker>().Instance.Marker).IsEqualTo(new MapMarkerDto("land/overworld/keep", 1) { Address = "/api/map-pictures/mark.webp", Width = 1, Height = 1 });
	}

	[Test]
	public async Task APictureThatCouldNotBeAskedForIsNotCalledMissing()
	{
		_api.MarkerFails = true;
		var cut = await ChoosingAMarkerAsync(null);
		await DialogButton(cut, "NavMapMarkerTile").ClickAsync();

		await ChooseTileAsync(cut);

		await Assert.That(cut.Find(".map-marker-problem").TextContent).IsNotEmpty().And.DoesNotContain("NavMapMarkerMissing");
	}

	[Test]
	public async Task ATileSetPictureNobodyInstalledIsNamed()
	{
		var cut = await ChoosingAMarkerAsync(new("gone/set/tree", 1));

		await Assert.That(cut.Find(".map-marker-problem").TextContent).Contains("NavMapMarkerMissing(gone/set/tree)");
	}

	[Test]
	public async Task WithNoMapChosenSomeoneOnNoMapIsToldWhereTheyAre()
	{
		_api.Here = new("#0", "Room Zero", null);
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>();

		cut.WaitForAssertion(() => cut.Find(".map-main .map-note"));
		await Assert.That(cut.Find(".map-main .map-note").TextContent).Contains("NavMapHereOffMap(Room Zero)");
	}

	[Test]
	public async Task ARoomShowsItsDescriptionWhoIsThereAndWhereAnExitOffTheMapLeads()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 58));
		cut.WaitForAssertion(() => cut.Find(".map-room"));

		await cut.Find(".map-room").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-room-desc"));
		await Assert.That(cut.Find(".map-room-desc").TextContent).IsEqualTo("Planks, tar\nand gulls.");
		await Assert.That(cut.FindAll(".map-people-list a").Select(link => link.GetAttribute("href"))).IsEquivalentTo(["/character/Ada", "/character/Bram"]);
		await Assert.That(cut.Find(".map-offers").TextContent.Trim()).IsEqualTo("Chandlery");
		await Assert.That(cut.FindAll(".map-person")).Count().IsEqualTo(2);
		await Assert.That(cut.Find(".map-room").GetAttribute("aria-label")).IsEqualTo("Pier head, Chandlery, NavMapPeopleCount(2)");
		await Assert.That(cut.Find(".map-exit-to--off").TextContent).IsEqualTo("NavMapOffMap(Boat)");
	}

	[Test]
	public async Task TheMapListNestsAMapUnderItsParent()
	{
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>();

		cut.WaitForAssertion(() => cut.Find(".map-tree .map-tree .map-tree-link"));
		await Assert.That(cut.Find(".map-tree .map-tree .map-tree-link").TextContent).IsEqualTo("Harbour");
		await Assert.That(cut.Find(".map-tree .map-tree .map-tree-link").GetAttribute("href")).IsEqualTo("/map/50");
	}

	[Test]
	public async Task AMapDrawsTheLevelYouStandOnWithYourRoomSelected()
	{
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));

		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		var names = cut.FindAll(".map-room").Select(room => room.TextContent.Trim()).ToList();
		await Assert.That(names).IsEquivalentTo(["Quay", "Lighthouse", "Shed"])
			.Because("the lamp room is a level up, and the shed has no place but is still drawn in the strip");
		await Assert.That(cut.Find(".map-room--here").TextContent.Trim()).IsEqualTo("Quay");
		await Assert.That(cut.Find(".map-room-panel").TextContent).Contains("NavMapToMap(City)");
	}

	[Test]
	public async Task TheMapFollowsTheSailorUpTheLighthouse()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		_api.HarbourNow = WorldMapApiHandler.HarbourMap with { Here = "#11" };
		_api.Here = new("#11", "Lighthouse", WorldMapApiHandler.Harbour);
		_hub.OnCharacterMoved += Raise.Event<Action<CharacterMovedMessage>>(new CharacterMovedMessage("#11:1"));

		cut.WaitForState(() => cut.Find(".map-room--here").TextContent.Trim() == "Lighthouse");
		await Assert.That(cut.Find(".map-room--selected").TextContent.Trim()).IsEqualTo("Lighthouse")
			.Because("the sailor's own room was chosen, so the choice follows them");
		await Assert.That(JSInterop.Invocations["SharpMUSH.mapCentre"].Count).IsGreaterThan(0);
	}

	[Test]
	public async Task TheMapFollowsTheSailorOntoAnotherMap()
	{
		Arrange();
		var nav = (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		_api.Here = new("#20", "Square", WorldMapApiHandler.City);
		_hub.OnCharacterMoved += Raise.Event<Action<CharacterMovedMessage>>(new CharacterMovedMessage("#20:1"));

		cut.WaitForState(() => nav.Uri.EndsWith("/map/51", StringComparison.Ordinal));
		await Assert.That(nav.Uri).EndsWith("/map/51");
	}

	[Test]
	public async Task ChoosingAnExitsRoomSelectsIt()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("button.map-exit-to"));

		await cut.Find("button.map-exit-to").ClickAsync();

		await Assert.That(cut.Find(".map-room--selected").TextContent.Trim()).IsEqualTo("Lighthouse");
	}

	[Test]
	public async Task ChangingLevelShowsTheRoomsUpThere()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		var level = cut.FindAll("button[role=radio]").First(button => button.TextContent == "Lantern deck");
		await level.ClickAsync();

		await Assert.That(cut.FindAll(".map-room").Select(room => room.TextContent.Trim())).Contains("Lamp room");
		await Assert.That(cut.FindAll("button[role=radio]").Select(button => button.TextContent))
			.IsEquivalentTo(["NavMapLevel(0)", "Lantern deck"]).Because("a level without a name is numbered");
	}

	[Test]
	public async Task AStoredMapDrawsThePlacesAroundYouInTheirTerrainWithClosedOnesHatchedAndItsWalls()
	{
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));

		await Assert.That(_api.CellsAsked).IsEquivalentTo(["?level=0&left=-16&bottom=-16&right=16&top=16"])
			.Because("the view starts on the camp, eight cells around it, and reads half as much again on each side");
		await Assert.That(cut.FindAll("path.map-place").Select(place => place.GetAttribute("style")))
			.IsEquivalentTo(["--room-tone: var(--hue-green);", "--room-tone: var(--hue-blue);"]).Because("places of one look are one shape");
		await Assert.That(PlacesIn(cut, ".map-place[style*=hue-green]")).IsEqualTo(2);
		await Assert.That(PlacesIn(cut, ".map-place[style*=hue-blue]")).IsEqualTo(1);
		await Assert.That(PlacesIn(cut, ".map-place-hatch")).IsEqualTo(1);
		await Assert.That(cut.FindAll("text.map-place-glyph").Select(glyph => glyph.TextContent)).IsEquivalentTo(["~"])
			.Because("a named icon is drawn on a button, and only a place with something to say is one");
		await Assert.That(cut.FindAll("line.map-wall").Count).IsEqualTo(2);
		await Assert.That(cut.FindAll("line.map-wall--lock").Count).IsEqualTo(1);
		await Assert.That(cut.Find("line.map-oneway").GetAttribute("marker-end")).StartsWith("url(#map-arrow-");
		await Assert.That(cut.FindAll(".map-room").Select(room => room.TextContent.Trim())).IsEquivalentTo(["Old Mill1", "Camp"])
			.Because("the camp's place is drawn by its room");
		var kinds = cut.FindAll(".map-legend li").Select(kind => kind.TextContent).ToList();
		await Assert.That(kinds).Count().IsEqualTo(2);
		await Assert.That(kinds[0]).Contains("Forest");
		await Assert.That(kinds[1]).Contains("Deep water");
	}

	/// <summary>The choice labelled <paramref name="label"/> in the switch over the map.</summary>
	private static AngleSharp.Dom.IElement RealityChip(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll(".map-realities button[role=radio]").Single(chip => chip.TextContent.Trim() == label);

	[Test]
	public async Task AMapInSeveralRealitiesIsDrawnInOneAndOutlinesWhatAnotherHasOtherwise()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 66));
		cut.WaitForAssertion(() => cut.Find("path.map-elsewhere"));

		await Assert.That(cut.FindAll(".map-realities button[role=radio]").Select(chip => chip.TextContent.Trim())).IsEquivalentTo(["normal", "The Umbra", "The Dreaming"]);
		await Assert.That(RealityChip(cut, "normal").GetAttribute("aria-checked")).IsEqualTo("true");
		await Assert.That(cut.Find("path.map-elsewhere").GetAttribute("d")!.Count(at => at == 'M')).IsEqualTo(8).Because("a place only another reality has is pointed out too");
		await Assert.That(cut.Find(".map-legend").TextContent).Contains("NavMapElsewhere(The Umbra, The Dreaming)");
		await Assert.That(cut.Find(".map-room--place").GetAttribute("aria-label")).IsEqualTo("Ford, Deep water, NavMapElsewhere(The Umbra)");
		await Assert.That(cut.FindAll(".map-room").Single(room => room.TextContent.Contains("Camp")).GetAttribute("aria-label"))
			.IsEqualTo("Camp, NavMapPeopleCount(1), NavMapPeopleElsewhere(1), NavMapYouAreHere");
		await Assert.That(cut.FindAll(".map-people-title").Select(line => line.TextContent)).IsEquivalentTo(["NavMapHereNow", "NavMapInAnotherReality"]);
		await Assert.That(cut.Find(".map-people-list--faded a").TextContent).IsEqualTo("Bram");
		await Assert.That(cut.Find(".map-person--faded .map-person-name").TextContent).IsEqualTo("Bram");

		await RealityChip(cut, "The Umbra").ClickAsync();

		cut.WaitForAssertion(() => cut.FindAll(".map-legend li").Single(kind => kind.TextContent.Contains("Mire")));
		await Assert.That(cut.Find(".map-legend").TextContent).Contains("Spirit wood");
		await Assert.That(cut.Find(".map-person--faded .map-person-name").TextContent).IsEqualTo("Ada").Because("the umbra is Bram's");
		await Assert.That(RealityChip(cut, "The Umbra").GetAttribute("aria-checked")).IsEqualTo("true");
		await Assert.That(cut.Find(".map-room--selected").TextContent).Contains("Camp").Because("what was chosen stays chosen");
		await Assert.That(_api.MoorAsked[^2..]).IsEquivalentTo(["66?reality=umbra", "66/cells?level=0&left=-16&bottom=-16&right=16&top=16&reality=umbra"]);
		await Assert.That(_api.Preferred.Single()).Contains("\"reality\":\"umbra\"").Because("the game remembers it for softcode that draws a map");
	}

	[Test]
	public async Task AMapInOneRealityHasNoSwitch()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));

		await Assert.That(cut.FindAll(".map-realities")).IsEmpty();
		await Assert.That(_api.CellsAsked.Any(query => query.Contains("reality"))).IsFalse();
	}

	[Test]
	public async Task ABuilderChoosesWhichRealityTheirChangesAreFor()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 66));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));

		await cut.FindAll("button").Single(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-editbar"));
		await Assert.That(RealityChip(cut, "NavMapRealityEvery").GetAttribute("aria-checked")).IsEqualTo("true")
			.Because("someone looking at the first reality edits the map every one shares");
		await Assert.That(_api.MoorAsked[^1]).EndsWith("&reality=%2A").Or.EndsWith("&reality=*");
		await TabAsync(cut, "Land");
		await cut.Find("section[aria-labelledby=map-paint-title] input").InputAsync("forest");
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapPaint").ClickAsync();

		await RealityChip(cut, "NavMapRealityOnly(The Umbra)").ClickAsync();
		cut.WaitForAssertion(() => cut.FindAll(".map-note").Single(note => note.TextContent == "NavMapRealityOnlyNote(The Umbra)"));
		await Assert.That(_api.Preferred).IsEmpty().Because("where changes go is not what the character looks at");
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapPaint").ClickAsync();
		await cut.FindAll("button").First(button => button.TextContent.Contains("NavMapReview")).ClickAsync();

		var planned = cut.FindAll(".map-review li").Select(change => change.TextContent).ToList();
		await Assert.That(planned.Count).IsEqualTo(2).Because("what was planned for every reality stays in the plan");
		await Assert.That(planned[0]).DoesNotContain("The Umbra:");
		await Assert.That(planned[1]).Contains("The Umbra: ").And.Contains("@world/paint #66/umbra/");
	}

	[Test]
	public async Task ThePlacesOfOneRealityAreNeverLeftUnderAnother()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 66));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));
		_api.MoorFails = "66/cells";

		await RealityChip(cut, "The Umbra").ClickAsync();

		cut.WaitForState(() => cut.FindAll("path.map-place").Count == 0);
		await Assert.That(RealityChip(cut, "The Umbra").GetAttribute("aria-checked")).IsEqualTo("true");
	}

	[Test]
	public async Task PressingEditTwiceStartsEditingOnce()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 66));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));
		var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_api.MoorWaits = read.Task;
		_api.MoorAsked.Clear();

		AngleSharp.Dom.IElement Edit() => cut.FindAll("button").Single(button => button.TextContent.Trim() == "NavMapEdit");
		var first = Edit().ClickAsync();
		await Edit().ClickAsync();
		read.SetResult();
		await first;

		cut.WaitForAssertion(() => cut.Find(".map-editbar"));
		await Assert.That(_api.MoorAsked.Count(asked => asked.StartsWith("66?", StringComparison.Ordinal))).IsEqualTo(1);
	}

	[Test]
	public async Task AMapThatCannotBeReadForEveryRealityIsNotEditedForOne()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 66));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));
		_api.MoorFails = "66?";

		await cut.FindAll("button").Single(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();

		await Assert.That(cut.FindAll(".map-editbar")).IsEmpty();
		await Assert.That(RealityChip(cut, "normal").GetAttribute("aria-checked")).IsEqualTo("true");
	}

	[Test]
	public async Task ANamedPlaceOpensAPanelOfWhatItsDataSays()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		var mill = cut.Find(".map-room--place");
		await Assert.That(mill.GetAttribute("aria-label")).IsEqualTo("Old Mill, Forest, NavMapPeopleCount(1)");

		await mill.ClickAsync();

		var panel = cut.Find(".map-room-panel");
		await Assert.That(panel.TextContent).Contains("Old Mill");
		await Assert.That(cut.FindAll(".map-place-info dt").Select(label => label.TextContent)).IsEquivalentTo(["Owner", "Grinds"]);
		await Assert.That(cut.FindAll(".map-place-info dd").Select(value => value.TextContent)).IsEquivalentTo(["Miller Bram", "Barley"]);
		await Assert.That(cut.Find(".map-place-image").GetAttribute("src")).EndsWith("/api/wiki-assets/7/mill.webp");
		await Assert.That(cut.Find(".map-room--place").GetAttribute("aria-pressed")).IsEqualTo("true");
	}

	[Test]
	public async Task AMapNotZoomedIsFittedAgainWhenItsFrameChangesWidth()
	{
		Arrange();
		var frame = JSInterop.Setup<double[]?>("SharpMUSH.mapFrameSize", _ => true);
		frame.SetResult([200, 2000]);
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		var canvas = cut.WaitForComponent<MapCanvas>();
		cut.WaitForAssertion(() => frame.VerifyInvoke("SharpMUSH.mapFrameSize"));
		var wide = canvas.Instance.Zoom;

		frame.SetResult([100, 2000]);
		await cut.InvokeAsync(canvas.Instance.FrameResized);
		cut.WaitForAssertion(() =>
		{
			if (Math.Abs(canvas.Instance.Zoom - wide / 2) > 0.001) throw new InvalidOperationException($"{wide} became {canvas.Instance.Zoom}");
		});

		await cut.Find("[aria-label=NavMapZoomIn]").ClickAsync();
		var chosen = canvas.Instance.Zoom;
		frame.SetResult([200, 2000]);
		await cut.InvokeAsync(canvas.Instance.FrameResized);
		await Assert.That(canvas.Instance.Zoom).IsEqualTo(chosen).Because("the reader zoomed it");
	}

	[Test]
	public async Task MovingTheViewReadsPlacesOnlyWhenItLeavesThoseRead()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));
		var canvas = cut.FindComponent<MapCanvas>();

		await cut.InvokeAsync(() => canvas.Instance.ViewAt(1_000_000, 1_000_000, 10, 10));
		await Assert.That(_api.CellsAsked).Count().IsEqualTo(1).Because("past the stored places there is nothing to read");

		// The drawing starts a margin of 24 pixels west and north of cell (-20, 20), so cell (0, 0) is 1944 pixels in.
		await cut.InvokeAsync(() => canvas.Instance.ViewAt(1944, 1944, 96, 96));
		await Assert.That(_api.CellsAsked).Count().IsEqualTo(1).Because("the camp's cell is inside what was read");

		await cut.InvokeAsync(() => canvas.Instance.ViewAt(1944 + 18 * 96, 1944, 96, 96));
		await Assert.That(_api.CellsAsked[^1]).IsEqualTo("?level=0&left=17&bottom=-1&right=20&top=2")
			.Because("eighteen cells east is past what was read; the read stops at the stored places' edge");

		await cut.Find("[aria-label=NavMapLevelUp]").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));

		await Assert.That(_api.CellsAsked[^1]).StartsWith("?level=1&");
		await Assert.That(cut.Find(".map-room--place").TextContent.Trim()).IsEqualTo("Lookout");
	}

	[Test]
	public async Task GoingBackToALevelBeforeItsReadReturnsKeepsItsPlaces()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		_api.LevelOneHeld = new TaskCompletionSource();

		// The way up waits on its held read, which returns only once the way down has been taken.
		var up = cut.Find("[aria-label=NavMapLevelUp]").ClickAsync();
		await cut.Find("[aria-label=NavMapLevelDown]").ClickAsync();
		_api.LevelOneHeld.SetResult();
		await up;

		await Assert.That(cut.Find(".map-room--place").TextContent).Contains("Old Mill")
			.Because("the level-1 read returned after going back down, and is dropped");
	}

	[Test]
	public async Task AVisitorStartsOnTheMapsOwnLevelAndStepsUp()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 52));
		cut.WaitForAssertion(() => cut.Find(".map-room"));

		await Assert.That(cut.FindAll(".map-room").Select(room => room.TextContent.Trim())).IsEquivalentTo(["Drain"]);
		await Assert.That(cut.Find("[aria-label=NavMapLevelDown]").HasAttribute("disabled")).IsTrue();

		await cut.Find("[aria-label=NavMapLevelUp]").ClickAsync();

		await Assert.That(cut.FindAll(".map-room").Select(room => room.TextContent.Trim())).IsEquivalentTo(["Grotto"]);
		await Assert.That(cut.Find("[aria-label=NavMapLevelUp]").HasAttribute("disabled")).IsTrue();
	}

	[Test]
	public async Task TheTrailNamesTheRegionsAMapIsInside()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 52));
		cut.WaitForAssertion(() => cut.Find(".map-trail"));

		await Assert.That(cut.FindAll(".map-trail a").Select(link => (link.TextContent, link.GetAttribute("href"))))
			.IsEquivalentTo([("City", "/map/51"), ("Harbour", "/map/50")]);
		await Assert.That(cut.Find(".map-trail [aria-current=page]").TextContent).IsEqualTo("Caves");
	}

	[Test]
	public async Task ARegionIsDrawnOnItsParentAndOpensIt()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 51));
		cut.WaitForAssertion(() => cut.Find("a.map-room--region"));

		var region = cut.Find("a.map-room--region");
		await Assert.That(region.GetAttribute("href")).IsEqualTo("/map/50");
		await Assert.That(region.ClassList).Contains("map-room--here").Because("the sailor stands in a room inside the harbour");
		await Assert.That(region.GetAttribute("aria-label")).IsEqualTo("NavMapRegion(Harbour), NavMapYouAreHere");
		await Assert.That(cut.FindAll(".map-trail")).IsEmpty().Because("the city is inside no other map");
	}

	[Test]
	public async Task WithNoCharacterThePageAsksForOne()
	{
		Arrange(acting: false);

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>();

		cut.WaitForAssertion(() => cut.Find(".kit-empty"));
		await Assert.That(cut.Find(".kit-empty-text").TextContent).IsEqualTo("NavMapNeedsCharacter");
		await Assert.That(cut.Find(".kit-empty-action a").GetAttribute("href")).IsEqualTo("/characters/new");
		await Assert.That(cut.FindAll(".map-tree")).IsEmpty();
	}

	[Test]
	public async Task ChoosingARoomShowsTheWayThereAsOneWalkLine()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("button.map-exit-to"));

		await cut.Find("button.map-exit-to").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-route-command code"));
		await Assert.That(cut.Find(".map-route-command code").TextContent).IsEqualTo("walk North");
		await Assert.That(cut.Find(".map-route-steps").TextContent).Contains("NavMapRouteStep(North, Lighthouse)");
		await Assert.That(cut.FindAll(".map-edge--route")).Count().IsEqualTo(1);
	}

	[Test]
	public async Task WalkThereRunsTheLineAsTheCharacter()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("button.map-exit-to"));
		await cut.Find("button.map-exit-to").ClickAsync();
		cut.WaitForAssertion(() => cut.FindAll(".map-room-actions button").First(button => button.TextContent.Trim() == "NavMapWalkThere"));

		await cut.FindAll(".map-room-actions button").First(button => button.TextContent.Trim() == "NavMapWalkThere").ClickAsync();

		cut.WaitForState(() => _api.Commands.Count > 0);
		await Assert.That(_api.Commands).IsEquivalentTo(["walk North"]);
		await Assert.That(cut.FindAll(".map-route-error")).IsEmpty();
	}

	[Test]
	public async Task AnotherCharacterDoesNotSeeTheLastOnesRoute()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("button.map-exit-to"));
		await cut.Find("button.map-exit-to").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-route-command code"));

		_auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(6, 200, "Diver", ""));
		_auth.ActiveCharacterChanged += Raise.Event<Action>();

		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await Assert.That(cut.FindAll(".map-route-command")).IsEmpty()
			.Because("the way there was the last character's, from where they stood");
	}

	[Test]
	public async Task APictureMapDrawsItsBackdropUnderPins()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 53));
		cut.WaitForAssertion(() => cut.Find(".map-room"));

		await Assert.That(cut.Find("image.map-backdrop").GetAttribute("href")).IsEqualTo("/api/wiki-assets/7/isle.webp");
		await Assert.That(cut.FindAll(".map-room--pin").Select(room => room.TextContent.Trim())).IsEquivalentTo(["Ford"])
			.Because("Saltpans has a size of its own, so it is drawn as an area");
	}

	[Test]
	public async Task OnlyABuilderWhoControlsTheMapMayEditIt()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await Assert.That(cut.Markup).DoesNotContain("NavMapEdit");
		await Assert.That(cut.FindAll(".map-cell")).IsEmpty();
	}

	[Test]
	public async Task DiggingAnEmptyCellRunsTheBuildersCommandsOnApply()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find("button.map-cell[aria-label='NavMapCell(1, 0)']").ClickAsync();
		await cut.Find(".map-builder input").InputAsync("Boathouse");
		await Assert.That(_api.Commands).IsEmpty().Because("no command is sent before Apply");
		await cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapAddToPlan").ClickAsync();

		await Assert.That(cut.FindAll(".map-room").Select(room => room.TextContent.Trim())).Contains("Boathouse")
			.Because("the map shows the plan before it is applied");

		await Click(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review-commands").TextContent).Contains("@open East;e=<Boathouse>,West;w,#10");
		await cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapApply(1)").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-applied"));
		await Assert.That(_api.Commands).IsEquivalentTo(
		[
			"@dig Boathouse",
			"@chzone #90:1793148715366=#55",
			"&MAP`COORDS`X #90:1793148715366=1",
			"&MAP`COORDS`Y #90:1793148715366=0",
			"@open East;e=#90:1793148715366,West;w,#10",
		]);
		await Assert.That(cut.Find(".map-applied-list li").ClassList).Contains("map-applied--done");
	}

	/// <summary>Editing a compass map: a gate stored at (0, 0), a road east of it, and an exit that contradicts that.</summary>
	/// <param name="set">The town's tile set; null for a map without tile pictures.</param>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> EditTownAsync(string? set = null)
	{
		Arrange();
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Compass, null), null,
			[new("#10", "Gate", [0, 0, 0], null) { Editable = true }, new("#11", "Road", null, null) { Editable = true }],
			[new("#20", "East", [], "#10", "#11", null) { Editable = true }, new("#21", "East", [], "#11", "#10", null) { Editable = true }], "#10", false)
		{ CanEdit = true, Tiles = Tiles(set) };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		return cut;
	}

	/// <summary>Opens one of the editor's tabs: Chosen, Items, Land, Seen or Map.</summary>
	private static Task TabAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string tab) =>
		cut.Find($"#map-tab-{tab}").ClickAsync();

	private static Task PressAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll("button").First(button => button.TextContent.Trim() == label).ClickAsync();

	[Test]
	public async Task TwoRoomsOneExitLeadsStraightBetweenAreJoinedByAPlainLine()
	{
		var cut = await EditTownAsync();

		await Assert.That(cut.FindAll("path.map-edge--stray")).IsEmpty().Because("one exit between the two rooms leads its way");
		await Assert.That(cut.FindAll("line.map-edge")).Count().IsEqualTo(1);
	}

	[Test]
	public async Task TwoRoomsNoExitLeadsStraightBetweenAreJoinedByADashedCurve()
	{
		Arrange();
		_api.HarbourNow = new(new("#50", "Cave", MapKinds.Compass, null), null,
			[new("#1", "Mouth", null, null), new("#2", "Fork", null, null), new("#3", "Pool", null, null)],
			[new("#10", "e", [], "#1", "#2", null), new("#11", "e", [], "#2", "#3", null), new("#12", "e", [], "#3", "#1", null)], "#1", false);

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await Assert.That(cut.FindAll("path.map-edge--stray")).Count().IsEqualTo(1);
		await Assert.That(cut.FindAll("line.map-edge")).Count().IsEqualTo(2);
		var numbers = cut.Find("path.map-edge--stray").GetAttribute("d")!.Split(' ').Where(part => part is not ("M" or "Q"))
			.Select(part => double.Parse(part, System.Globalization.CultureInfo.InvariantCulture)).ToList();
		await Assert.That(Math.Abs((numbers[1] + numbers[5]) / 4 + numbers[3] / 2 - numbers[1])).IsGreaterThan(MapLayout.Cell / 2)
			.Because("the curve goes past the room between the two, not under it");
	}

	[Test]
	public async Task ACompassMapsDigLeavesTheRoomToItsExit()
	{
		var cut = await EditTownAsync();
		await PressAsync(cut, "NavMapEdit");
		await cut.Find("button.map-cell[aria-label='NavMapCell(0, 1)']").ClickAsync();
		await cut.Find(".map-builder input").InputAsync("Chapel");
		await PressAsync(cut, "NavMapAddToPlan");
		await PressAsync(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review-commands").TextContent).Contains("@open North;n=<Chapel>,South;s,#10").And.DoesNotContain("MAP`COORDS");
	}

	[Test]
	[Arguments(2, 0, true)]
	[Arguments(2, 1, true)]
	[Arguments(-1, 2, true)]
	[Arguments(-1, 0, false)]
	[Arguments(-1, -1, false)]
	public async Task ARoomDugBesideALargeOneIsDrawnInTheCellChosen(int x, int y, bool stored)
	{
		var cut = await DigOnAsync([new("#10", "Hall", [0, 0, 0], [2, 2]) { Editable = true }], x, y);

		await Assert.That(PlaceOf(cut, "Chapel")).IsEqualTo((x, y));
		await PressAsync(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review-commands").TextContent.Contains("MAP`COORDS")).IsEqualTo(stored);
	}

	[Test]
	[Arguments(0, 0, false)]
	[Arguments(1, 1, true)]
	public async Task TheFirstRoomOfACompassMapIsDrawnInTheCellChosen(int x, int y, bool stored)
	{
		var cut = await DigOnAsync([], x, y);

		await Assert.That(PlaceOf(cut, "Chapel")).IsEqualTo((x, y));
		await PressAsync(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review-commands").TextContent.Contains("MAP`COORDS")).IsEqualTo(stored);
	}

	/// <summary>Plans a room called Chapel in cell (x, y) of a compass map that has <paramref name="rooms"/>.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> DigOnAsync(IReadOnlyList<MapRoomDto> rooms, int x, int y)
	{
		Arrange();
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Compass, null), null, [.. rooms], [], rooms.FirstOrDefault()?.Id, false) { CanEdit = true };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit"));
		await PressAsync(cut, "NavMapEdit");
		await cut.Find($"button.map-cell[aria-label='NavMapCell({x}, {y})']").ClickAsync();
		await cut.Find(".map-builder input").InputAsync("Chapel");
		await PressAsync(cut, "NavMapAddToPlan");
		return cut;
	}

	/// <summary>The cell the map draws the room called <paramref name="name"/> in.</summary>
	private static (int X, int Y) PlaceOf(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string name)
	{
		var canvas = cut.FindComponent<SharpMUSH.Client.Components.Map.MapCanvas>().Instance;
		var spot = canvas.Layout.Spot(canvas.Layout.Rooms.Values.Single(room => room.Room.Name == name));
		return ((int)spot.X, (int)spot.Y);
	}

	[Test]
	public async Task ACompassMapsRoomWithAStoredPlaceMayGoBackToItsExits()
	{
		var cut = await EditTownAsync();
		await PressAsync(cut, "NavMapEdit");
		await cut.FindAll(".map-room").First(room => room.TextContent.Trim() == "Gate").ClickAsync();
		await PressAsync(cut, "NavMapClearPlace");
		await Assert.That(cut.Markup).DoesNotContain("NavMapClearPlace").Because("the room has no place left to clear");
		await PressAsync(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("NavMapPlanUnplace").And.Contains("&MAP`COORDS`X #10=");
	}

	[Test]
	public async Task ADigWhoseWayBackWasNotOpenedFails()
	{
		Arrange();
		_api.OpenReads = "0";
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find("button.map-cell[aria-label='NavMapCell(1, 0)']").ClickAsync();
		await cut.Find(".map-builder input").InputAsync("Boathouse");
		await cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapAddToPlan").ClickAsync();
		await Click(cut, "NavMapReview");

		await cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapApply(1)").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-applied"));
		await Assert.That(cut.Find(".map-applied-list li").ClassList).Contains("map-applied--failed")
			.Because("@open names the exit it made even when the way back could not be opened");
	}

	[Test]
	public async Task TheMapsSettingsJoinThePlan()
	{
		var cut = await EditWorksAsync(authorized: true);

		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings input"));
		await cut.Find(".map-settings input").ChangeAsync("Old works");
		await Click(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("@name #55=Old works");
	}

	/// <summary>How many places the shapes <paramref name="selector"/> finds cover: each place starts a line of its own in them.</summary>
	private static int PlacesIn(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string selector) =>
		cut.FindAll(selector).Sum(shape => shape.GetAttribute("d")!.Count(step => step == 'M'));

	private static MapTilesDto Tiles(string? own) => new(own) { OwnSet = own };

	[Test]
	public async Task APlaceItsTileSetDrawsIsAnOutlineOverThePicture()
	{
		Arrange();
		_api.WildsTiles = Tiles("land/overworld");
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));

		await Assert.That(PlacesIn(cut, ".map-place--pictured")).IsEqualTo(2).Because("the set draws forest and not water");
		await Assert.That(PlacesIn(cut, ".map-place")).IsEqualTo(3);
		await Assert.That(cut.Find("canvas.map-pictures").GetAttribute("aria-hidden")).IsEqualTo("true");
		await Assert.That(_api.PicturesAsked).All(asked => !asked.Contains("tiles=") && !asked.Contains("seed="))
			.Because("the map's own settings are the game's to read");
		await Assert.That(cut.FindAll(".map-box")).IsNotEmpty().And.All(box => box.ClassList.Contains("map-box--pictured"))
			.Because("a filled room would hide the picture of its place");
	}

	[Test]
	public async Task TheFloorsUnderALevelAreDrawnBehindItAndNotReadOut()
	{
		Arrange();
		_api.WildsTiles = Tiles("land/overworld");
		MapPicturesDto Floor(int level, MapPicturesDto? under) => new("land/overworld", level, MapPicturesDto.PictureSide, 1,
			[new("day", "Day", "000000ffffff", null)], "day", [], [new(0, 0, $"/api/map-pictures/{level}.webp")])
		{ Under = under };
		_api.PicturesUnder = Floor(-1, Floor(-2, null));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));

		var canvases = cut.FindAll("canvas.map-pictures");

		await Assert.That(cut.FindComponents<MapPictures>().Select(floor => (floor.Instance.Pictures.Level, floor.Instance.Under))).IsEquivalentTo([(-2, true), (-1, true), (0, false)], TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("the lowest is drawn first");
		await Assert.That(canvases).All(canvas => canvas.GetAttribute("aria-hidden") == "true");
	}

	[Test]
	public async Task ATileSetDrawsAMapOfRoomsAsATownUnderItsPins()
	{
		var cut = await EditTownAsync("land/overworld");
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));

		await Assert.That(_api.PicturesAsked[^1]).Contains("left=-5").And.Contains("right=9").Because("a room is four tiles from the next, with five more past the last");
		await Assert.That(cut.FindAll(".map-room--town.map-room--pin")).Count().IsEqualTo(2);
		await Assert.That(cut.FindAll("line.map-edge--street")).Count().IsEqualTo(1).Because("the picture shows that exit as a street");
	}

	/// <summary>A gate, and an inn of two rooms north of it with a guest in the back room.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> InnAsync(string here = "#10")
	{
		Arrange();
		_api.Buildings = [new("#11", ["#11", "#12"], false, [0, 0, 1, 1])];
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null,
			[
				new("#10", "Gate", [0, 0, 0], null) { Editable = true }, new("#11", "Taproom", [0, 1, 0], null) { Environment = "inside", Editable = true },
				new("#12", "Snug", [0, 2, 0], null) { Environment = "inside", Editable = true, People = ["Mira"], Figures = [new("#90", "Mira")] },
			],
			[new("#20", "North", [], "#10", "#11", null), new("#21", "North", [], "#11", "#12", null)], here, false)
		{ CanEdit = true, Tiles = Tiles("land/overworld") };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		return cut;
	}

	[Test]
	public async Task AMapInsideOpensFromItsPictureAndABuilderChoosesWhatItIsDrawnAs()
	{
		_api.RegionPictures = [new("#60", 128, -64, 32, 48)];
		Arrange();
		_api.HarbourNow = new(new("#50", "Land", MapKinds.Coordinates, null), null, [new("#10", "Gate", [0, 0, 0], null) { Editable = true }], [], "#10", false)
		{
			CanEdit = true,
			Tiles = Tiles("land/overworld"),
			Regions = [new("#60", "Harbour", [2, 0, 0], null) { Editable = true }],
		};
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("a.map-room--pictured"));
		await Assert.That(cut.Find("a.map-room--pictured").GetAttribute("href")).IsEqualTo("/map/60");

		await PressAsync(cut, "NavMapEdit");
		cut.WaitForAssertion(() => cut.Find("button.map-room--region"));
		await cut.Find("button.map-room--region").ClickAsync(new());
		cut.WaitForAssertion(() => cut.FindComponent<MapRegionPicture>());

		await Assert.That(cut.Markup).Contains("NavMapRegionNote").And.Contains("NavMapRegionPictureHelp");
		await Assert.That(cut.FindAll(".map-builder a[href='/map/60']")).Count().IsEqualTo(1);
		await cut.InvokeAsync(() => cut.FindComponent<MapRegionPicture>().FindComponent<MudCheckBox<bool>>().Instance.ValueChanged.InvokeAsync(false));
		cut.WaitForAssertion(() => { if (!_api.PicturesAsked[^1].Contains("none")) throw new InvalidOperationException(_api.PicturesAsked[^1]); });
		await Assert.That(cut.Markup).DoesNotContain("NavMapRegionPictureHelp").Because("there is nothing to choose for one without a picture");
	}

	private static string Rooms(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) => string.Join(' ', cut.FindAll("button.map-room").Select(room => room.GetAttribute("aria-label")!.Split(',')[0]).Order());

	[Test]
	public async Task UnderARoofOnlyTheRoomTheDoorLeadsToIsShownWithEveryoneInside()
	{
		var cut = await InnAsync();

		cut.WaitForAssertion(() => { if (Rooms(cut) != "Gate Taproom") throw new InvalidOperationException(Rooms(cut)); });
		await Assert.That(cut.FindAll("button.map-room").Single(room => room.GetAttribute("aria-label")!.StartsWith("Taproom")).GetAttribute("aria-label")).Contains("NavMapPeopleCount(1)");
	}

	[Test]
	public async Task ChoosingABuildingTakesItsRoofOffAndChoosingTheStreetPutsItBack()
	{
		var cut = await InnAsync();
		cut.WaitForAssertion(() => { if (Rooms(cut) != "Gate Taproom") throw new InvalidOperationException(Rooms(cut)); });

		await cut.FindAll("button.map-room").First(room => room.GetAttribute("aria-label")!.StartsWith("Taproom")).ClickAsync();
		cut.WaitForAssertion(() => { if (Rooms(cut) != "Gate Snug Taproom") throw new InvalidOperationException(Rooms(cut)); });
		await Assert.That(_api.PicturesAsked[^1]).Contains("open=%2311");

		await cut.FindAll("button.map-room").First(room => room.GetAttribute("aria-label")!.StartsWith("Gate")).ClickAsync();
		cut.WaitForAssertion(() => { if (Rooms(cut) != "Gate Taproom") throw new InvalidOperationException(Rooms(cut)); });
	}

	[Test]
	public async Task ABuilderSeesEveryRoomOfEveryBuilding()
	{
		var cut = await InnAsync();
		await PressAsync(cut, "NavMapEdit");

		cut.WaitForAssertion(() => { if (!_api.PicturesAsked[^1].Contains("open=all")) throw new InvalidOperationException("not asked yet"); });
		await Assert.That(Rooms(cut)).IsEqualTo("Gate Snug Taproom");
	}

	[Test]
	public async Task StairsShowTheRoomTheyLeadToOnItsLevel()
	{
		Arrange();
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null, [new("#10", "Gate", [0, 0, 0], null), new("#11", "Loft", [0, 0, 1], null), new("#12", "Cellar", [0, 0, -1], null)],
			[new("#20", "Up", [], "#10", "#11", null), new("#21", "Down", [], "#11", "#10", null), new("#22", "Down", [], "#10", "#12", null)], "#10", false)
		{ Tiles = Tiles("land/overworld") };
		_api.StairsOf = level => level switch { 0 => [new("#10", "#12", false), new("#10", "#11", true, 1, 1)], 1 => [new("#11", "#10", false, 1, 1)], _ => [] };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-stair"));

		await Assert.That(cut.FindAll(".map-stair").Select(stair => stair.GetAttribute("aria-label"))).IsEquivalentTo(["NavMapStairsDown(Cellar)", "NavMapStairsUp(Loft)"]);
		// The place 1, 1 is a tile of 24 units east and north of the middle of the room, which is at 48, -48.
		await Assert.That(cut.FindAll(".map-stair")[1].GetAttribute("style")!).Contains("calc((60 - var(--map-left))").And.Contains("calc((-84 - var(--map-top))");

		await cut.FindAll(".map-stair")[1].ClickAsync();

		cut.WaitForAssertion(() => cut.Find("button.map-room--selected[data-room-id='#11']"));
		cut.WaitForAssertion(() => cut.Find(".map-stair[data-stair='#11']"));
		await Assert.That(cut.FindAll("button.map-room")).Count().IsEqualTo(1).Because("only the loft is on that level");
	}

	[Test]
	public async Task AnExitTheTownHasNoStreetForKeepsItsLine()
	{
		Arrange();
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null, [new("#10", "Gate", [0, 0, 0], null), new("#11", "Road", [2, 0, 0], null)],
			[new("#20", "Ladder", [], "#10", "#11", null), new("#21", "Ladder", [], "#11", "#10", null)], "#10", false)
		{ Tiles = Tiles("land/overworld") };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));

		await Assert.That(cut.FindAll("line.map-edge")).Count().IsEqualTo(1);
		await Assert.That(cut.FindAll("line.map-edge--street")).IsEmpty();
	}

	[Test]
	public async Task AnExitNamedForAnotherDirectionThanItLeadsKeepsItsLine()
	{
		Arrange();
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null, [new("#10", "Gate", [0, 0, 0], null), new("#11", "Road", [1, 0, 0], null)],
			[new("#20", "North", [], "#10", "#11", null), new("#21", "South", [], "#11", "#10", null)], "#10", false)
		{ Tiles = Tiles("land/overworld") };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--town"));

		await Assert.That(cut.FindAll("line.map-edge")).Count().IsEqualTo(1);
		await Assert.That(cut.FindAll("line.map-edge--street")).IsEmpty();
	}

	[Test]
	public async Task TheTownIsHiddenWhileThePlanMovesARoom()
	{
		var cut = await EditTownAsync("land/overworld");
		await PressAsync(cut, "NavMapEdit");
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Assert.That(cut.Markup).DoesNotContain("NavMapTownLater").Because("nothing is planned yet");
		await cut.FindAll("button.map-room").First(room => room.TextContent.Contains("Gate")).ClickAsync();

		await PressAsync(cut, "NavMapClearPlace");

		await Assert.That(cut.FindAll("canvas.map-pictures")).IsEmpty();
		await Assert.That(cut.FindAll(".map-room--town")).IsEmpty();
		await Assert.That(cut.Find(".map-sheet .map-note").TextContent).IsEqualTo("NavMapTownLater");
	}

	[Test]
	public async Task RoomsOutsideThePicturesAreDrawnWithTheirLines()
	{
		Arrange();
		_api.HarbourNow = new(new("#50", "Town", MapKinds.Coordinates, null), null,
			[new("#10", "Gate", [0, 0, 0], null), new("#11", "Road", [1, 0, 0], null), new("#12", "Mile End", [20, 0, 0], null)],
			[new("#20", "East", [], "#10", "#11", null), new("#21", "West", [], "#11", "#10", null), new("#22", "East", [], "#11", "#12", null), new("#23", "West", [], "#12", "#11", null)], "#10", false)
		{ Tiles = Tiles("land/overworld") };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));

		await Assert.That(cut.FindAll(".map-room--town").Select(room => room.TextContent.Trim())).IsEquivalentTo(["Gate", "Road"]);
		await Assert.That(cut.FindAll("line.map-edge")).Count().IsEqualTo(2);
		await Assert.That(cut.FindAll("line.map-edge--street")).Count().IsEqualTo(1).Because("the street to the far room ends with the pictures");
	}

	[Test]
	public async Task ABuilderChoosesWhatARoomIsDrawnAsAndSeesItBeforeItIsApplied()
	{
		var cut = await EditTownAsync("land/overworld");
		await PressAsync(cut, "NavMapEdit");
		await cut.FindAll("button.map-room").First(room => room.TextContent.Contains("Road")).ClickAsync();
		cut.WaitForAssertion(() => cut.FindComponent<MapRoomTile>().FindComponent<MapTileChoice>());

		await cut.InvokeAsync(() => cut.FindComponent<MapTileChoice>().Instance.ValueChanged.InvokeAsync("woods"));

		cut.WaitForAssertion(() =>
		{
			if (!Uri.UnescapeDataString(_api.PicturesAsked[^1]).Contains("rooms={\"#11\":\"woods\"}")) throw new InvalidOperationException("not asked yet");
		});
		await PressAsync(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`TILE #11=woods");
	}

	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> EditRoadAsync(string? set)
	{
		var cut = await EditTownAsync(set);
		await PressAsync(cut, "NavMapEdit");
		await cut.FindAll("button.map-room").First(room => room.TextContent.Contains("Road")).ClickAsync();
		cut.WaitForAssertion(() => cut.FindComponent<MapRoomType>());
		return cut;
	}

	[Test]
	public async Task ATypeThatWasTypedJoinsThePlanWhenTheListCloses()
	{
		var cut = await EditRoadAsync("land/overworld");
		var field = cut.FindComponent<MapRoomType>().FindComponent<MudAutocomplete<string>>();

		await field.Find("input").InputAsync("gr");
		await field.Find("input").InputAsync("grotto");
		await Assert.That(cut.FindComponent<MapBuilder>().Instance.Plan.Changes.Count).IsEqualTo(0).Because("it is still being typed");
		await field.InvokeAsync(() => field.Instance.CloseMenuAsync());
		await field.Find("input").BlurAsync(new());

		await PressAsync(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&ENVIRONMENT #11=grotto");
	}

	[Test]
	public async Task EnterRightAfterTypingTakesTheWholeText()
	{
		var cut = await EditRoadAsync("land/overworld");
		var field = cut.FindComponent<MapRoomType>().FindComponent<MudAutocomplete<string>>();

		await field.Find("input").FocusAsync(new());
		await field.Find("input").InputAsync("grot");
		await field.InvokeAsync(() => field.Instance.OpenMenuAsync());
		await Assert.That(field.Instance.Open).IsTrue();
		// Enter comes before any timer the field starts from here on has run out.
		((SkippedTime)Services.GetRequiredService<TimeProvider>()).Stopped = true;
		await field.Find("input").InputAsync("grotto");
		await field.Find("input").KeyUpAsync(Key.Enter);

		await PressAsync(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&ENVIRONMENT #11=grotto");
	}

	[Test]
	public async Task ATypeChosenFromTheListJoinsThePlan()
	{
		var cut = await EditRoadAsync("land/overworld");
		var field = cut.FindComponent<MapRoomType>().FindComponent<MudAutocomplete<string>>();

		await Assert.That((await field.Instance.SearchFunc!("", default)!).ToList()).IsEquivalentTo(StandardTypes.All.Where(type => !type.Landmark).Select(type => type.Name));
		await field.InvokeAsync(() => field.Instance.SelectOptionAsync("forest"));

		await PressAsync(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&ENVIRONMENT #11=forest");
	}

	[Test]
	public async Task ALandmarkIsChosenBesideTheTerrain()
	{
		var cut = await EditRoadAsync("land/overworld");
		var field = cut.FindComponents<MapRoomType>().Single(type => type.Instance.Landmark).FindComponent<MudAutocomplete<string>>();

		await Assert.That((await field.Instance.SearchFunc!("", default)!).ToList()).IsEquivalentTo(StandardTypes.All.Where(type => type.Landmark).Select(type => type.Name));
		await field.InvokeAsync(() => field.Instance.SelectOptionAsync("inn"));

		await PressAsync(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`LANDMARK #11=inn").And.DoesNotContain("&ENVIRONMENT");
	}

	[Test]
	[Arguments("land/overworld", true)]
	[Arguments(null, false)]
	public async Task TheHelpBesideTheRoomTypeSaysWhatTheTileSetDoesWithIt(string? set, bool drawn)
	{
		var cut = await EditRoadAsync(set);

		cut.WaitForAssertion(() =>
		{
			if (cut.Find("#map-room-type-help").TextContent.Contains("NavMapRoomTypeDrawn") != drawn) throw new InvalidOperationException("the tile set is not read yet");
		});
		await Assert.That(cut.Find("#map-room-type-help").TextContent).Contains(drawn ? "NavMapRoomTypeListSet" : "NavMapRoomTypeList");
		await Assert.That(cut.Find(".map-room-type input").GetAttribute("aria-describedby")).Contains("map-room-type-help");
	}

	[Test]
	public async Task TileSetsAreListedByTheirScale()
	{
		_api.TileSets = [WorldMapApiHandler.Overworld with { Scale = "overworld" }, WorldMapApiHandler.Overworld with { Key = "land/house", Name = "House", Scale = "room", Rooms = true, Layout = TileLayouts.Indoors }];
		var cut = await EditTownAsync();
		await PressAsync(cut, "NavMapEdit");
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));

		IEnumerable<string> Sets() => cut.FindAll(".map-settings-set").Where(button => button.QuerySelector("img") is not null).Select(button => button.TextContent.Trim());
		await Assert.That(string.Concat(Sets())).Contains("NavMapScaleoverworld").And.Contains("NavMapScaleIndoors");
		await cut.FindAll("[aria-label=NavMapScale] button").Single(button => button.TextContent.Trim() == "NavMapScaleroom").ClickAsync();

		await Assert.That(Sets().Single()).StartsWith("House");
	}

	[Test]
	public async Task ATileSetThatDrawsNoRoomsIsNotOfferedToAMapOfRooms()
	{
		_api.TileSets = [WorldMapApiHandler.Overworld, WorldMapApiHandler.Overworld with { Key = "stars/chart", Name = "Chart", Rooms = false }];
		var cut = await EditTownAsync();
		await PressAsync(cut, "NavMapEdit");
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));

		await Assert.That(cut.Markup).Contains("NavMapTilesRoomsHelp");
		await Assert.That(cut.FindAll(".map-settings-set").Select(button => button.TextContent.Trim())).IsEquivalentTo(["NavMapTilesPlain", "Overworld"]);
	}

	[Test]
	public async Task ABuilderChoosesTheStreetAnExitIsDrawnAs()
	{
		_api.TileSets = [Streets(aroundRooms: false)];
		var cut = await EditRoadAsync("land/overworld");
		cut.WaitForAssertion(() => cut.FindComponent<MapStreets>().Find("h4"));

		var choice = cut.FindComponent<MapStreets>().FindComponents<MudSelect<string>>()[0];
		await cut.InvokeAsync(() => choice.Instance.ValueChanged.InvokeAsync("alley"));
		await Click(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("&ENVIRONMENT #21=alley").Because("#21 is the exit of the room that is selected");
	}

	[Test]
	public async Task ASetThatDrawsTheInsideOfABuildingOffersNoStreets()
	{
		_api.TileSets = [Streets(aroundRooms: true)];
		var cut = await EditRoadAsync("land/overworld");
		cut.WaitForAssertion(() =>
		{
			if (!cut.Find("#map-room-type-help").TextContent.Contains("NavMapRoomTypeDrawn")) throw new InvalidOperationException("the tile set is not read yet");
		});

		await Assert.That(cut.FindComponent<MapStreets>().FindAll("h4")).IsEmpty();
	}

	[Test]
	public async Task ABuilderSeesRoomsFurtherApartBeforeApplyingIt()
	{
		var cut = await EditTownAsync("land/overworld");
		await PressAsync(cut, "NavMapEdit");
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));

		var spacing = cut.FindComponent<MapSettings>().FindComponents<MudSelect<int>>().Single(select => select.Instance.Label == "NavMapSpacing");
		await Assert.That(spacing.Instance.Value).IsEqualTo(TileRoomsSpec.Spacing);
		await cut.InvokeAsync(() => spacing.Instance.ValueChanged.InvokeAsync(6));

		cut.WaitForState(() => _api.PicturesAsked[^1].Contains("spacing=6"));
		await Click(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`SPACING #50=6");
	}

	[Test]
	public async Task ABuilderChoosesBendsForARoomAndSeesThemBeforeApplying()
	{
		_api.TileSets = [Streets(aroundRooms: false)];
		var cut = await EditRoadAsync("land/overworld");
		cut.WaitForAssertion(() => cut.FindComponent<MapStreetShape>().FindComponent<MudSelect<string>>());

		var choice = cut.FindComponent<MapStreetShape>().FindComponent<MudSelect<string>>();
		await Assert.That(choice.Instance.Value).IsEqualTo("").Because("the room has the shape the map has");
		await cut.InvokeAsync(() => choice.Instance.ValueChanged.InvokeAsync(StreetShapes.Bending));

		cut.WaitForState(() => _api.PicturesAsked[^1].Contains("streets"));
		await Click(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("=bending").And.Contains("NavMapPlanRoomStreetsBending");
	}

	[Test]
	public async Task ABuilderChoosesBendsForTheWholeMap()
	{
		_api.TileSets = [Streets(aroundRooms: false)];
		var cut = await EditTownAsync("land/overworld");
		await PressAsync(cut, "NavMapEdit");
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.FindComponent<MapSettings>().FindComponent<MapStreetShape>().FindComponent<MudSelect<string>>());

		var choice = cut.FindComponent<MapSettings>().FindComponent<MapStreetShape>().FindComponent<MudSelect<string>>();
		await Assert.That(choice.Instance.Value).IsEqualTo(StreetShapes.Straight);
		await cut.InvokeAsync(() => choice.Instance.ValueChanged.InvokeAsync(StreetShapes.Bending));
		await Click(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`STREETS #50=bending");
	}

	private static TileMapSummaryDto Streets(bool aroundRooms) => WorldMapApiHandler.Overworld with
	{
		Grounds = [new("grass", ["grass"]) { AroundRooms = aroundRooms }, new("road", ["road"]) { Way = true }, new("alley", ["alley"]) { Way = true }],
	};

	[Test]
	public async Task TheMapMakesRoomForPicturesThatStandOutPastItsLand()
	{
		Arrange();
		_api.WildsTiles = Tiles("land/overworld");
		var plain = Box(null);
		var tall = Box([-400, -400, 400, 400]);

		await Assert.That(tall.Left).IsLessThan(plain.Left);
		await Assert.That(tall.Top).IsLessThan(plain.Top);
		await Assert.That(tall.Width).IsGreaterThan(plain.Width);
		await Assert.That(tall.Height).IsGreaterThan(plain.Height);

		(double Left, double Top, double Width, double Height) Box(IReadOnlyList<int>? reach)
		{
			_api.PicturesReach = reach;
			var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
			cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
			var box = cut.Find("svg.map-svg").GetAttribute("viewBox")!.Split(' ').Select(number => double.Parse(number, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
			return (box[0], box[1], box[2], box[3]);
		}
	}

	[Test]
	public async Task AMapWithNoTileSetAsksForNoPictures()
	{
		Arrange();
		_api.WildsTiles = Tiles(null);
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));

		await Assert.That(cut.FindAll("canvas.map-pictures")).IsEmpty();
		await Assert.That(_api.PicturesAsked).IsEmpty();
	}

	[Test]
	public async Task ABuilderSeesATileSetAndANewLookBeforeApplyingThem()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles(null));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));

		await Assert.That(cut.Find(".map-settings-set[aria-pressed=true]").TextContent).Contains("NavMapTilesPlain");
		await cut.FindAll(".map-settings-set").First(button => button.TextContent.Contains("Overworld")).ClickAsync();
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Assert.That(_api.PicturesAsked[^1]).Contains("tiles=land%2Foverworld");

		await cut.FindAll(".map-settings button").First(button => button.TextContent.Trim() == "NavMapNewLook").ClickAsync();
		cut.WaitForState(() => _api.PicturesAsked[^1].Contains("seed="));
		await Click(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`TILES #59=land/overworld");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`SEED #59=");
	}

	[Test]
	public async Task ABuilderGivesTheLevelOnShowATileSetOfItsOwn()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, new(null) { OwnLevelSets = [new(1, "land/overworld")], LevelSets = [new(1, "land/overworld")] });
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));
		await Assert.That(_api.PicturesAsked).IsEmpty().Because("the level on show has no set");
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));

		var scope = cut.FindComponents<MudSelect<bool>>().Single();
		await cut.InvokeAsync(() => scope.Instance.ValueChanged.InvokeAsync(true));
		await Assert.That(cut.Find(".map-settings-set[aria-pressed=true]").TextContent).Contains("NavMapTilesAsMap");
		await cut.FindAll(".map-settings-set").First(button => button.TextContent.Contains("Overworld")).ClickAsync();
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Assert.That(_api.PicturesAsked[^1]).Contains("tiles=land%2Foverworld");
		await Click(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`LEVEL`0`TILES #59=land/overworld");
	}

	[Test]
	public async Task TileSetsForTheGamesGenreHaveAHeadingOfTheirOwn()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles(null));
		_api.TileSets = [WorldMapApiHandler.Overworld with { Key = "stars/chart", Name = "Chart", SuitsGame = true }, WorldMapApiHandler.Overworld];
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));

		await Assert.That(cut.Find(".map-settings-sets[aria-label=NavMapTilesSuited]").TextContent.Trim()).IsEqualTo("Chart");
		await Assert.That(cut.Find(".map-settings-sets[aria-label=NavMapTilesOther]").TextContent.Trim()).IsEqualTo("Overworld");
	}

	[Test]
	public async Task ABuilderMakesAPaletteOfTheirOwnAndTakesItAwayAgain()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld"));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Press("NavMapEdit");
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));
		var name = cut.FindAll(".map-settings label").First(label => label.TextContent.Contains("NavMapPaletteName")).GetAttribute("for");

		await cut.Find($"#{name}").InputAsync("Night");
		await Assert.That(Button("NavMapPaletteNew").HasAttribute("disabled")).IsTrue().Because("the set has a palette of that name");
		await cut.Find($"#{name}").InputAsync("Blood Moon!");
		await Press("NavMapPaletteNew");
		cut.WaitForAssertion(() => cut.Find(".map-palette"));
		await cut.FindAll(".map-palette input[type=range]")[0].ChangeAsync("-30");
		await Press("NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`PALETTE`BLOOD-MOON #59={\"name\":\"Blood Moon!\",\"brightness\":-30}");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`PALETTE #59=blood-moon");

		AngleSharp.Dom.IElement Button(string label) => cut.FindAll("button").First(button => button.TextContent.Trim() == label);
		Task Press(string label) => Button(label).ClickAsync();
	}

	[Test]
	public async Task UndoingAPaletteEditPutsTheColoursBackOnTheMap()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld"));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Press(cut, "NavMapEdit");
		var before = cut.FindComponent<MapCanvas>().Instance.Palette;
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));
		var name = cut.FindAll(".map-settings label").First(label => label.TextContent.Contains("NavMapPaletteName")).GetAttribute("for");
		await cut.Find($"#{name}").InputAsync("Blood Moon!");
		await Press(cut, "NavMapPaletteNew");
		cut.WaitForAssertion(() => cut.Find(".map-palette"));
		await cut.FindAll(".map-palette input[type=range]")[0].ChangeAsync("-30");
		await Assert.That(cut.FindComponent<MapCanvas>().Instance.Palette).IsNotEqualTo(before);

		for (var undo = Undo(); !undo.HasAttribute("disabled"); undo = Undo()) await undo.ClickAsync();

		await Assert.That(cut.FindComponent<MapCanvas>().Instance.Palette).IsEqualTo(before);

		AngleSharp.Dom.IElement Undo() => cut.Find("[aria-label=NavMapUndo]");
	}

	[Test]
	public async Task APaletteThatCannotBeReadSaysWhy()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld") with { OwnPalettes = [new("dusk", "{\"hue\":900}")] });
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await TabAsync(cut, "Map");

		cut.WaitForAssertion(() => cut.FindAll(".map-builder-warning").First(warning => warning.TextContent.Contains("NavMapPaletteUnread")));
	}

	[Test]
	public async Task ABuilderPutsLightOnTheMapSeesItAndMayTakeItAwayAgain()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld"));
		var cut = await SettingsAsync();
		var name = cut.FindAll(".map-settings label").First(label => label.TextContent.Contains("NavMapEffectName")).GetAttribute("for");

		await cut.Find($"#{name}").InputAsync("Torch Light");
		await Press(cut, "NavMapEffectNew");
		cut.WaitForAssertion(() => cut.Find("input[name=effect-reach]"));
		await cut.FindAll(".map-effect-type").First(type => type.TextContent == "forest").ClickAsync();
		await cut.Find("input[name=effect-reach]").InputAsync("4.5");
		cut.WaitForAssertion(() =>
		{
			if (!_api.EffectsTried.Any(tried => tried.Effects["torch-light"].Contains("\"reach\":4.5"))) throw new InvalidOperationException("not tried yet");
		});
		await cut.Find("input[name=effect-reach]").ChangeAsync("5");
		await Press(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`EFFECT`TORCH-LIGHT #59={\"kind\":\"light\",\"name\":\"Torch Light\",\"on\":\"forest\",\"reach\":5}");

		await BackToSettingsAsync(cut);
		await cut.FindAll(".map-builder-row").First(row => row.TextContent.Contains("Torch Light")).QuerySelector("button")!.ClickAsync();
		await Press(cut, "NavMapEffectDelete");
		await Assert.That(cut.FindAll("input[name=effect-reach]")).IsEmpty();
	}

	[Test]
	public async Task ABuilderTurnsTheWindOfWeather()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld") with { OwnEffects = [new("shower", """{"kind":"rain"}""")] });
		var cut = await SettingsAsync();
		await cut.FindAll(".map-builder-row").First(row => row.TextContent.Contains("NavMapEffectRain")).QuerySelector("button")!.ClickAsync();

		await Assert.That(cut.Find("input[name=effect-wind]").GetAttribute("value")).IsEqualTo("15").Because("rain has a wind of its own");
		await cut.FindAll(".map-effect-type").First(type => type.TextContent == "forest").ClickAsync();
		await cut.Find("input[name=effect-wind]").ChangeAsync("-60");
		await Press(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`EFFECT`SHOWER #59={\"kind\":\"rain\",\"on\":\"forest\",\"wind\":-60}");
	}

	[Test]
	public async Task ABuilderPutsGroundPastTheEdgeAndSeesItInThePictures()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld") with { OwnEffects = [new("rim", """{"kind":"edge","ground":"forest"}""")] });
		var cut = await SettingsAsync();
		await Assert.That(_api.PicturesAsked[^1]).DoesNotContain("edge=").Because("the map has it already");
		await cut.FindAll(".map-builder-row").First(row => row.TextContent.Contains("NavMapEffectEdge")).QuerySelector("button")!.ClickAsync();

		await cut.Find("input[name=effect-reach]").ChangeAsync("6");

		cut.WaitForAssertion(() =>
		{
			if (!Uri.UnescapeDataString(_api.PicturesAsked[^1]).Contains("""edge={"kind":"edge","ground":"forest","reach":6}""")) throw new InvalidOperationException("not asked yet");
		});
		await Press(cut, "NavMapEffectDelete");
		cut.WaitForAssertion(() =>
		{
			if (!_api.PicturesAsked[^1].Contains("edge=none")) throw new InvalidOperationException("not asked yet");
		});
	}

	[Test]
	public async Task EffectsAreTriedOnTheNewLookABuilderIsTrying()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld") with { InheritedEffects = [new("mist", """{"kind":"fog"}""")] });
		var cut = await SettingsAsync();
		await Press(cut, "NavMapEffectLeaveOut");
		cut.WaitForState(() => _api.EffectsTried.Count > 0);
		await Assert.That(_api.EffectsTried[^1].Seed).IsNull();

		await Press(cut, "NavMapNewLook");

		cut.WaitForState(() => _api.EffectsTried[^1].Seed is not null);
		await Assert.That(_api.PicturesAsked[^1]).Contains($"seed={_api.EffectsTried[^1].Seed}");
	}

	[Test]
	public async Task AnEffectOfTheMapAroundCanBeLeftOutAndPutBack()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld") with { InheritedEffects = [new("mist", """{"kind":"fog","name":"Sea mist"}""")] });
		var cut = await SettingsAsync();

		await Press(cut, "NavMapEffectLeaveOut");
		await Press(cut, "NavMapReview");
		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`EFFECT`MIST #59=none");

		await BackToSettingsAsync(cut);
		await Press(cut, "NavMapEffectPutBack");
		cut.WaitForAssertion(() => cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEffectLeaveOut"));
	}

	[Test]
	public async Task AnEffectThatCannotBeReadSaysWhyAndSoftcodeIsEditedAsText()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld") with { OwnEffects = [new("bad", """{"kind":"frogs"}"""), new("night", "u(me/night)")] });
		var cut = await SettingsAsync();

		cut.WaitForAssertion(() => cut.FindAll(".map-builder-warning").First(warning => warning.TextContent.Contains("NavMapEffectUnread")));
		var night = cut.FindAll(".map-builder-row").First(row => row.TextContent.Contains("night") && row.TextContent.Contains("NavMapEffectCode"));
		await night.QuerySelector("button")!.ClickAsync();
		await Assert.That(cut.Find(".map-palette textarea").GetAttribute("value")).IsEqualTo("u(me/night)");
	}

	[Test]
	public async Task AKindFromAPackageIsOfferedWithItsOwnSettingsAndAPackagesEffectsCanBeLeftOut()
	{
		Arrange();
		_api.EffectKinds = [new("spring/petals", MapEffectGround.Anywhere, [MapField.Number("strength", 0, 100, 70), MapField.Number("pace", 1, 3, 1) with { Name = "Pace" }], [new(SharpMUSH.Library.Maps.MapDrawing.Particles) { From = new Dictionary<string, string> { ["fall"] = "pace" } }]) { Name = "Cherry blossom" }];
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld") with { OwnEffects = [new("fall", """{"kind":"spring/petals"}""")], PackageEffects = ["tides"] });
		var cut = await SettingsAsync();

		cut.WaitForAssertion(() => cut.FindAll(".map-builder-row").First(row => row.TextContent.Contains("Cherry blossom")));
		await cut.FindAll(".map-builder-row").First(row => row.TextContent.Contains("Cherry blossom")).QuerySelector("button")!.ClickAsync();
		await cut.Find("input[name=effect-pace]").ChangeAsync("2");
		var tides = cut.FindAll(".map-builder-row").First(row => row.TextContent.Contains("NavMapEffectPackage"));
		await Assert.That(tides.TextContent).Contains("tides");
		await tides.QuerySelector("button")!.ClickAsync();
		await Press(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review").TextContent).Contains("&MAP`EFFECT`FALL #59={\"kind\":\"spring/petals\",\"pace\":2}").And.Contains("&MAP`EFFECT`TIDES #59=none");
	}

	/// <summary>The wilds with the builder's settings open.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> SettingsAsync()
	{
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Press(cut, "NavMapEdit");
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find("#map-effects-title"));
		return cut;
	}

	/// <summary>From the review back to the settings.</summary>
	private static async Task BackToSettingsAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut)
	{
		await Press(cut, "NavMapBackToMap");
		if (cut.FindAll("#map-effects-title").Count == 0) await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find("#map-effects-title"));
	}

	private static Task Press(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll("button").First(button => button.TextContent.Trim() == label).ClickAsync();

	[Test]
	public async Task PicturesThatArriveAfterPlainDrawingIsChosenAreDropped()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles, _api.PicturesHeld) = (true, Tiles(null), new());
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings-set img"));
		await cut.FindAll(".map-settings-set").First(button => button.TextContent.Contains("Overworld")).ClickAsync();
		cut.WaitForState(() => _api.PicturesAsked.Count == 1);

		await cut.FindAll(".map-settings-set").First(button => button.TextContent.Contains("NavMapTilesPlain")).ClickAsync();
		_api.PicturesHeld.SetResult();

		await Assert.ThrowsAsync<Bunit.Extensions.WaitForHelpers.WaitForFailedException>(() =>
			cut.WaitForElementAsync("canvas.map-pictures", TimeSpan.FromMilliseconds(300)));
	}

	[Test]
	public async Task AMapNameThatNameWouldEvaluateIsRefused()
	{
		var cut = await EditWorksAsync(authorized: true);

		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find(".map-settings input"));
		await cut.Find(".map-settings input").ChangeAsync("Harbour [West]");

		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)")
			.Because("@name evaluates its name, so [West] would be stored as something else");
		await Assert.That(cut.Find(".map-settings").TextContent).Contains("NavMapMapNameCharacter");
	}

	[Test]
	public async Task ABuilderNamesHidesAndPaintsAPlaceOfAWorldMap()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find(".map-room--place").ClickAsync();

		await Assert.That(cut.Find("#map-place-title").TextContent).IsEqualTo("NavMapPlaceAt(0, 1)");
		await Assert.That(cut.Find(".map-builder input").GetAttribute("value")).IsEqualTo("Old Mill");
		await cut.Find(".map-builder input").ChangeAsync("Mill ruins");
		await Click(cut, "NavMapHidePlace");
		await TabAsync(cut, "Land");
		await Click(cut, "NavMapPaint");
		await Click(cut, "NavMapReview");

		await Assert.That(cut.FindAll(".map-review-commands").Select(commands => commands.TextContent)).IsEquivalentTo(
		[
			"@world/place #59/0,1,0=Mill ruins",
			"""@world/data/merge #59/0,1,0={"render":{"hidden":true}}""",
			"@world/paint #59/0,1,0=forest",
		]).Because("the paint box starts on the place chosen, with its terrain");
	}

	[Test]
	public async Task ACharacterIsShownWhichPlacesTheyHaveNotSeenAndWhichAreOutOfView()
	{
		Arrange();
		_api.WildsExplored = new([new(3, -2, 2), new(2, 0, 0)], [new(1, 0, 0), new(0, 0, 0)]);
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));

		await Assert.That(cut.Find(".map-unexplored").GetAttribute("d")!.Count(letter => letter == 'M')).IsEqualTo(2).Because("a row of places is one shape");
		await Assert.That(cut.FindAll(".map-remembered").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".map-outside").GetAttribute("d")).IsEqualTo("").Because("none of them is on the edge of the map");
		await Assert.That(cut.Find(".map-legend").TextContent).Contains("NavMapUnexplored").And.Contains("NavMapRemembered");

		await cut.Find(".map-room--place").ClickAsync();
		await Assert.That(cut.Find(".map-place-remembered").TextContent).IsEqualTo("NavMapRememberedHere");
		await cut.InvokeAsync(() => cut.FindComponent<MapCanvas>().Instance.OnSelect.InvokeAsync("#85"));
		await Assert.That(cut.Find(".map-room-body .map-place-remembered").TextContent).IsEqualTo("NavMapRememberedHere").Because("a room out of view says so too");
	}

	[Test]
	public async Task AMapThatShowsAllItsPlacesSaysNothingOfExploring()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");

		await Assert.That(cut.FindAll(".map-unexplored, .map-remembered, #map-seen-title")).IsEmpty();
		await Assert.That(cut.FindAll("#map-tab-Seen")).IsEmpty();
	}

	[Test]
	public async Task ABuilderShadesAndChangesWhatACharacterHasSeen()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsExplore) = (true, 3);
		(_api.WildsMarks[""], _api.WildsMarks["Ash"]) = (new([]), new([new(0, 0, 1)]));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");
		await TabAsync(cut, "Seen");
		await Assert.That(cut.FindAll(".map-unexplored")).IsEmpty();

		async Task Name(string name)
		{
			var field = cut.FindComponents<MudBlazor.MudTextField<string>>().Single(each => each.Instance.Label == "NavMapSeenCharacter");
			await cut.InvokeAsync(() => field.Instance.ValueChanged.InvokeAsync(name));
		}
		bool Unseen(int x, int y) => cut.FindComponent<MapCanvas>().Instance.Explored!.Unexplored.Any(run => run.Y == y && x >= run.From && x <= run.To);

		await Name("Ash");
		var shade = cut.FindComponents<MudBlazor.MudCheckBox<bool>>().Single(field => field.Instance.Label!.StartsWith("NavMapSeenShade", StringComparison.Ordinal));
		await shade.Find("input").ChangeAsync(true);
		cut.WaitForAssertion(() => cut.Find(".map-unexplored--shaded"));
		await Assert.That((Unseen(1, 0), Unseen(2, 0))).IsEqualTo((false, true));

		await Press(cut, "NavMapSeenMark");
		await Assert.That(cut.FindAll(".map-unexplored")).IsEmpty().Because("the plan marks the whole map as seen");
		await Assert.That(await CommandsAsync(cut)).IsEquivalentTo(["@world/reveal #59=Ash"]);
		await Press(cut, "NavMapBackToMap");

		await Name("Nobody");
		cut.WaitForAssertion(() => { if (!cut.Markup.Contains("NavMapSeenNoOne")) throw new InvalidOperationException("The field does not say there is no such character."); });
		await Assert.That(cut.FindAll("section[aria-labelledby=map-seen-title] button").Where(button => button.TextContent.Contains("NavMapSeen"))
			.All(button => button.HasAttribute("disabled"))).IsTrue().Because("nothing can be marked for a character who does not exist");
	}

	[Test]
	public async Task UnexploredLandOnTheEdgeOfTheMapHidesTheTreesThatReachOverTheEdge()
	{
		Arrange();
		_api.WildsExplored = new([new(20, -20, -19)], [new(20, 20, 20)]);
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));

		await Assert.That(cut.Find(".map-outside").GetAttribute("d")!.Count(letter => letter == 'M')).IsEqualTo(3).Because("two places are above them and one is west");
		await Assert.That(cut.Find(".map-remembered").GetAttribute("d")!.Count(letter => letter == 'M')).IsEqualTo(3).Because("the corner itself, the place above it and the one east");
	}

	[Test]
	public async Task ABuilderShadesWhatCannotBeSeenFromAPlace()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");
		await PlaceAsync(cut, 0, 1);
		await Assert.That(cut.FindAll(".map-unseen")).IsEmpty();

		var box = cut.FindComponents<MudBlazor.MudCheckBox<bool>>().Single(field => field.Instance.Label == "NavMapSightFrom");
		await box.Find("input").ChangeAsync(true);
		var near = cut.FindComponents<MudBlazor.MudNumericField<int>>().Single(field => field.Instance.Label == "NavMapSightRadius");
		await cut.InvokeAsync(() => near.Instance.ValueChanged.InvokeAsync(1));

		var seen = cut.FindComponent<MapCanvas>().Instance.InSight!;
		await Assert.That(seen).Contains((0, 1)).And.DoesNotContain((3, 1));
		await Assert.That(cut.FindAll(".map-unseen").Count).IsEqualTo(1);

		// A room chosen on the map is looked from too, from the place it stands on.
		var room = cut.FindComponent<MapCanvas>().Instance.Layout.Rooms.Values.First(room => room is { Placed: true, Region: false, Level: 0 });
		await cut.InvokeAsync(() => cut.FindComponent<MapCanvas>().Instance.OnSelect.InvokeAsync(room.Room.Id));
		var (x, y, _) = cut.FindComponent<MapCanvas>().Instance.Layout.Spot(room);
		await Assert.That(cut.FindComponent<MapCanvas>().Instance.InSight!).Contains(((int)x, (int)y));

		await Press(cut, "NavMapLeaveEdit");
		await Assert.That(cut.FindAll(".map-unseen")).IsEmpty();
	}

	/// <summary>Waits are over at once, or never while it is stopped.</summary>
	private sealed class SkippedTime : TimeProvider
	{
		public bool Stopped { get; set; }

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
			base.CreateTimer(callback, state, Stopped ? Timeout.InfiniteTimeSpan : TimeSpan.Zero, period);
	}

	/// <summary>Drags on the sheet over the map from the middle of one cell to that of another.</summary>
	private static async Task DrawAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, (int X, int Y) from, (int X, int Y) to, bool shift = false)
	{
		var pen = cut.FindComponent<MapDrawPen>().Instance;
		PointerEventArgs At((int X, int Y) cell, long buttons) => new()
		{
			OffsetX = ((cell.X + 0.5) * MapLayout.Cell - pen.Left) * pen.Zoom,
			OffsetY = (-(cell.Y + 0.5) * MapLayout.Cell - pen.Top) * pen.Zoom,
			Buttons = buttons,
			PointerId = 7,
			PointerType = "mouse",
			ShiftKey = shift,
		};
		await cut.Find(".map-draw").TriggerEventAsync("onpointerdown", At(from, 1));
		// The last move the page hears of can be short of where the button comes up.
		await cut.Find(".map-draw").TriggerEventAsync("onpointermove", At((from.X + Math.Sign(to.X - from.X), from.Y + Math.Sign(to.Y - from.Y)), 1));
		await cut.Find(".map-draw").TriggerEventAsync("onpointerup", At(to, 0));
	}

	private static string[] RoomNames(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) =>
		[.. cut.FindComponent<MapCanvas>().Instance.Layout.Map.Rooms.Select(room => room.Name)];

	private static IReadOnlySet<string> Group(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) => cut.FindComponent<MapCanvas>().Instance.Group;

	[Test]
	public async Task ABuilderDigsABlockOfRoomsNamesThemTogetherAndAppliesInOneRequest()
	{
		var cut = await EditWorksAsync();
		await Tool(cut, "NavMapDrawBlock");
		await cut.InvokeAsync(() => cut.FindComponents<MudBlazor.MudTextField<string>>().Single(field => field.Instance.Label == "NavMapDrawNames").Instance.ValueChanged.InvokeAsync("Pier #"));

		await DrawAsync(cut, (1, 0), (2, 1));

		await Assert.That(RoomNames(cut)).Contains("Pier 1").And.Contains("Pier 4");
		await Assert.That(Group(cut).Count).IsEqualTo(4).Because("the new rooms are chosen, to change them together");
		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapDrawDug(4)");

		var names = cut.FindComponents<MudBlazor.MudTextField<string>>().Single(field => field.Instance.Label == "NavMapGroupNames");
		await Assert.That(names.Instance.Value).IsEqualTo("Pier 1\nPier 2\nPier 3\nPier 4");
		await cut.InvokeAsync(() => names.Instance.ValueChanged.InvokeAsync("Sail loft\nRopewalk"));
		await Assert.That(cut.Markup).Contains("NavMapGroupNamesCount(2|4)").Or.Contains("NavMapGroupNamesCount(2, 4)").Or.Contains("NavMapGroupNamesCount(2,4)");
		await cut.InvokeAsync(() => names.Instance.ValueChanged.InvokeAsync("Sail loft\nRopewalk\nSlip\nCrane"));
		await Assert.That(RoomNames(cut)).Contains("Crane").And.DoesNotContain("Pier 1");

		await Press(cut, "NavMapReview");
		await Click(cut, $"NavMapApply({cut.FindComponent<MapReview>().Instance.Plan.Changes.Count})");
		cut.WaitForAssertion(() => cut.Find(".map-applied"));

		await Assert.That(_api.Batches).HasSingleItem().Because("the commands of a small plan go in one request");
		await Assert.That(_api.Commands.Count(command => command.StartsWith("@dig ", StringComparison.Ordinal))).IsEqualTo(4);
		await Assert.That(_api.Commands).DoesNotContain(command => command.Contains('{')).Because("later commands name each new room by the number it got");
	}

	[Test]
	public async Task ApplyingGoesOnAfterTheGameAsksForFewerCommands()
	{
		var cut = await EditWorksAsync();
		await Tool(cut, "NavMapDrawPath");
		await DrawAsync(cut, (1, 0), (3, 0));
		await Press(cut, "NavMapReview");
		var plan = cut.FindComponent<MapReview>().Instance.Plan;
		var steps = plan.Changes.Sum(change => change.Steps.Count);
		_api.BusyAfter = 3;

		await Click(cut, $"NavMapApply({plan.Changes.Count})");
		cut.WaitForAssertion(() => cut.Find(".map-applied"));

		await Assert.That(cut.FindAll(".map-applied--failed")).IsEmpty();
		await Assert.That(_api.Commands.Count).IsEqualTo(steps).Because("no command is sent twice");
		await Assert.That(_api.Batches).IsEquivalentTo([steps, steps - 3]);
	}

	[Test]
	public async Task ChangesThatDidNotRunStayInThePlan()
	{
		var cut = await EditWorksAsync();
		_api.OpenReads = "0";
		await Tool(cut, "NavMapDrawPath");
		await DrawAsync(cut, (1, 0), (3, 0));
		await Press(cut, "NavMapReview");

		await Click(cut, $"NavMapApply({cut.FindComponent<MapReview>().Instance.Plan.Changes.Count})");
		cut.WaitForAssertion(() => cut.Find(".map-applied--failed"));

		await Assert.That(cut.FindAll(".map-applied--failed").Count).IsEqualTo(1);
		await Assert.That(cut.Find(".map-editbar-count").TextContent).IsNotEqualTo("NavMapChangesWaiting(0)");
		var left = cut.FindComponent<MapCanvas>().Instance.Layout.Map;
		await Assert.That(left.Rooms.Where(room => room.Id.StartsWith("new:", StringComparison.Ordinal)).Count()).IsEqualTo(2).Because("the first room was dug, though its exit failed, and is not dug again");
		await Assert.That(left.Exits.Any(exit => exit.Id.StartsWith("join:", StringComparison.Ordinal) && exit.Source == "#10")).IsTrue().Because("its exit is still to be opened");
	}

	private async Task<(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> Cut, int Steps)> ApplyThreeAsync()
	{
		var cut = await EditWorksAsync();
		await Tool(cut, "NavMapDrawPath");
		await DrawAsync(cut, (1, 0), (3, 0));
		await Press(cut, "NavMapReview");
		var plan = cut.FindComponent<MapReview>().Instance.Plan;
		var steps = plan.Changes.Sum(change => change.Steps.Count);
		await Click(cut, $"NavMapApply({plan.Changes.Count})");
		return (cut, steps);
	}

	[Test]
	public async Task ALostAnswerIsAskedForAgainAndNothingRunsTwice()
	{
		_api.AnswersLost = 2;

		var (cut, steps) = await ApplyThreeAsync();
		cut.WaitForAssertion(() => cut.Find(".map-applied"));

		await Assert.That(_api.Batches).IsEquivalentTo([steps, steps, steps]);
		await Assert.That(_api.Commands.Count).IsEqualTo(steps);
		await Assert.That(cut.FindAll(".map-applied--done").Count).IsEqualTo(3);
	}

	[Test]
	public async Task WhenTheGameStaysSilentTheBuilderTriesAgainFromThere()
	{
		_api.AnswersLost = 6;

		var (cut, steps) = await ApplyThreeAsync();
		cut.WaitForAssertion(() => cut.Find(".map-review-progress [role=status]").TextContent.Contains("NavMapApplyLost"));
		cut.WaitForState(() => cut.Find(".map-review-progress [role=status]").TextContent.Contains("NavMapApplyLost"));
		await cut.FindAll(".map-review-progress button").Single(button => button.TextContent.Trim() == "Retry").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-applied"));

		await Assert.That(_api.Commands.Count).IsEqualTo(steps);
		await Assert.That(cut.FindAll(".map-applied--done").Count).IsEqualTo(3);
	}

	[Test]
	public async Task ThePlanWaitsWhileTheMapCannotBeReadAgain()
	{
		(_api.OpenReads, _api.WorksFail) = ("0", false);
		var cut = await EditWorksAsync();
		await Tool(cut, "NavMapDrawPath");
		await DrawAsync(cut, (1, 0), (3, 0));
		await Press(cut, "NavMapReview");
		_api.WorksFail = true;
		await Click(cut, $"NavMapApply({cut.FindComponent<MapReview>().Instance.Plan.Changes.Count})");
		cut.WaitForAssertion(() => cut.Find(".map-unread"));
		await Assert.That(cut.Find(".map-unread").TextContent).Contains("NavMapAppliedLeft");

		_api.WorksFail = false;
		await cut.Find(".map-unread button").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-editbar-count"));
		await Assert.That(RoomNames(cut).Length).IsEqualTo(WorldMapApiHandler.WorksMap.Rooms.Count + 3);
		await Assert.That(_api.Commands.Count(command => command.StartsWith("@dig ", StringComparison.Ordinal))).IsEqualTo(1);
	}

	[Test]
	public async Task RoomsAreChosenByABoxAndByShiftClickAndMoveTogether()
	{
		var cut = await EditWorksAsync();
		await Tool(cut, "NavMapDrawChoose");
		await DrawAsync(cut, (0, 1), (0, 0));
		await Assert.That(Group(cut)).IsEquivalentTo(["#10", "#11"]);
		await Assert.That(cut.FindAll(".map-draw")).IsEmpty().Because("the rooms chosen are dragged next");

		var canvas = cut.FindComponent<MapCanvas>().Instance;
		await cut.InvokeAsync(() => canvas.OnMoveGroup.InvokeAsync((2, 0)));
		await Assert.That(canvas.Layout.Map.Rooms.Where(room => room.Id is "#10" or "#11").Select(room => room.Position![0])).IsEquivalentTo([2.0, 2.0]);
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "z", CtrlKey = true });
		await Assert.That(cut.Find(".map-editbar-count").TextContent).IsEqualTo("NavMapChangesWaiting(0)");
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "y", CtrlKey = true });
		await Assert.That(cut.Find(".map-editbar-count").TextContent).IsEqualTo("NavMapChangesWaiting(2)");

		await cut.Find("button.map-room[data-room-id='#11']").ClickAsync(new MouseEventArgs { ShiftKey = true });
		await Assert.That(Group(cut)).IsEmpty().Because("one room is chosen as before");
		await Assert.That(canvas.Selected).IsEqualTo("#10");
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "Delete" });
		await Assert.That(RoomNames(cut)).DoesNotContain("Quay");
	}

	[Test]
	public async Task RoomsAreJoinedByDraggingFromOneToAnother()
	{
		var cut = await EditWorksAsync();
		await Tool(cut, "NavMapDrawConnect");
		await DrawAsync(cut, (0, 0), (0, 1));
		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapDrawConnectNone").Because("the quay and the lighthouse are joined");
		await DrawAsync(cut, (0, 0), (3, 3));
		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapDrawConnectTwo");
	}

	[Test]
	public async Task ABuilderPaintsTerrainByDraggingAndTheReviewCountsThePlaces()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");
		await TabAsync(cut, "Land");
		await cut.FindAll(".map-terrain").First(button => button.TextContent.Trim() == "NavMapPaintArea").ClickAsync();
		await DrawAsync(cut, (2, 2), (4, 3));
		await cut.FindAll(".map-terrain").First(button => button.TextContent.Trim() == "NavMapPaintBrush").ClickAsync();
		await DrawAsync(cut, (0, 5), (2, 6));

		await Press(cut, "NavMapReview");

		await Assert.That(cut.FindAll(".map-review-commands")[0].TextContent).IsEqualTo("@world/paint #59/2,2,0:4,3=forest");
		await Assert.That(cut.FindAll(".map-review-commands")[1].TextContent).StartsWith("@world/paint/rows #59/");
		await Assert.That(cut.FindAll(".map-review strong")[1].TextContent).StartsWith("NavMapPlanPaintPlaces(");
	}

	private static Task KeyAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string key, bool held = false) =>
		cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = key, CtrlKey = held });

	private static string Hint(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) => cut.Find(".map-tools-hint").TextContent;

	private static bool CanPress(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll(".map-tool").Single(button => button.GetAttribute("aria-label") == label) is { } tool && !tool.HasAttribute("disabled");

	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> EditWildsAsync()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");
		return cut;
	}

	private static MapCellDto? PlaceAt(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, int x, int y) =>
		cut.FindComponent<MapCanvas>().Instance.Cells!.Cells.FirstOrDefault(cell => (cell.X, cell.Y) == (x, y));

	[Test]
	public async Task PlacesChosenWithABoxAreCopiedTurnedAndPasted()
	{
		var cut = await EditWildsAsync();
		await Assert.That(CanPress(cut, "NavMapCopy")).IsFalse();
		await Assert.That(CanPress(cut, "NavMapPaste")).IsFalse();

		await Tool(cut, "NavMapCopyPlaces");
		await Assert.That(Hint(cut)).IsEqualTo("NavMapPaintHintPlaces");
		await DrawAsync(cut, (8, 8), (9, 9));
		await Assert.That(Hint(cut)).IsEqualTo("NavMapCopyChosenNone");
		await DrawAsync(cut, (0, 0), (0, 2));
		await Assert.That(Hint(cut)).IsEqualTo("NavMapCopyChosen(2)").Because("the map has two places in the box");
		await Assert.That(cut.FindAll(".map-draw-chosen").Count).IsEqualTo(1);
		await DrawAsync(cut, (1, 0), (1, 0), shift: true);
		await Assert.That(Hint(cut)).IsEqualTo("NavMapCopyChosen(3)");
		await DrawAsync(cut, (1, 0), (1, 0), shift: true);
		await Assert.That(Hint(cut)).IsEqualTo("NavMapCopyChosen(2)");

		await KeyAsync(cut, "c", held: true);
		await Assert.That(Hint(cut)).StartsWith("NavMapCopiedPartial(2)").Because("the copy has not the key of the locked side");
		await KeyAsync(cut, "v", held: true);
		await Assert.That(Hint(cut)).IsEqualTo("NavMapPaintHintPaste");
		await cut.Find(".map-draw").TriggerEventAsync("onpointermove", new PointerEventArgs { OffsetX = 200, OffsetY = 200, PointerType = "mouse" });
		await Assert.That(cut.FindAll(".map-draw-stamp").Count).IsEqualTo(1).Because("the copy follows the pointer before it is pasted");
		await KeyAsync(cut, "r");
		await DrawAsync(cut, (5, 5), (5, 5));

		await Assert.That(Hint(cut)).IsEqualTo("NavMapPasted(2)");
		var pasted = cut.FindComponent<MapCanvas>().Instance.Cells!.Cells.Where(cell => cell.X > 2).ToList();
		await Assert.That(pasted.Select(cell => cell.Y).Distinct().Count()).IsEqualTo(1).Because("the column is a row once turned");
		await Assert.That(pasted.Select(cell => cell.Name)).Contains("Old Mill");
		await DrawAsync(cut, (5, 5), (5, 5));
		await Assert.That(Hint(cut)).IsEqualTo("NavMapPasteSame");

		await KeyAsync(cut, "z", held: true);
		await Assert.That(cut.FindComponent<MapCanvas>().Instance.Cells!.Cells.Any(cell => cell.X > 2)).IsFalse().Because("a paste is one step back");
		await KeyAsync(cut, "y", held: true);
		await KeyAsync(cut, "Escape");
		await Assert.That(cut.FindAll(".map-draw")).IsEmpty();
		await Press(cut, "NavMapReview");
		await Assert.That(cut.FindAll(".map-review strong")[0].TextContent).IsEqualTo("NavMapPlanPaste(2)");
	}

	[Test]
	public async Task PlacesAreCutAndErasedWithTheirWalls()
	{
		var cut = await EditWildsAsync();
		await Tool(cut, "NavMapCopyPlaces");
		await DrawAsync(cut, (0, 0), (0, 2));

		await KeyAsync(cut, "x", held: true);

		await Assert.That(Hint(cut)).StartsWith("NavMapCutPartial(2)");
		await Assert.That(PlaceAt(cut, 0, 0)).IsNull();
		await Assert.That(PlaceAt(cut, 1, 0)).IsNotNull();
		await Assert.That(cut.FindComponent<MapCanvas>().Instance.Cells!.Walls.Where(wall => wall.Side is not ("u" or "d"))).IsEmpty();
		await KeyAsync(cut, "z", held: true);
		await Assert.That(PlaceAt(cut, 0, 0)).IsNotNull();

		await DrawAsync(cut, (1, 0), (1, 0));
		await KeyAsync(cut, "Delete");
		await Assert.That(Hint(cut)).IsEqualTo("NavMapSpotsErased(1)");
		await Assert.That(PlaceAt(cut, 1, 0)).IsNull();
		await Assert.That(CanPress(cut, "NavMapPaste")).IsTrue().Because("what was cut is still there to paste");
	}

	[Test]
	public async Task RoomsAreCopiedAndPastedAsNewRoomsWhereNoneStand()
	{
		var cut = await EditWorksAsync();
		var before = RoomNames(cut);
		var first = cut.FindComponent<MapCanvas>().Instance.Layout.Rooms.Values.First(room => room is { Placed: true, Region: false } && room.Level == cut.FindComponent<MapCanvas>().Instance.Level);
		await cut.InvokeAsync(() => cut.FindComponent<MapCanvas>().Instance.OnSelect.InvokeAsync(first.Room.Id));

		await Tool(cut, "NavMapCopy");
		await Assert.That(Hint(cut)).IsEqualTo("NavMapCopiedRooms(1)");
		await Assert.That(cut.FindAll(".map-tool").Any(button => button.GetAttribute("aria-label") == "NavMapCut")).IsFalse();
		await Tool(cut, "NavMapPaste");
		var (x, y, _) = cut.FindComponent<MapCanvas>().Instance.Layout.Spot(first);
		await DrawAsync(cut, ((int)x, (int)y), ((int)x, (int)y));
		await Assert.That(Hint(cut)).IsEqualTo("NavMapPasteBlockedRoom");
		await Assert.That(RoomNames(cut)).IsEquivalentTo(before);

		await DrawAsync(cut, (6, 6), (6, 6));

		await Assert.That(Hint(cut)).IsEqualTo("NavMapPastedRooms(1)");
		await Assert.That(RoomNames(cut).Count(name => name == first.Room.Name)).IsEqualTo(2);
	}

	[Test]
	public async Task JoinedPlacesAreCopiedAndPastedWhereNoneIs()
	{
		var cut = await EditDownsAsync();
		await Tool(cut, "NavMapSpotsChoose");
		await DrawAsync(cut, (0, 0), (3, 0));
		await KeyAsync(cut, "c", held: true);
		await Assert.That(Hint(cut)).IsEqualTo("NavMapCopied(2)");
		await KeyAsync(cut, "v", held: true);

		await DrawAsync(cut, (2, 0), (2, 0));
		await Assert.That(Hint(cut)).IsEqualTo("NavMapPasteBlocked");
		await DrawAsync(cut, (2, 6), (2, 6));

		await Assert.That(Hint(cut)).IsEqualTo("NavMapPasted(2)");
		await Assert.That(ChosenPlaces(cut).Count()).IsEqualTo(2);
		await Assert.That(cut.FindComponent<MapCanvas>().Instance.Cells!.Links.Count(link => link.Y == 6)).IsEqualTo(2);
	}

	[Test]
	public async Task TheGroundIsDrawnAgainOnlyWhenItChanges()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");
		await TabAsync(cut, "Land");
		int Drawn() => cut.FindComponents<MapLayer>().Where(layer => layer.Instance.Of is MapGroundBlock).Sum(layer => layer.RenderCount);
		var before = Drawn();

		await TabAsync(cut, "Map");
		await TabAsync(cut, "Land");
		await Assert.That(Drawn()).IsEqualTo(before).Because("a tab changes nothing on the map");

		await cut.FindAll(".map-terrain").First(button => button.TextContent.Trim() == "NavMapPaintArea").ClickAsync();
		await DrawAsync(cut, (2, 2), (4, 3));
		await Assert.That(Drawn()).IsGreaterThan(before);
	}

	[Test]
	public async Task ABuilderDrawsWallsOnTheMap()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");
		await Assert.That(cut.FindAll(".map-pen")).IsEmpty();
		await Tool(cut, "NavMapSideStatewall");

		// Across the middle of place 0,1, from one corner of its top side to the other.
		var layout = cut.FindComponent<MapCanvas>().Instance.Layout;
		var pen = cut.FindComponent<MapWallPen>().Instance;
		var (x1, y1, x2, y2, _, _) = layout.SideLine(0, 1, "n")!.Value;
		PointerEventArgs At(double x, double y, long buttons = 1) =>
			new() { OffsetX = (x - pen.Left) * pen.Zoom, OffsetY = (y - pen.Top) * pen.Zoom, Buttons = buttons, PointerId = 7, PointerType = "mouse" };
		var walls = cut.FindAll(".map-wall").Count;

		await cut.Find(".map-pen").TriggerEventAsync("onpointermove", At((x1 + x2) / 2, y1 + 4, buttons: 0));
		await Assert.That(cut.FindAll(".map-pen-line--next").Count).IsEqualTo(1).Because("the side a press would take shows first");
		await cut.Find(".map-pen").TriggerEventAsync("onpointerdown", At(x1, y1));
		await cut.Find(".map-pen").TriggerEventAsync("onpointermove", At(x2, y2));
		await Assert.That(cut.FindAll(".map-pen-line").Count).IsEqualTo(1);
		// A second finger gives the drag up; the next one counts.
		await cut.Find(".map-pen").TriggerEventAsync("onpointerdown", new PointerEventArgs { PointerId = 8, PointerType = "touch" });
		await Assert.That(cut.FindAll(".map-pen-line")).IsEmpty();
		await cut.Find(".map-pen").TriggerEventAsync("onpointerdown", At(x1, y1));
		await cut.Find(".map-pen").TriggerEventAsync("onpointermove", At(x2, y2));
		await cut.Find(".map-pen").TriggerEventAsync("onpointerup", At(x2, y2, buttons: 0));

		cut.WaitForState(() => cut.FindAll(".map-wall").Count == walls + 1);
		await Press(cut, "NavMapReview");
		await Assert.That(cut.FindAll(".map-pen")).IsEmpty().Because("the map is only looked at while the plan is reviewed");
		await Assert.That(cut.Find(".map-review-commands").TextContent).IsEqualTo("@world/wall #59/0,1,0/n=wall");
		await Press(cut, "NavMapBackToMap");

		// The wall is selected, made a window, put back by Ctrl+Z, selected again and erased with Delete.
		await Tool(cut, "NavMapWallsShapeSelect");
		await ClickAsync((x1 + x2) / 2, y1 + 4);
		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapWallsSelected(1)");
		await Tool(cut, "NavMapWallswindow");
		await Assert.That(cut.FindAll(".map-pane--clear").Count).IsEqualTo(1);
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "z", CtrlKey = true });
		await Assert.That(cut.FindAll(".map-pane--clear")).IsEmpty();
		await Assert.That(cut.FindAll(".map-wall").Count).IsEqualTo(walls + 1);
		await ClickAsync((x1 + x2) / 2, y1 + 4);
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "Delete" });
		await Assert.That(cut.FindAll(".map-wall").Count).IsEqualTo(walls);

		// Escape ends a drag without drawing. Pressed again, it stops drawing.
		await Tool(cut, "NavMapWallsShapeRectangle");
		await cut.Find(".map-pen").TriggerEventAsync("onpointerdown", At(x1, y1));
		await cut.Find(".map-pen").TriggerEventAsync("onpointermove", At(x2, y2 + 90));
		await Assert.That(cut.FindAll(".map-pen-box").Count).IsEqualTo(1);
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
		await Assert.That(cut.FindAll(".map-pen-box")).IsEmpty();
		await Assert.That(cut.FindAll(".map-pen").Count).IsEqualTo(1);
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
		await Assert.That(cut.FindAll(".map-pen")).IsEmpty();

		await Tool(cut, "NavMapSideStatewall");
		await Press(cut, "NavMapWallsStop");
		await Assert.That(cut.FindAll(".map-pen")).IsEmpty();

		async Task ClickAsync(double x, double y)
		{
			await cut.Find(".map-pen").TriggerEventAsync("onpointerdown", At(x, y));
			await cut.Find(".map-pen").TriggerEventAsync("onpointerup", At(x, y, buttons: 0));
		}
	}

	[Test]
	public async Task AOneWayDoorIsTurnedAround()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await Press(cut, "NavMapEdit");
		await Tool(cut, "NavMapWallsoneway");
		var canvas = cut.FindComponent<MapCanvas>();
		await cut.InvokeAsync(() => canvas.Instance.OnDrawn.InvokeAsync([new(0, 1, "n")]));
		await Tool(cut, "NavMapWallsShapeSelect");
		var tools = cut.FindComponent<MapWallBar>().Instance.Tool;
		await cut.InvokeAsync(() =>
		{
			tools.Select([new MapWallGround(canvas.Instance.Layout, canvas.Instance.Cells).Owner(new(0, 1, "n"))], add: false);
			return canvas.Instance.OnWallsSelected.InvokeAsync();
		});
		await Tool(cut, "NavMapWallsReverse");
		await Press(cut, "NavMapReview");

		await Assert.That(cut.FindAll(".map-review-commands").Select(commands => commands.TextContent)).IsEquivalentTo(
			["@world/wall #59/0,1,0/n=oneway", "@world/wall #59/0,2,0/s=oneway"]);
	}

	/// <summary>Presses one of the wall tools over the map, by the name it is read out with.</summary>
	private static Task Tool(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll(".map-tool").Single(button => button.GetAttribute("aria-label") == label).ClickAsync();

	/// <summary>Opens the test map in Edit map, with the form that makes land open.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> LandAsync(MapTilesDto? tiles = null)
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, tiles);
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.FindAll("button").Single(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await TabAsync(cut, "Land");
		await Click(cut, "NavMapLandStart");
		cut.WaitForAssertion(() => cut.Find("#map-land-body"));
		return cut;
	}

	private static async Task MakeLandAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut)
	{
		await Click(cut, "NavMapLandMake");
		cut.WaitForState(() => cut.Find("#map-land-body").TextContent.Contains("NavMapLandTakeOut"));
	}

	[Test]
	public async Task ABuilderMakesLandOnTheWholeMapAndChangingASettingMakesItAgain()
	{
		var cut = await LandAsync();
		await Assert.That(cut.Find("#map-land-body").TextContent).Contains("NavMapLandCount(1").Because("the test map is 41 by 41 places");
		await Assert.That(cut.FindAll(".map-area")).HasSingleItem().Because("the map outlines the area");

		await MakeLandAsync(cut);
		await cut.Find("input[name=land-water]").ChangeAsync("70");
		await cut.Find("input[name=land-towns]").ChangeAsync("0");

		await Assert.That(_api.Commands).IsEmpty().Because("no command is sent before Apply");
		var commands = (await CommandsAsync(cut)).Single();
		await Assert.That(commands).Contains("@world/paint/rows #59/").And.Contains("&MAP`SEED`LAND #59={").And.Contains("70");
		await Assert.That(cut.Find(".map-review-more:not([open]) summary").TextContent).Contains("NavMapReviewCommands");
		var painted = cut.FindAll(".map-review-painted span").Sum(places => int.Parse(places.TextContent, NumberStyles.AllowThousands, CultureInfo.CurrentCulture));
		await Assert.That(cut.Find(".map-review strong").TextContent).Contains(painted.ToString("N0", CultureInfo.CurrentCulture)).Because("each place is counted once, under its terrain");
	}

	/// <summary>Opens the form that makes a dungeon and makes one.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> DungeonAsync()
	{
		var cut = await LandAsync();
		await cut.Find("section[aria-labelledby=map-dungeon-title] button").ClickAsync();
		cut.WaitForAssertion(() => cut.Find("#map-dungeon-body"));
		await Click(cut, "NavMapDungeonMake");
		cut.WaitForState(() => cut.Find("#map-dungeon-body").TextContent.Contains("NavMapLandTakeOut"));
		return cut;
	}

	[Test]
	public async Task ADungeonIsOneChangeThatEachSettingMakesAgain()
	{
		var cut = await DungeonAsync();
		await Assert.That(cut.FindAll("#map-land-body")).IsEmpty().Because("only one area is outlined at a time");
		await Assert.That(cut.Find("#map-dungeon-body [role=status]").TextContent).Contains("NavMapDungeonMade(");

		await cut.Find("input[name=dungeon-rooms]").ChangeAsync("5");
		var command = (await CommandsAsync(cut)).Single();
		await Assert.That(command).StartsWith("@world/make/dungeon #59/").And.Contains("rooms 5").And.Contains("32x20,crypt");
		await Assert.That(cut.Find(".map-review").TextContent).Matches(@"NavMapPlanDungeon\([1-5]\)");
	}

	[Test]
	public async Task ADungeonCanBeRemovedFromThePlan()
	{
		var cut = await DungeonAsync();
		await Click(cut, "NavMapLandTakeOut");
		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)");
	}

	[Test]
	public async Task LandCanBeRemovedFromThePlan()
	{
		var cut = await LandAsync();
		await MakeLandAsync(cut);

		await Click(cut, "NavMapLandTakeOut");

		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)");
	}

	[Test]
	public async Task TwoClickedCornersSetTheArea()
	{
		var cut = await LandAsync();
		await Click(cut, "NavMapLandChoose");
		await PlaceAsync(cut, 6, 9);
		await PlaceAsync(cut, 2, 4);

		var numbers = cut.FindAll(".map-land-numbers input").Select(input => input.GetAttribute("value")).ToArray();
		await Assert.That(numbers).IsEquivalentTo(["2", "4", "5", "6"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await MakeLandAsync(cut);
		await Assert.That((await CommandsAsync(cut)).Single()).Contains("@world/paint/rows #59/").Because("only the area is painted");
	}

	[Test]
	[Arguments(2.0, false)]
	[Arguments(1.0, true)]
	public async Task NewLandKeepsTheGroundThatALargeItemCovers(double size, bool changes)
	{
		_api.WildsItem = new(8, 8, "forest") { Tile = "land/overworld/castle", TileSize = size };
		var cut = await LandAsync();
		await Click(cut, "NavMapLandChoose");
		await PlaceAsync(cut, 7, 7);
		await PlaceAsync(cut, 9, 9);

		await Click(cut, "NavMapLandMake");

		var said = changes ? "NavMapLandMade" : "NavMapLandSame";
		cut.WaitForAssertion(() => cut.Find("#map-land-body [role=status]").TextContent.MarkupMatches(said));
		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains($"NavMapChangesWaiting({(changes ? 1 : 0)})")
			.Because("the ground two places around an item of size 2 is kept, which is the whole area");
	}

	[Test]
	public async Task APictureOnAPlaceWithoutANameShowsItsNameOnlyWhenChosen()
	{
		_api.WildsItem = new(8, 8, "forest") { Tile = "land/overworld/castle" };
		var cut = await LandAsync();
		AngleSharp.Dom.IElement Castle() => cut.Find("[title=Castle]");

		await Assert.That(Castle().ClassList).Contains("map-room--unnamed").Because("painted pictures would cover the map with their names");
		await Castle().ClickAsync();
		await Assert.That(Castle().ClassList).DoesNotContain("map-room--unnamed");
	}

	[Test]
	public async Task AppliedLandCanBeUndone()
	{
		var cut = await LandAsync();
		await MakeLandAsync(cut);
		await Click(cut, "NavMapReview");
		await Click(cut, "NavMapApply(1)");
		cut.WaitForAssertion(() => cut.Find(".map-applied--done"));

		await cut.Find(".map-applied-undo button").ClickAsync();

		cut.WaitForState(() => cut.Find(".map-applied-list").TextContent.Contains("NavMapUndone"));
		await Assert.That(_api.Commands.Count(command => command.StartsWith("@world/paint/rows", StringComparison.Ordinal))).IsEqualTo(2);
		await Assert.That(_api.Commands).Contains(command => command.EndsWith($"={WorldMapApiHandler.RowsBefore}", StringComparison.Ordinal)).Because("undo paints the old terrain again");
		await Assert.That(cut.FindAll(".map-applied-undo")).IsEmpty();
	}

	[Test]
	public async Task ACaveIsSelectedWhenTheTileSetHasNoOpenLand()
	{
		_api.TileSets = [WorldMapApiHandler.Overworld with { Grounds = [new("floor", ["cave"]), new("rock", ["rock"]), new("pool", ["pool"])] }];
		var cut = await LandAsync(Tiles("land/overworld"));

		cut.WaitForState(() => cut.Find("#map-land-body").TextContent.Contains("NavMapLandPools"));
	}

	/// <summary>Opens a map of rooms in Edit map, with the form that makes a town or building open.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> MakeAsync()
	{
		var cut = await EditWorksAsync();
		await TabAsync(cut, "Make");
		await Click(cut, "NavMapLandStart");
		cut.WaitForAssertion(() => cut.Find("#map-make-body"));
		return cut;
	}

	[Test]
	public async Task ABuilderMakesATownAndChangingASettingMakesItAgain()
	{
		var cut = await MakeAsync();
		await Assert.That(cut.FindAll(".map-area")).HasSingleItem().Because("the map outlines the area");
		await cut.FindAll("#map-make-body input[inputmode=numeric]").Last().ChangeAsync("5");

		await Click(cut, "NavMapMakeTown");
		await Assert.That(cut.Find("#map-make-body [role=status]").TextContent).Contains("NavMapMakeMade").And.DoesNotContain("NavMapMakeAlone");
		await cut.Find("input[name=make-homes]").ChangeAsync("0");
		await cut.Find("input[name=make-shops]").ChangeAsync("1");

		await Assert.That(_api.Commands).IsEmpty().Because("no command is sent before Apply");
		await Click(cut, "NavMapReview");
		foreach (var head in cut.FindAll(".map-review-head[aria-expanded=false]")) await head.ClickAsync();
		var commands = string.Join('\n', cut.FindAll(".map-review-commands").Select(change => change.TextContent));
		await Assert.That(commands).Contains("@dig NavMapMadeSquare").And.Contains("@dig NavMapMadeshop\n").And.Contains("=smithy").And.DoesNotContain("NavMapMadehome");
	}

	[Test]
	public async Task ABuilderMakesATownWithAWallAndWideAndNarrowStreets()
	{
		var cut = await MakeAsync();
		var boxes = cut.FindAll("#map-make-body input[type=checkbox]").Count;
		for (var box = 0; box < boxes; box++)
			if (!cut.FindAll("#map-make-body input[type=checkbox]")[box].HasAttribute("checked")) await cut.FindAll("#map-make-body input[type=checkbox]")[box].ChangeAsync(true);

		await Click(cut, "NavMapMakeTown");
		await Click(cut, "NavMapReview");
		foreach (var head in cut.FindAll(".map-review-head[aria-expanded=false]")) await head.ClickAsync();
		var commands = string.Join('\n', cut.FindAll(".map-review-commands").Select(change => change.TextContent));

		await Assert.That(boxes).IsEqualTo(3);
		await Assert.That(commands).Contains("@dig NavMapMadeGate").And.Contains("=gatehouse").And.Contains("=avenue").And.Contains("=alley");
	}

	[Test]
	public async Task TheMakeTabStillSaysWhatWasMadeWhenItIsOpenedAgain()
	{
		var cut = await MakeAsync();
		await Click(cut, "NavMapMakeTown");
		var said = cut.Find("#map-make-body [role=status]").TextContent;

		await cut.FindAll("[id^=map-tab-]").First(tab => tab.Id != "map-tab-Make").ClickAsync();
		await Assert.That(cut.FindAll("#map-make-body")).IsEmpty();
		await TabAsync(cut, "Make");

		await Assert.That(cut.Find("#map-make-body [role=status]").TextContent).IsEqualTo(said).And.Contains("NavMapMakeMade");
	}

	[Test]
	public async Task ABuilderChoosesAKindOfTownAndItsSpecialBuildings()
	{
		var cut = await MakeAsync();
		var kinds = cut.FindComponents<MudSelect<string>>().Single(select => select.Instance.Label == "NavMapTownKind");
		await cut.InvokeAsync(() => kinds.Instance.ValueChanged.InvokeAsync("colony"));
		await Assert.That(Chips(cut)).Contains("NavMapMadespaceport");

		var add = cut.FindComponents<MapRoomType>().Single(field => field.Instance.Id == "map-make-special");
		foreach (var building in new[] { "ion-well", "reactor", "reactor" }) await cut.InvokeAsync(() => add.Instance.ValueChanged.InvokeAsync(building));
		await cut.FindAll(".map-make-chip").First(chip => chip.TextContent.Contains("NavMapMadespaceport")).ClickAsync();

		await Assert.That(Chips(cut)).Contains("NavMapMadeion-well").And.DoesNotContain("NavMapMadespaceport");
		await Assert.That(Chips(cut).Count(chip => chip == "NavMapMadereactor")).IsEqualTo(2);
		await Click(cut, "NavMapMakeTown");
		await Click(cut, "NavMapReview");
		foreach (var head in cut.FindAll(".map-review-head[aria-expanded=false]")) await head.ClickAsync();
		var commands = string.Join('\n', cut.FindAll(".map-review-commands").Select(change => change.TextContent));
		await Assert.That(commands).Contains("@dig NavMapMakeStreetsListFuture").And.Contains("@dig NavMapMadePlaza");
		await Assert.That(commands).Contains("@dig NavMapMadeion-well").And.Contains("=ion-well").And.Contains("=greenhouse").And.DoesNotContain("=spaceport");

		static List<string> Chips(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) => [.. cut.FindAll(".map-make-chip").Select(chip => chip.TextContent.Trim())];
	}

	/// <summary>The buildings and streets of the kind show at once, and what the builder changes after that stays when the tile sets come in.</summary>
	[Test]
	public async Task AKindOfTownIsChosenBeforeTheTileSetsAreRead()
	{
		_api.WorksTiles = Tiles("land/overworld");
		_api.TileSetsHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
		var cut = await EditWorksAsync();
		await TabAsync(cut, "Make");
		var opened = Click(cut, "NavMapLandStart");
		cut.WaitForAssertion(() => cut.Find("#map-make-body"));
		var kinds = cut.FindComponents<MudSelect<string>>().Single(select => select.Instance.Label == "NavMapTownKind");

		var chosen = cut.InvokeAsync(() => kinds.Instance.ValueChanged.InvokeAsync("garrison"));
		cut.WaitForAssertion(() => cut.FindAll(".map-make-chip").First(chip => chip.TextContent.Contains("NavMapMadecastle")));
		await cut.Find("input[name=make-homes]").ChangeAsync("7");
		_api.TileSetsHeld.SetResult();
		await Task.WhenAll(opened, chosen);

		await Assert.That(cut.FindAll(".map-make-chip").Any(chip => chip.TextContent.Contains("NavMapMadecastle"))).IsTrue();
		await Assert.That(cut.Find("input[name=make-homes]").GetAttribute("value")).IsEqualTo("7");
	}

	[Test]
	public async Task StreetNamesABuilderTypedStayWhenTheKindOfTownChanges()
	{
		var cut = await MakeAsync();
		var kinds = cut.FindComponents<MudSelect<string>>().Single(select => select.Instance.Label == "NavMapTownKind");
		await cut.InvokeAsync(() => kinds.Instance.ValueChanged.InvokeAsync("modern"));
		await Assert.That(Streets(cut).Instance.Value).IsEqualTo("NavMapMakeStreetsListModern");

		await cut.InvokeAsync(() => Streets(cut).Instance.ValueChanged.InvokeAsync("Quay Row"));
		await cut.InvokeAsync(() => kinds.Instance.ValueChanged.InvokeAsync("colony"));

		await Assert.That(Streets(cut).Instance.Value).IsEqualTo("Quay Row");

		static IRenderedComponent<MudTextField<string>> Streets(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) =>
			cut.FindComponents<MudTextField<string>>().Single(field => field.Instance.Label == "NavMapMakeStreets");
	}

	[Test]
	public async Task TheSettingsStayWhenTheFormIsClosedAndOpenedWithoutStreetNames()
	{
		var cut = await MakeAsync();
		await cut.InvokeAsync(() => Kinds(cut).Instance.ValueChanged.InvokeAsync("colony"));
		var streets = cut.FindComponents<MudTextField<string>>().Single(field => field.Instance.Label == "NavMapMakeStreets");
		await cut.InvokeAsync(() => streets.Instance.ValueChanged.InvokeAsync(""));

		await Click(cut, "NavMapPaletteClose");
		await Click(cut, "NavMapLandStart");

		await Assert.That(Kinds(cut).Instance.Value).IsEqualTo("colony");
		await Assert.That(cut.FindAll(".map-make-chip").Select(chip => chip.TextContent.Trim())).Contains("NavMapMadespaceport");

		static IRenderedComponent<MudSelect<string>> Kinds(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) =>
			cut.FindComponents<MudSelect<string>>().Single(select => select.Instance.Label == "NavMapTownKind");
	}

	[Test]
	public async Task AMadeTownCanBeRemovedFromThePlan()
	{
		var cut = await MakeAsync();
		await Click(cut, "NavMapMakeTown");

		await Click(cut, "NavMapLandTakeOut");

		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)");
	}

	[Test]
	public async Task ChangingTheAreaMakesTheTownAgainAndKeepingItMakesASecondOne()
	{
		var cut = await MakeAsync();
		await Click(cut, "NavMapMakeTown");
		var town = Waiting();
		await cut.FindAll(".map-land-numbers input")[2].ChangeAsync("5");
		var narrow = Waiting();
		await Assert.That(narrow).IsLessThan(town).Because("the narrower town replaces the first");

		await Click(cut, "NavMapMakeNext");
		await Assert.That(Waiting()).IsEqualTo(narrow);
		await Assert.That(cut.FindAll(".map-land-numbers input")[2].GetAttribute("value")).IsEqualTo("9");
		await Click(cut, "NavMapMakeTown");
		await Assert.That(Waiting()).IsGreaterThan(narrow);

		int Waiting() => int.Parse(cut.Find(".map-editbar-count").TextContent.Split('(', ')')[1]);
	}

	[Test]
	public async Task DraggingOverTheMapSetsTheArea()
	{
		var cut = await MakeAsync();
		await Click(cut, "NavMapMakeDraw");
		await Assert.That(cut.Find(".map-placing").TextContent).Contains("NavMapMakeDrag");
		var pen = cut.FindComponent<MapDrawPen>().Instance;
		await Assert.That(pen.Tool.Shape).IsEqualTo(MapDrawShape.Frame);
		await cut.InvokeAsync(() => pen.OnDrawn.InvokeAsync(new(MapDrawShape.Frame, [(5, 1), (0, -4)], [], null, false, true)));

		var numbers = cut.FindAll(".map-land-numbers input").Select(input => input.GetAttribute("value")).ToArray();
		await Assert.That(numbers).IsEquivalentTo(["0", "-4", "6", "6"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(cut.FindAll(".map-placing")).IsEmpty();
		await Assert.That(cut.Find("#map-tab-Make").GetAttribute("aria-selected")).IsEqualTo("true");
	}

	[Test]
	public async Task AnAreaThatIsTooLargeSaysSoAndNothingCanBeMade()
	{
		var cut = await MakeAsync();
		await cut.FindAll(".map-land-numbers input")[2].ChangeAsync("40");

		await Assert.That(cut.Find("#map-make-body .map-builder-warning").TextContent).Contains("NavMapMakeTooLarge");
		await Assert.That(cut.FindAll("#map-make-body button").Single(button => button.TextContent.Trim() == "NavMapMakeTown").HasAttribute("disabled")).IsTrue();
	}

	[Test]
	public async Task OnlyAMapOfRoomsOnAGridHasTheMakeTab()
	{
		var cut = await LandAsync();
		await Assert.That(cut.FindAll("#map-tab-Make")).IsEmpty();
	}

	/// <summary>The wilds being edited, with their pictures here and the list of pictures open.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> ItemsAsync(MapTilesDto? tiles = null)
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, tiles ?? Tiles("land/overworld"));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Press(cut, "NavMapEdit");
		await TabAsync(cut, "Items");
		await Press(cut, "NavMapItemAdd");
		cut.WaitForAssertion(() => cut.Find(".map-picker-picture"));
		return cut;
	}

	private static async Task<string[]> CommandsAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut)
	{
		await Click(cut, "NavMapReview");
		return [.. cut.FindAll(".map-review-commands").Select(commands => commands.TextContent)];
	}

	private static Task PlaceAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, int x, int y) =>
		cut.InvokeAsync(() => cut.FindComponent<MapCanvas>().Instance.OnCell.InvokeAsync((x, y)));

	[Test]
	public async Task ABuilderChoosesTheGroundUnderARoadAndOnlyThere()
	{
		_api.TileSets = [WorldMapApiHandler.Overworld with { Grounds = [new("lake", ["water"]), new("grass", ["grass"]), new("road", ["road"]) { Way = true }] }];
		_api.WildsItem = new(8, 8, "road");
		var cut = await LandAsync(Tiles("land/overworld"));
		await TabAsync(cut, "Chosen");
		await PlaceAsync(cut, 9, 9);
		await Assert.That(cut.FindComponents<MapPlaceGround>().SelectMany(field => field.FindAll(".mud-select"))).IsEmpty().Because("grass is a ground itself");

		await PlaceAsync(cut, 8, 8);
		cut.WaitForAssertion(() => cut.FindComponent<MapPlaceGround>().Find(".mud-select"));
		await cut.InvokeAsync(() => cut.FindComponent<MapPlaceGround>().FindComponent<MudBlazor.MudSelect<string>>().Instance.ValueChanged.InvokeAsync("water"));

		await Assert.That(await CommandsAsync(cut)).IsEquivalentTo(["@world/paint/ground #59/8,8,0=water"]);
	}

	[Test]
	public async Task ABuilderPaintsHeightsPicturesAndDecorationOverManyPlaces()
	{
		_api.WildsLegend = [new("forest", "Forest", "green", "forest") { Height = 2 }];
		var cut = await LandAsync(Tiles("land/overworld"));
		var brush = cut.FindComponent<MapBuilder>().Instance.Draw.Detail;

		await Terrain(cut, "NavMapPaintKindheight");
		await Terrain(cut, "NavMapPaintArea");
		await DrawAsync(cut, (0, 0), (2, 0));
		await Terrain(cut, "NavMapPaintKindtile");
		await Assert.That(cut.FindAll(".map-terrain").Single(button => button.TextContent.Trim() == "NavMapPaintArea").HasAttribute("disabled")).IsTrue().Because("no picture is chosen yet");
		await Press(cut, "NavMapPaintTileChoose");
		cut.WaitForAssertion(() => cut.Find(".map-picker-picture"));
		await cut.Find(".map-picker-picture").ClickAsync();
		await DrawAsync(cut, (0, 0), (2, 0));
		await Terrain(cut, "NavMapPaintKinddecor");
		await DrawAsync(cut, (0, 0), (2, 0));

		await Assert.That(await CommandsAsync(cut)).IsEquivalentTo(["@world/paint/height/rows #59/0,0,0=a:1 b:3|ba", $"@world/paint/tile #59/0,0,0:1,0={brush.Tile}", "@world/paint/decor #59/0,0,0:1,0=none"])
			.Because("each place is raised from the height it shows, and the third has no land");
		await Assert.That(cut.Markup).Contains("NavMapPlanMixPlaceHeightPlaces(2)").And.Contains("NavMapPlanPlaceDecorPlaces(2)");
	}

	[Test]
	public async Task RaisingByCoordinatesNeedsTheWholeAreaInView()
	{
		var cut = await LandAsync(Tiles("land/overworld"));
		await Terrain(cut, "NavMapPaintKindheight");
		var fields = cut.FindComponents<MudNumericField<int>>().Where(field => field.Instance.Label?.StartsWith("NavMapPaintTo", StringComparison.Ordinal) == true).ToList();

		await cut.InvokeAsync(() => fields[0].Instance.ValueChanged.InvokeAsync(900));
		cut.Render();
		await Assert.That(cut.Markup).Contains("NavMapPaintUnread");
	}

	private static Task Terrain(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll(".map-terrain").First(button => button.TextContent.Trim() == label).ClickAsync();

	[Test]
	public async Task ABuilderGivesAPlaceAHeightOfItsOwn()
	{
		_api.WildsItem = new(8, 8, "forest");
		_api.WildsLegend = [new("forest", "Forest", "green", "forest") { Height = 2 }];
		var cut = await LandAsync(Tiles("land/overworld"));
		await TabAsync(cut, "Chosen");
		await PlaceAsync(cut, 8, 8);

		cut.WaitForAssertion(() => cut.Find(".map-place-height"));
		var height = cut.FindComponents<MudBlazor.MudNumericField<int?>>().Single(field => field.Instance.Class == "map-place-height");
		await Assert.That((height.Instance.Value, height.Instance.Placeholder)).IsEqualTo((null, "2")).Because("it is as high as its type");
		await cut.InvokeAsync(() => height.Instance.ValueChanged.InvokeAsync(5));

		await Assert.That(await CommandsAsync(cut)).IsEquivalentTo(["@world/paint/height #59/8,8,0=5"]);
	}

	[Test]
	public async Task ABuilderChoosesTheGroundUnderAPictureThatTheLegendGivesATerrainType()
	{
		_api.TileSets = [WorldMapApiHandler.Overworld with { Grounds = [new("lake", ["water"]), new("grass", ["grass", "forest"])] }];
		_api.WildsItem = new(8, 8, "forest");
		_api.WildsLegend = [new("forest", "Forest", "green", "forest") { Tile = "land/overworld/mill" }];
		var cut = await LandAsync(Tiles("land/overworld"));
		await TabAsync(cut, "Chosen");
		await PlaceAsync(cut, 8, 8);

		cut.WaitForAssertion(() => cut.FindComponent<MapPlaceGround>().Find(".mud-select"));
	}

	[Test]
	public async Task ATerrainTypeTakesAPictureOfAnotherSetAndTheMapShowsItBeforeItIsApplied()
	{
		var cut = await ItemsAsync();
		await Press(cut, "NavMapItemClose");
		await TabAsync(cut, "Map");
		cut.WaitForAssertion(() => cut.Find("#map-effects-title"));
		await Click(cut, "NavMapSettingsAddType");
		var type = cut.FindComponents<MudBlazor.MudTextField<string>>().Last(field => field.Instance.Label == "NavMapSettingsType");
		await type.Find("input").InputAsync("forest");
		await Press(cut, "NavMapTileChoose");
		cut.WaitForAssertion(() => cut.Find("section[aria-label=Overworld] .map-picker-picture"));
		await Assert.That(cut.FindAll("section[aria-label=NavMapItemGrounds] .map-picker-picture").Select(picture => picture.TextContent.Trim())).IsEquivalentTo(["Woods", "Grass"]);
		await cut.FindAll(".map-tile-choice .map-picker-picture").First(picture => picture.TextContent.Contains("Mill")).ClickAsync();
		await Assert.That(cut.FindAll(".map-tile-choice .map-picker")).IsEmpty();
		await Assert.That(cut.Find(".map-tile-choice strong").TextContent).IsEqualTo("Mill");
		await Click(cut, "NavMapAddToPlan");

		cut.WaitForAssertion(() =>
		{
			if (!Uri.UnescapeDataString(_api.PicturesAsked[^1]).Contains("""types={"forest":"land/overworld/mill"}""")) throw new InvalidOperationException("not asked yet");
		});
	}

	[Test]
	public async Task ADeletedPictureOfTheMapsOwnIsAskedForAsGoneBeforeItIsApplied()
	{
		var cut = await ItemsAsync(Tiles("land/overworld") with { OwnPictures = [new("balloon", """{"picture":"/api/wiki-assets/abc/balloon.png"}""")] });

		await Press(cut, "NavMapItemOwnDelete");

		cut.WaitForAssertion(() =>
		{
			if (!Uri.UnescapeDataString(_api.PicturesAsked[^1]).Contains("""own={"balloon":""}""")) throw new InvalidOperationException("not asked yet");
		});
	}

	[Test]
	public async Task ABuilderGivesAPictureOfTheMapsOwnADepthAndAHeightAboveTheGround()
	{
		var cut = await ItemsAsync(Tiles("land/overworld") with { OwnPictures = [new("balloon", """{"picture":"/api/wiki-assets/abc/balloon.png"}""")] });
		await cut.Find(".map-items-own button").ClickAsync();
		await Assert.That(cut.Markup).Contains("NavMapItemOwnShapeFlatNote");
		await Assert.That(cut.Markup).DoesNotContain("NavMapItemOwnDepth").Because("a flat picture has no depth");

		await ShapeAsync(cut, MapItems.PictureShape.Block);
		await Field("NavMapItemOwnDepth").InputAsync("0.75");
		await Field("NavMapItemOwnFloat").InputAsync("1.5");
		await Press(cut, "NavMapItemOwnSave");

		var command = (await CommandsAsync(cut)).Single();
		await Assert.That(command).Contains("""{"picture":"/api/wiki-assets/abc/balloon.png","name":"balloon","depth":0.75,"float":1.5}""");

		AngleSharp.Dom.IElement Field(string label) => cut.Find($"#{cut.FindAll(".map-items-card label").Single(found => found.TextContent.Trim() == label).GetAttribute("for")}");
	}

	private static Task ShapeAsync(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, MapItems.PictureShape shape) =>
		cut.InvokeAsync(() => cut.FindComponent<MudSelect<MapItems.PictureShape>>().Instance.ValueChanged.InvokeAsync(shape));

	[Test]
	public async Task ABuilderMakesAHouseOfAPictureWithTheHeightOfItsWall()
	{
		var cut = await ItemsAsync(Tiles("land/overworld") with { OwnPictures = [new("cottage", """{"picture":"/api/wiki-assets/abc/cottage.png","float":1}""")] });
		await cut.Find(".map-items-own button").ClickAsync();

		await ShapeAsync(cut, MapItems.PictureShape.House);
		await Assert.That(cut.Markup).DoesNotContain("NavMapItemOwnFloat").Because("a house stands on the ground");
		await cut.Find($"#{cut.FindAll(".map-items-card label").Single(found => found.TextContent.Trim() == "NavMapItemOwnWalls").GetAttribute("for")}").InputAsync("1.25");
		await Press(cut, "NavMapItemOwnSave");

		await Assert.That((await CommandsAsync(cut)).Single()).Contains("""{"picture":"/api/wiki-assets/abc/cottage.png","name":"cottage","roof":1.25}""");
	}

	[Test]
	public async Task AShapeFromADepthPictureNeedsThatPictureBeforeItIsSaved()
	{
		var cut = await ItemsAsync(Tiles("land/overworld") with { OwnPictures = [new("cottage", """{"picture":"/api/wiki-assets/abc/cottage.png"}""")] });
		await cut.Find(".map-items-own button").ClickAsync();

		await ShapeAsync(cut, MapItems.PictureShape.Drawn);

		await Assert.That(cut.Markup).Contains("NavMapItemOwnShapeDrawnNote");
		await Assert.That(cut.FindAll("button").Single(button => button.TextContent.Trim() == "NavMapItemOwnSave").HasAttribute("disabled")).IsTrue();
	}

	private static string[] Pictures(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) =>
		[.. cut.FindAll(".map-picker-picture").Select(picture => picture.TextContent.Trim())];

	[Test]
	public async Task ABuilderNarrowsThePicturesDownByCategoryAndTagAndClearsTheFilters()
	{
		var cut = await ItemsAsync();
		await Assert.That(cut.FindAll(".map-picker [role=radio]").Select(chip => chip.TextContent))
			.IsEquivalentTo(["NavMapItemCategoryAll 3", "NavMapCategoryplants 1", "NavMapCategorybuildings 2"]);

		await cut.FindAll(".map-picker [role=radio]")[2].ClickAsync();
		await Assert.That(Pictures(cut)).IsEquivalentTo(["Keep", "Mill"]);
		await Assert.That(cut.FindAll(".map-picker-tags button").Select(tag => tag.TextContent)).IsEquivalentTo(["large", "moving", "stone", "wood"])
			.Because("the tags are those of the pictures found");

		await cut.FindAll(".map-picker-tags button").Single(tag => tag.TextContent == "wood").ClickAsync();
		await Assert.That(Pictures(cut)).IsEquivalentTo(["Mill"]);
		await Assert.That(cut.FindAll(".map-picker-tags button").Single().GetAttribute("aria-pressed")).IsEqualTo("true")
			.Because("a tag that every picture found has would narrow nothing");
		await Assert.That(cut.FindAll(".map-picker [role=radio]")[1].TextContent).IsEqualTo("NavMapCategoryplants 0");

		await cut.FindAll(".map-picker [role=radio]")[1].ClickAsync();
		await Assert.That(cut.Find(".map-picker-none").TextContent).Contains("NavMapItemNone");
		await Press(cut, "NavMapItemClear");
		await Assert.That(Pictures(cut).Length).IsEqualTo(3);
		await Assert.That(cut.FindAll("button").Any(button => button.TextContent.Trim() == "NavMapItemClear")).IsFalse();
	}

	[Test]
	public async Task ASearchFindsAPictureByATagOrACategory()
	{
		var cut = await ItemsAsync();
		await cut.Find(".map-picker input").InputAsync("tree");
		cut.WaitForState(() => Pictures(cut) is ["Oak"]);

		await cut.Find(".map-picker input").InputAsync("categorybuild");
		cut.WaitForState(() => Pictures(cut) is ["Keep", "Mill"]);
	}

	[Test]
	public async Task ABuilderSortsAPictureOfTheMapsOwn()
	{
		var cut = await ItemsAsync(Tiles("land/overworld") with { OwnPictures = [new("balloon", """{"picture":"/api/wiki-assets/abc/balloon.png","category":"vehicles","tags":["flying"]}""")] });
		await Assert.That(cut.FindAll(".map-picker [role=radio]").Select(chip => chip.TextContent)).Contains("NavMapCategoryvehicles 1");
		await cut.Find(".map-items-own button").ClickAsync();

		var tags = cut.Find($"#{cut.FindAll(".map-items-card label").Single(label => label.TextContent.Trim() == "NavMapItemTags").GetAttribute("for")}");
		await tags.InputAsync("flying, größe");
		await Assert.That(cut.Find(".map-items-card").TextContent).Contains("NavMapItemOwnTagsBad");
		await tags.InputAsync("Flying, hot air");
		await Press(cut, "NavMapItemOwnSave");

		await Assert.That((await CommandsAsync(cut)).Single())
			.Contains("""{"picture":"/api/wiki-assets/abc/balloon.png","name":"balloon","category":"vehicles","tags":["flying","hot-air"]}""");
	}

	[Test]
	public async Task ABuilderChoosesTheTerrainToPaintByItsPicture()
	{
		var cut = await ItemsAsync();
		await Press(cut, "NavMapItemClose");
		await TabAsync(cut, "Land");
		await Press(cut, "NavMapTerrainChoose");
		await cut.FindAll(".map-picker-picture").Single(picture => picture.TextContent.Trim() == "Grass").ClickAsync();
		await Press(cut, "NavMapPaint");

		await Assert.That((await CommandsAsync(cut)).Single()).EndsWith("=grass");
	}

	[Test]
	public async Task TheTileSetsAreAskedForAgainAfterTheServerFailed()
	{
		Arrange();
		var shelf = new MapPictureShelf(Services.GetRequiredService<WorldMapService>());

		_api.TileSetsFail = true;
		await Assert.That(await shelf.SetAsync("land/overworld")).IsNull();
		await Assert.That(await shelf.LoadAsync()).IsEmpty();
		_api.TileSetsFail = false;

		await Assert.That((await shelf.SetAsync("land/overworld"))?.Key).IsEqualTo("land/overworld");
		await Assert.That((await shelf.LoadAsync()).Count).IsEqualTo(1);
	}

	[Test]
	public async Task TheTerrainPickerShowsATypeAsTheLegendDrawsIt()
	{
		var set = WorldMapApiHandler.Overworld;
		var mill = new MapPictureChoice("land/overworld/mill", "Mill", "/sheet", null, 0, 0, false);

		var groups = MapPictureShelf.Terrains(set, [new("forest", "Old forest", null, null) { Tile = "land/overworld/mill" }, new("fields", "Fields", null, null) { Tile = "grass" }, new("void", "Void", null, null)],
			[new("land/overworld", "Overworld", [mill])], "legend", "set");

		await Assert.That(groups[0].Pictures.Select(picture => (picture.Name, picture.Label, picture.Sheet)))
			.IsEquivalentTo([("forest", "Old forest", "/sheet"), ("fields", "Fields", set.GroundPictures)]);
		await Assert.That(groups[1].Pictures.Select(picture => picture.Name)).IsEquivalentTo(["grass"]);
	}

	[Test]
	public async Task ABuilderFindsAPictureAndPutsItOnAPlace()
	{
		var cut = await ItemsAsync();
		await Assert.That(cut.FindAll(".map-picker-picture").Count).IsEqualTo(3);
		await cut.Find(".map-picker input").InputAsync("vill");
		cut.WaitForAssertion(() =>
		{
			if (cut.FindAll(".map-picker-picture").Count != 1) throw new InvalidOperationException("not searched yet");
		});

		await cut.Find(".map-picker-picture").ClickAsync();
		await Assert.That(cut.Find(".map-placing").TextContent).Contains("NavMapItemPlacing(Mill)").Because("a set's terrain type finds what is drawn on it");
		await PlaceAsync(cut, 1, 0);

		await Assert.That(cut.FindAll(".map-placing")).IsEmpty();
		cut.WaitForAssertion(() =>
		{
			if (!Uri.UnescapeDataString(_api.PicturesAsked[^1]).Contains("details=tile@1,0=l:land/overworld/mill:1|l")) throw new InvalidOperationException("not asked yet");
		});
		await Assert.That(await CommandsAsync(cut)).IsEquivalentTo(["@world/paint/tile #59/1,0,0=land/overworld/mill:1"]);
	}

	[Test]
	public async Task ThePictureGoesOnBeingPutDownUntilItIsStoppedAndNeedsTerrain()
	{
		var cut = await ItemsAsync();
		await cut.Find(".map-picker-picture").ClickAsync();
		await cut.Find(".map-placing input[type=checkbox]").ChangeAsync(true);

		await PlaceAsync(cut, 5, 5);
		await Assert.That(cut.Find(".map-placing").TextContent).Contains("NavMapItemNoGround(5, 5)");
		await PlaceAsync(cut, 0, 0);
		await PlaceAsync(cut, 1, 0);
		await Assert.That(cut.Find(".map-placing button").TextContent.Trim()).IsEqualTo("NavMapItemStop");
		await cut.Find(".map-placing button").ClickAsync();

		await Assert.That(cut.FindAll(".map-placing")).IsEmpty();
		await Assert.That((await CommandsAsync(cut)).Length).IsEqualTo(2);
	}

	[Test]
	public async Task AnItemIsDraggedMovedByKeysAndTakenOff()
	{
		var cut = await ItemsAsync();
		await cut.Find(".map-picker-picture").ClickAsync();
		await PlaceAsync(cut, 0, 0);
		var canvas = cut.FindComponent<MapCanvas>();

		var dragged = await cut.InvokeAsync(() => canvas.Instance.Dragged("item:0,0", MapLayout.Cell * canvas.Instance.Zoom, 0));
		await Assert.That(dragged).IsEqualTo("item:1,0");
		var refused = await cut.InvokeAsync(() => canvas.Instance.Dragged("item:1,0", 5 * MapLayout.Cell * canvas.Instance.Zoom, 0));
		await Assert.That(refused).IsNotEqualTo("item:6,0").Because("nothing is painted there");
		var nudged = await cut.InvokeAsync(() => canvas.Instance.Nudged("item:1,0", -1, 0, big: false, resize: false));
		await Assert.That(nudged).IsEqualTo("item:0,0");
		await Click(cut, "NavMapItemRemove");

		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)");
	}

	[Test]
	public async Task ThePlaceFieldsFollowTheLevelOnShow()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find(".map-room--place").ClickAsync();
		await Assert.That(cut.Find(".map-builder input").GetAttribute("value")).IsEqualTo("Old Mill");

		await cut.Find("[aria-label=NavMapLevelUp]").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-builder-head").TextContent.MarkupMatches("NavMapPlaceAt(0, 1) NavMapLevel(1)"));
		cut.WaitForAssertion(() => AssertPlaceNameEmpty(cut));
	}

	private static void AssertPlaceNameEmpty(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut)
	{
		if (cut.Find(".map-builder input").GetAttribute("value") != "") throw new InvalidOperationException("the place fields still hold level 0's place");
	}

	[Test]
	public async Task APlacesSouthSideReadsTheWallItSharesWithThePlaceBelow()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find(".map-room--place").ClickAsync();

		var selects = cut.FindComponents<MudBlazor.MudSelect<string>>();
		await cut.InvokeAsync(() => selects[0].Instance.ValueChanged.InvokeAsync("s"));

		await Assert.That(cut.FindComponents<MudBlazor.MudSelect<string>>()[1].Instance.Value).IsEqualTo(MapWallKinds.Wall)
			.Because("the wall between 0,1 and 0,0 is listed once, as the north side of 0,0");
	}

	[Test]
	public async Task AHexMapDrawsHexagonsWithWallsOnTheirSixSides()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 62));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));

		await Assert.That(PlacesIn(cut, ".map-place")).IsEqualTo(3);
		await Assert.That(cut.FindAll("path.map-place").Select(places => places.GetAttribute("d")!.Split('M', StringSplitOptions.RemoveEmptyEntries)).SelectMany(places => places))
			.All(place => place.Split(' ').Length == 6).Because("each place has six corners");
		await Assert.That(cut.FindAll("polygon.map-box").Count).IsEqualTo(1).Because("the camp is drawn as a hexagon inside its place");
		await Assert.That(cut.FindAll("rect.map-box")).IsEmpty();
		await Assert.That(cut.FindAll("line.map-grid")).IsEmpty().Because("the hexagons are the grid");
		await Assert.That(cut.FindAll("line.map-wall").Count).IsEqualTo(3);
		await Assert.That(cut.FindAll("line.map-wall--lock").Count).IsEqualTo(1);
		var oneWay = cut.Find("line.map-oneway");
		await Assert.That(double.Parse(oneWay.GetAttribute("y2")!, System.Globalization.CultureInfo.InvariantCulture))
			.IsLessThan(double.Parse(oneWay.GetAttribute("y1")!, System.Globalization.CultureInfo.InvariantCulture))
			.Because("one way out north points up the screen");

		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find(".map-room--place").ClickAsync();
		await Assert.That(cut.Find("#map-place-title").TextContent).IsEqualTo("NavMapPlaceAt(1, 0)");
		var selects = cut.FindComponents<MudBlazor.MudSelect<string>>();
		await cut.InvokeAsync(() => selects[0].Instance.ValueChanged.InvokeAsync("sw"));
		await Assert.That(cut.FindComponents<MudBlazor.MudSelect<string>>()[1].Instance.Value).IsEqualTo(MapWallKinds.Wall)
			.Because("the ford's south-west side is the camp's north-east side");
		await Assert.That(cut.FindComponents<MudBlazor.MudTextField<string>>().Select(field => field.Instance.Value)).Contains("Reeds.");
	}

	[Test]
	public async Task APointyHexPlaceStartsOnASideItHas()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 63));
		cut.WaitForAssertion(() => cut.Find("path.map-place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find(".map-room--place").ClickAsync();

		await Assert.That(cut.FindComponents<MudBlazor.MudSelect<string>>()[0].Instance.Value).IsEqualTo("ne")
			.Because("north is a corner on a pointy hex map, not a side");
		await cut.InvokeAsync(() => cut.FindComponents<MudBlazor.MudSelect<string>>()[1].Instance.ValueChanged.InvokeAsync(MapWallKinds.Wall));
		await Click(cut, "NavMapReview");
		await Assert.That(cut.FindAll(".map-review-commands").Select(commands => commands.TextContent))
			.IsEquivalentTo(["@world/wall #63/1,0,0/ne=wall"]);
	}

	[Test]
	public async Task AGraphMapDrawsItsWaysBetweenPlacesWithNoGrid()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 64));
		cut.WaitForAssertion(() => cut.Find("line.map-way"));

		await Assert.That(PlacesIn(cut, ".map-place")).IsEqualTo(2);
		await Assert.That(cut.FindAll("line.map-grid")).IsEmpty().Because("a graph map's places are joined by its ways alone");
		var ways = cut.FindAll("line.map-way:not(.map-way--climb)");
		await Assert.That(ways.Count).IsEqualTo(3);
		await Assert.That(ways.Count(way => way.GetAttribute("marker-end") is { Length: > 0 })).IsEqualTo(1)
			.Because("only the shrine path has no way back");
		await Assert.That(cut.FindAll("line.map-way--wall").Count).IsEqualTo(1);
		var climbs = cut.FindAll("line.map-way--climb");
		await Assert.That(climbs.All(climb => climb.GetAttribute("marker-end") is { Length: > 0 })).IsTrue()
			.Because("a way to another level is an arrow out of its place");
		var rises = climbs.Select(climb => double.Parse(climb.GetAttribute("y2")!, CultureInfo.InvariantCulture) - double.Parse(climb.GetAttribute("y1")!, CultureInfo.InvariantCulture)).ToList();
		await Assert.That(rises.Count(rise => rise < 0)).IsEqualTo(1).Because("the stair to the level above points up the page");
		await Assert.That(rises.Count(rise => rise > 0)).IsEqualTo(1).Because("the cellar below points down it, apart from the stair");
		await Assert.That(cut.FindAll("text.map-way-name").Select(name => name.TextContent))
			.IsEquivalentTo(["Old Road", "Back", "Shrine Path", "NavMapWayToLevel(Stair, NavMapLevel(1))", "NavMapWayToLevel(Cellar, NavMapLevel(-1))"]);
		await Assert.That(cut.Find("line.map-way--wall title").TextContent).IsEqualTo("Shrine Path: Brambles.");
		var spoken = cut.FindAll("ul.visually-hidden li").Select(item => item.TextContent).ToList();
		await Assert.That(spoken.Count).IsEqualTo(5).Because("a screen reader cannot read the drawing, so every way is listed beside it");
		await Assert.That(spoken).Contains(item => item.EndsWith("NavMapWayLeads(Cellar, NavMapLevel(-1))"));
		await Assert.That(spoken).Contains(item => item.StartsWith("Barrow: NavMapWayLeads(Back, "));
		await Assert.That(spoken).Contains("Camp: NavMapWayLeads(Old Road, Barrow)").Because("an unnamed place is told by the room on it");
		await Assert.That(spoken).Contains("Barrow: NavMapWayLeads(Shrine Path, NavMapCell(0, 3)), NavMapSideStatewall: Brambles.")
			.Because("a walled way is heard as walled, with why");
	}

	[Test]
	public async Task AGraphPlaceListsItsWaysAndLinksWallsAndRemovesThem()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 64));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find("[data-room-id='place:3,0']").ClickAsync();

		await Assert.That(cut.Find("#map-place-title").TextContent).IsEqualTo("NavMapPlaceAt(3, 0)");
		await Assert.That(cut.FindAll(".map-builder-list li").Select(item => item.TextContent.Replace("NavMapUnlink", "").Trim()))
			.IsEquivalentTo(["NavMapWayLeads(Back, 0,0,0)", "NavMapWayLeads(Shrine Path, 0,3,0) · NavMapSideStatewall"]);
		var selects = cut.FindComponents<MudBlazor.MudSelect<string>>();
		await Assert.That(selects[1].Instance.Value).IsEqualTo("back").Because("a graph place's first way is chosen, not a side");
		await cut.InvokeAsync(() => selects[1].Instance.ValueChanged.InvokeAsync("shrine_path"));
		await Assert.That(cut.FindComponents<MudBlazor.MudSelect<string>>()[2].Instance.Value).IsEqualTo(MapWallKinds.Wall);
		await Assert.That(cut.FindComponents<MudBlazor.MudTextField<string>>().Select(field => field.Instance.Value)).Contains("Brambles.");
		await cut.InvokeAsync(() => cut.FindComponents<MudBlazor.MudSelect<string>>()[2].Instance.ValueChanged.InvokeAsync("open"));

		var names = cut.FindComponents<MudBlazor.MudTextField<string>>().Single(field => field.Instance.Label == "NavMapWayNames");
		await cut.InvokeAsync(() => names.Instance.ValueChanged.InvokeAsync("Ridgeway;ridge"));
		var back = cut.FindComponents<MudBlazor.MudTextField<string>>().Single(field => field.Instance.Label == "NavMapWayBack");
		await cut.InvokeAsync(() => back.Instance.ValueChanged.InvokeAsync("Down"));
		// The way's x, y and z come just before its names.
		var numbers = cut.FindComponents<MudBlazor.MudNumericField<int>>().ToList();
		var z = numbers.FindLastIndex(field => field.Instance.Label == "z");
		await cut.InvokeAsync(() => numbers[z - 1].Instance.ValueChanged.InvokeAsync(5));
		await Click(cut, "NavMapLink");
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapUnlink").ClickAsync();
		await Click(cut, "NavMapReview");

		await Assert.That(cut.FindAll(".map-review-commands").Select(commands => commands.TextContent)).IsEquivalentTo([
			"@world/wall #64/3,0,0/shrine_path=open",
			"@world/link #64/3,0,0=3,5,0,Ridgeway;ridge,Down",
			"@world/link #64/3,0,0/back",
		]);
	}

	/// <summary>The graph map with its camp at 0,0 and its barrow at 3,0, being edited.</summary>
	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> EditDownsAsync()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 64));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		return cut;
	}

	private static IEnumerable<string?> ChosenPlaces(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) =>
		cut.FindAll(".map-room--place.map-room--selected").Select(place => place.GetAttribute("data-room-id"));

	private static IEnumerable<string> ReviewedCommands(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) =>
		cut.FindAll(".map-review-commands").SelectMany(commands => commands.TextContent.Split('\n'));

	[Test]
	public async Task PlacesAreAddedAlongALineFromTheChosenOneAndOneClickAddsTheNext()
	{
		var cut = await EditDownsAsync();
		await cut.Find("[data-room-id='place:3,0']").ClickAsync();
		await Tool(cut, "NavMapSpotsPath");

		await DrawAsync(cut, (5, 0), (9, 0));

		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapSpotsAdded(3)");
		await Assert.That(ChosenPlaces(cut)).IsEquivalentTo(["place:5,0", "place:7,0", "place:9,0"]);

		await DrawAsync(cut, (9, 2), (9, 2));

		await Assert.That(ChosenPlaces(cut)).IsEquivalentTo(["place:9,2"]);
		await Click(cut, "NavMapReview");
		await Assert.That(ReviewedCommands(cut).Where(command => command.StartsWith("@world/link", StringComparison.Ordinal))).IsEquivalentTo([
			"@world/link #64/3,0,0=5,0,0,East;e,West;w", "@world/link #64/5,0,0=7,0,0,East;e,West;w", "@world/link #64/7,0,0=9,0,0,East;e,West;w",
			"@world/link #64/9,0,0=9,2,0,North;n,South;s",
		]);
	}

	[Test]
	public async Task PlacesChosenTogetherMoveTogetherAndStopWhereAnotherStands()
	{
		var cut = await EditDownsAsync();
		await cut.Find("[data-room-id='place:3,0']").ClickAsync();
		var canvas = cut.FindComponent<MapCanvas>();

		var refused = await cut.InvokeAsync(() => canvas.Instance.Dragged("place:3,0", -3 * MapLayout.Cell * canvas.Instance.Zoom, 0));

		await Assert.That(refused).IsNull();
		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapSpotsBlocked(0, 0)");

		await cut.Find("[data-room-id='place:0,0']").ClickAsync(new MouseEventArgs { ShiftKey = true });
		await Assert.That(cut.Find("#map-places-title").TextContent).IsEqualTo("NavMapSpotsTitle(2)");
		var moved = await cut.InvokeAsync(() => canvas.Instance.Dragged("place:3,0", MapLayout.Cell * canvas.Instance.Zoom, -2 * MapLayout.Cell * canvas.Instance.Zoom));

		await Assert.That(moved).IsEqualTo("place:4,2");
		await Assert.That(ChosenPlaces(cut)).IsEquivalentTo(["place:1,2", "place:4,2"]);
		await Click(cut, "NavMapReview");
		await Assert.That(ReviewedCommands(cut)).IsEquivalentTo(["@world/move #64/0,0,0 3,0,0=1,2,0"]);
	}

	[Test]
	public async Task MorePlacesThanOneMoveTakesStayWhereTheyAre()
	{
		_api.DownsMore = MapPlan.MostMoved + 1;
		var cut = await EditDownsAsync();
		await Tool(cut, "NavMapSpotsChoose");
		await DrawAsync(cut, (0, 10), (99, 60));

		await cut.InvokeAsync(() => cut.FindComponent<MapMoveBy>().Instance.OnMove.InvokeAsync((0, 1, 0)));

		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo($"NavMapSpotsTooMany({MapPlan.MostMoved})");
		await Assert.That(cut.Find("#map-places-title").TextContent).IsEqualTo($"NavMapSpotsTitle({MapPlan.MostMoved + 1})");
	}

	[Test]
	public async Task ChosenPlacesTheViewLeftBehindNeitherMoveNorGo()
	{
		var cut = await EditDownsAsync();
		await cut.Find("[data-room-id='place:3,0']").ClickAsync();
		await cut.Find("[data-room-id='place:0,0']").ClickAsync(new MouseEventArgs { ShiftKey = true });
		var move = cut.FindComponent<MapMoveBy>().Instance.OnMove;
		var erase = cut.FindComponent<MapPlaces>().Instance.OnErase;
		var canvas = cut.FindComponent<MapCanvas>().Instance;
		// The places around 19,19: the window read for it holds neither.
		var layout = new MapLayout(WorldMapApiHandler.DownsMap);
		var (x, y) = layout.PlaceCentre(19, 19);
		await cut.InvokeAsync(() => canvas.OnView.InvokeAsync(layout.PlacesIn(x - 1, y - 1, x + 1, y + 1)));

		await cut.InvokeAsync(() => move.InvokeAsync((0, 1, 0)));

		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapSpotsBeyond");
		await cut.InvokeAsync(() => erase.InvokeAsync());
		await Assert.That(cut.Find(".map-editbar-count").TextContent).IsEqualTo("NavMapChangesWaiting(0)");
	}

	[Test]
	public async Task NothingMovesOnTheMapWhileThePlanIsReviewed()
	{
		var cut = await EditDownsAsync();
		await cut.Find("[data-room-id='place:3,0']").ClickAsync();
		var canvas = cut.FindComponent<MapCanvas>().Instance;
		await cut.InvokeAsync(() => canvas.Dragged("place:3,0", 0, -2 * MapLayout.Cell * canvas.Zoom));
		await Click(cut, "NavMapReview");

		await Assert.That(await cut.InvokeAsync(() => canvas.Dragged("place:3,2", MapLayout.Cell * canvas.Zoom, 0))).IsNull();
		await Assert.That(await cut.InvokeAsync(() => canvas.Nudged("place:3,2", 1, 0, false, false))).IsNull();

		await Assert.That(ReviewedCommands(cut)).IsEquivalentTo(["@world/move #64/3,0,0=3,2,0"]);
	}

	[Test]
	public async Task SeveralPlacesAreNamedAndErasedTogether()
	{
		var cut = await EditDownsAsync();
		await Tool(cut, "NavMapSpotsChoose");
		await DrawAsync(cut, (0, 0), (3, 0));
		await Assert.That(ChosenPlaces(cut)).IsEquivalentTo(["place:0,0", "place:3,0"]);

		var names = cut.FindComponents<MudBlazor.MudTextField<string>>().Single(field => field.Instance.Label == "NavMapGroupNames");
		await cut.InvokeAsync(() => names.Instance.ValueChanged.InvokeAsync("Old Camp\nMound"));
		await Assert.That(cut.FindAll(".map-room--place .map-room-name").Select(name => name.TextContent)).IsEquivalentTo(["Old Camp", "Mound"]);
		await cut.InvokeAsync(() => names.Instance.ValueChanged.InvokeAsync("One\nTwo\nThree"));
		await Assert.That(names.Instance.ErrorText).IsEqualTo("NavMapSpotsNamesCount(3, 2)");

		await Click(cut, "NavMapSpotsErase");

		await Assert.That(cut.FindAll(".map-room--place")).IsEmpty();
		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapSpotsErased(2)");
	}

	[Test]
	public async Task ANewPlaceNeedsATerrainTypeAndOneIsAddedOnAFreeSpotFromThePanel()
	{
		var cut = await EditDownsAsync();
		await Tool(cut, "NavMapSpotsBlock");
		var terrain = cut.FindComponent<MapTerrainSelect>();
		await Assert.That(terrain.Instance.Value).IsNotEmpty().Because("the map has terrain to start with");
		await cut.InvokeAsync(() => terrain.Instance.ValueChanged.InvokeAsync(""));

		await DrawAsync(cut, (0, 3), (2, 5));

		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapSpotsTerrainFirst");
		await cut.InvokeAsync(() => terrain.Instance.ValueChanged.InvokeAsync("moor"));
		await DrawAsync(cut, (0, 3), (2, 5));
		await Assert.That(cut.Find(".map-tools-hint").TextContent).IsEqualTo("NavMapSpotsAdded(4)");

		await Tool(cut, "NavMapSpotsNone");
		await cut.InvokeAsync(() => cut.FindComponent<MapCanvas>().Instance.OnCell.InvokeAsync((-2, 0)));
		await Click(cut, "NavMapSpotsAdd");
		await Assert.That(ChosenPlaces(cut)).IsEquivalentTo(["place:-2,0"]);
	}

	[Test]
	public async Task APlacesDownSideReadsTheLockOfTheLevelBelow()
	{
		Arrange();
		_api.WildsEditable = true;
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find(".map-room--place").ClickAsync();

		var selects = cut.FindComponents<MudBlazor.MudSelect<string>>();
		await cut.InvokeAsync(() => selects[0].Instance.ValueChanged.InvokeAsync("d"));

		await Assert.That(cut.FindComponents<MudBlazor.MudSelect<string>>()[1].Instance.Value).IsEqualTo(MapWallKinds.Lock)
			.Because("the map source lists the up side of the place below as this place's down side");
		await Assert.That(cut.Find(".map-builder").TextContent).Contains("NavMapSideLockNote");
		await cut.InvokeAsync(() => cut.FindComponents<MudBlazor.MudSelect<string>>()[1].Instance.ValueChanged.InvokeAsync(MapWallKinds.Lock));
		await Click(cut, "NavMapReview");
		await Assert.That(cut.FindAll(".map-review-commands").Select(commands => commands.TextContent))
			.IsEquivalentTo(["@world/wall #59/0,1,0/d=lock,A trapdoor."]).Because("setting it again keeps the side locked, and its key");
	}

	private async Task<IRenderedComponent<SharpMUSH.Client.Pages.WorldMap>> EditWorksAsync(bool authorized = false)
	{
		Arrange();
		if (authorized) AddAuthorization().SetAuthorized("Sailor");
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		return cut;
	}

	/// <summary>The page under a dialog provider, editing the harbour works with one room dug in the plan.</summary>
	private async Task<IRenderedComponent<Bunit.Rendering.ContainerFragment>> PlannedAsync()
	{
		Arrange();
		var cut = Render(builder =>
		{
			builder.OpenComponent<MudBlazor.MudDialogProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<SharpMUSH.Client.Pages.WorldMap>(1);
			builder.AddAttribute(2, nameof(SharpMUSH.Client.Pages.WorldMap.Id), (int?)55);
			builder.CloseComponent();
		});
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.Find("button.map-cell[aria-label='NavMapCell(1, 0)']").ClickAsync();
		await cut.Find(".map-builder input").InputAsync("Boathouse");
		await cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapAddToPlan").ClickAsync();
		return cut;
	}

	private static AngleSharp.Dom.IElement BarButton(IRenderedComponent<Bunit.Rendering.ContainerFragment> cut, string label) =>
		cut.FindAll(".map-editbar button").Single(button => button.TextContent.Trim() == label);

	[Test]
	public async Task APlanIsReviewedFromTheBarOverThePage()
	{
		var cut = await PlannedAsync();

		await BarButton(cut, "NavMapReview").ClickAsync();

		await Assert.That(cut.Find(".map-review-commands").TextContent).Contains("@dig Boathouse");
		await Assert.That(BarButton(cut, "NavMapReview").HasAttribute("disabled")).IsTrue().Because("the plan is under review already");
	}

	[Test]
	public async Task DiscardingAPlanAsksFirst()
	{
		var cut = await PlannedAsync();

		await cut.StartClickAsync(BarButton(cut, "NavMapDiscard"));
		cut.WaitForAssertion(() => cut.Find(".mud-dialog"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".mud-dialog").TextContent).Contains("NavMapUnappliedBody(Harbour works)");
		await cut.FindAll(".mud-dialog button").Single(button => button.TextContent.Trim() == "Cancel").ClickAsync();
		cut.WaitForState(() => cut.FindAll(".mud-dialog").Count == 0, TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(1)")
			.Because("Cancel keeps the plan");

		await cut.StartClickAsync(BarButton(cut, "NavMapDiscard"));
		cut.WaitForAssertion(() => cut.Find(".mud-dialog"), TimeSpan.FromSeconds(5));
		await cut.FindAll(".mud-dialog button").Single(button => button.TextContent.Trim() == "NavMapDiscard").ClickAsync();
		cut.WaitForState(() => cut.FindAll(".map-builder").Count == 0, TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task LeavingThePageWithAPlanAsksFirst()
	{
		var cut = await PlannedAsync();
		var nav = Services.GetRequiredService<NavigationManager>();

		nav.NavigateTo("/wiki");
		cut.WaitForAssertion(() => cut.Find(".mud-dialog"), TimeSpan.FromSeconds(5));
		await Assert.That(nav.Uri).DoesNotEndWith("/wiki").Because("the page waits for the answer");
		await cut.FindAll(".mud-dialog button").Single(button => button.TextContent.Trim() == "Cancel").ClickAsync();
		await Assert.That(await SettledAsync(nav, 1)).IsEquivalentTo([NavigationState.Prevented]).Because("Cancel stays");
		cut.WaitForState(() => cut.FindAll(".mud-dialog").Count == 0, TimeSpan.FromSeconds(5));

		nav.NavigateTo("/wiki");
		cut.WaitForAssertion(() => cut.Find(".mud-dialog"), TimeSpan.FromSeconds(5));
		await cut.FindAll(".mud-dialog button").Single(button => button.TextContent.Trim() == "NavMapDiscard").ClickAsync();
		await Assert.That(await SettledAsync(nav, 2)).IsEquivalentTo([NavigationState.Succeeded, NavigationState.Prevented])
			.Because("Discard lets the page go");
	}

	/// <summary>
	/// The outcomes of the page's navigations once <paramref name="count"/> have settled. A navigation goes on after the
	/// dialog's answer is in, with nothing for bUnit to render, so this waits on the history itself.
	/// </summary>
	private static async Task<List<NavigationState>> SettledAsync(NavigationManager nav, int count)
	{
		var history = () => ((BunitNavigationManager)nav).History.Select(entry => entry.State).ToList();
		for (var waited = 0; history().Count < count && waited < 50; waited++) await Task.Delay(100);
		return history();
	}

	/// <summary>Presses a button of the editor's panel or of the bar over the page.</summary>
	private static Task Click(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll(".map-builder button, .map-editbar button").First(button => button.TextContent.Trim() == label).ClickAsync();

	[Test]
	public async Task ABuilderRenamesAndDescribesARoomFromItsOwnDescription()
	{
		var cut = await EditWorksAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Lighthouse").ClickAsync();

		cut.WaitForState(() => cut.Find(".map-builder textarea").GetAttribute("value") == "Whitewashed.\nA lamp above.");
		await cut.Find(".map-builder input").ChangeAsync("Old light");
		await cut.Find(".map-builder textarea").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Whitewashed.\nThe lamp is out." });
		await Click(cut, "NavMapReview");

		await Assert.That(cut.FindAll(".map-review-commands").Select(commands => commands.TextContent)).IsEquivalentTo(
			["@name #11=Old light", "&DESCRIBE #11=Whitewashed.%rThe lamp is out."]);
		await Assert.That(cut.Find(".map-review").TextContent).Contains("NavMapPlanRename(Lighthouse, Old light)");
		await Assert.That(_api.Commands).IsEmpty();
	}

	[Test]
	public async Task ABuilderRenamesAnExitDestroysAnotherAndOpensAWayToARoomOnTheMap()
	{
		var cut = await EditWorksAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Lighthouse").ClickAsync();

		await Assert.That(cut.FindAll(".map-builder-list [aria-label^=NavRowMore]")).Count().IsEqualTo(1)
			.Because("the builder does not control the way up");
		await cut.Find(".map-builder-list [aria-label^=NavRowMore]").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".kit-rowmenu-item"));
		await cut.FindAll(".kit-rowmenu-item").Single(item => item.TextContent.Trim() == "NavMapRename").ClickAsync();
		await cut.FindAll(".map-builder-list input").Single().InputAsync("Seaward;sea");
		await cut.FindAll(".map-builder-list button").First(button => button.TextContent.Trim() == "NavMapSetName").ClickAsync();
		await Assert.That(cut.Find(".map-builder").TextContent).Contains("Seaward");

		// No select is open in a test, so the room goes in through the select's own field.
		await cut.InvokeAsync(() => cut.FindComponents<MudBlazor.MudSelect<string>>()
			.Single(select => select.Instance.Class?.Contains("map-builder-join") == true)
			.Instance.ValueChanged.InvokeAsync("#10"));
		await Assert.That(cut.FindAll(".map-builder input").Select(input => input.GetAttribute("value"))).Contains("South;s")
			.Because("the quay is south of the lighthouse, and the old South is Seaward now");
		await Assert.That(cut.Find(".map-builder").TextContent).Contains("NavMapExitTaken").Because("the quay has a North already");
		await cut.FindAll(".map-builder input").Single(input => input.GetAttribute("value") == "North;n").InputAsync("Lighthouse steps;steps");
		await Click(cut, "NavMapAddToPlan");
		await Click(cut, "NavMapReview");

		await Assert.That(cut.FindAll(".map-review-commands").Select(commands => commands.TextContent)).IsEquivalentTo(
			["@name #31=Seaward;sea", "@open South;s=#10,Lighthouse steps;steps,#11"]);
	}

	[Test]
	public async Task TheListOfRoomsToJoinIsMadeWhenItsFieldIsReached()
	{
		var cut = await EditWorksAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Lighthouse").ClickAsync();
		var join = cut.FindComponents<MudBlazor.MudSelect<string>>().Single(select => select.Instance.Class?.Contains("map-builder-join") == true);
		await Assert.That(join.FindComponents<MudBlazor.MudSelectItem<string>>()).IsEmpty();

		await cut.Find(".map-builder-join input").FocusInAsync(new());

		var listed = cut.FindComponents<MudBlazor.MudSelectItem<string>>().Select(item => item.Instance.Value).Distinct().ToList();
		await Assert.That(listed).Contains("#10");
		await Assert.That(listed).DoesNotContain("#11").Because("a room is not joined to itself");
	}

	[Test]
	public async Task RoomsCanBeAddedOnTheMapTabWhileARoomIsChosen()
	{
		var cut = await EditWorksAsync();
		await cut.Find(".map-room--here").ClickAsync();
		await Assert.That(cut.FindAll("#map-tray-title")).IsEmpty();

		await TabAsync(cut, "Map");

		await Assert.That(cut.FindAll("#map-tray-title")).Count().IsEqualTo(1);
	}

	[Test]
	public async Task ChoosingAPlaceOpensItsFieldsExceptOnATabThatUsesThePlace()
	{
		Arrange();
		(_api.WildsEditable, _api.WildsTiles) = (true, Tiles("land/overworld"));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find("canvas.map-pictures"));
		await Press(cut, "NavMapEdit");
		await Assert.That(Shown()).IsEqualTo("map-tab-Chosen");

		await TabAsync(cut, "Map");
		await PlaceAsync(cut, 1, 0);
		await Assert.That(Shown()).IsEqualTo("map-tab-Chosen");
		await Assert.That(cut.Find("#map-place-title").TextContent).IsEqualTo("NavMapPlaceAt(1, 0)");

		await TabAsync(cut, "Map");
		await PlaceAsync(cut, 1, 0);
		await Assert.That(Shown()).IsEqualTo("map-tab-Chosen").Because("the place already chosen was chosen again");

		await TabAsync(cut, "Land");
		await PlaceAsync(cut, 0, 0);
		await Assert.That(Shown()).IsEqualTo("map-tab-Land").Because("a place is chosen there to paint it");

		await cut.Find("#map-tab-Land").KeyDownAsync(new KeyboardEventArgs { Key = "Home" });
		await Assert.That(Shown()).IsEqualTo("map-tab-Chosen");

		string Shown() => cut.FindAll("[role=tab][aria-selected=true]").Single().Id!;
	}

	[Test]
	public async Task ARoomNameTheGameWouldRefuseIsNotPlanned()
	{
		var cut = await EditWorksAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Lighthouse").ClickAsync();

		await cut.Find(".map-builder input").ChangeAsync("Old [light]");

		await Assert.That(cut.Find(".map-builder").TextContent).Contains("NavMapNameCharacter");
		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)");
		await Assert.That(cut.FindAll(".map-editbar button").Single(button => button.TextContent.Trim() == "NavMapReview").HasAttribute("disabled")).IsTrue();
	}

	private (IRenderedComponent<MapSettings> Settings, MapPlan Plan) PictureSettings(string? reality = null)
	{
		Arrange();
		var plan = new MapPlan(WorldMapApiHandler.IsleWorksMap with { Reality = reality });
		var settings = Render<MapSettings>(parameters => parameters
			.Add(p => p.Plan, plan)
			.Add(p => p.Folds, ["name"]));
		return (settings, plan);
	}

	private static async Task ChooseLibraryPictureAsync(IRenderedComponent<MapSettings> settings)
	{
		await settings.Find("[aria-label=NavMapSettingsLibrary]").ClickAsync();
		settings.WaitForAssertion(() => settings.Find(".map-settings-tile"));
		// Not awaited: the click ends only once the picture's size has been read.
		_ = settings.Find(".map-settings-tile").ClickAsync();
	}

	[Test]
	public async Task ThePictureOfOneRealityLeavesTheSizeOfTheMapAlone()
	{
		var (settings, plan) = PictureSettings("umbra");
		var size = JSInterop.Setup<double[]?>("SharpMUSH.imageSize", _ => true).SetResult([1600, 900]);

		await ChooseLibraryPictureAsync(settings);

		settings.WaitForState(() => plan.Changes.Count > 0);
		await Assert.That(size.Invocations).IsEmpty();
		await Assert.That(plan.Preview().Backdrop).IsEqualTo("/api/wiki-assets/8/chart.png");
		await Assert.That(plan.Preview().Size!).IsEquivalentTo([900.0, 640.0]);
	}

	[Test]
	public async Task ASizeTypedWhileThePictureIsReadIsKept()
	{
		var (settings, plan) = PictureSettings();
		var size = JSInterop.Setup<double[]?>("SharpMUSH.imageSize", _ => true);
		await ChooseLibraryPictureAsync(settings);
		settings.WaitForState(() => size.Invocations.Count == 1);

		await settings.FindComponents<MudNumericField<double?>>()[0].Find("input").ChangeAsync("800");
		size.SetResult([1600, 900]);
		await settings.InvokeAsync(() => { });

		await Assert.That(plan.Preview().Size!).IsEquivalentTo([800.0, 640.0]);
	}

	[Test]
	public async Task APictureChosenForTheMapGivesItItsSize()
	{
		var (settings, plan) = PictureSettings();
		JSInterop.Setup<double[]?>("SharpMUSH.imageSize", _ => true).SetResult([1600, 900]);

		await ChooseLibraryPictureAsync(settings);

		settings.WaitForState(() => plan.Preview().Size is [1600, 900]);
	}

	[Test]
	public async Task DetailsOpenOnOneMapAreClosedOnTheNext()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));
		await cut.Find(".map-room--place").ClickAsync();
		await Assert.That(cut.FindAll(".map-details:not(.map-details--waiting)")).HasSingleItem();

		cut.Render(parameters => parameters.Add(p => p.Id, 50));

		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await Assert.That(cut.FindAll(".map-details:not(.map-details--waiting)")).IsEmpty();
	}

	[Test]
	public async Task TheDetailsOfAPlaceCloseByTheirButtonAndByEscape()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room--place"));

		await cut.Find(".map-room--place").ClickAsync();
		await Assert.That(cut.FindAll(".map-details:not(.map-details--waiting)")).HasSingleItem();
		await cut.Find(".map-details [aria-label=NavMapPaletteClose]").ClickAsync();
		await Assert.That(cut.FindAll(".map-details:not(.map-details--waiting)")).IsEmpty();

		await cut.Find(".map-room--place").ClickAsync();
		await Assert.That(cut.FindAll(".map-details:not(.map-details--waiting)")).HasSingleItem();
		await cut.Find(".map-sheet").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
		await Assert.That(cut.FindAll(".map-details:not(.map-details--waiting)")).IsEmpty();
	}

	[Test]
	public async Task AnEmptyCellIsJoinedToTheRoomStraightBesideItNotTheOneChosen()
	{
		var cut = await EditWorksAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Quay").ClickAsync();

		await cut.Find("button.map-cell[aria-label='NavMapCell(1, 1)']").ClickAsync();
		await cut.Find(".map-builder input").InputAsync("Boathouse");
		await Click(cut, "NavMapAddToPlan");
		await Click(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-review-commands").TextContent).Contains("@open East;e=<Boathouse>,West;w,#11")
			.Because("the quay is only at the cell's corner; the lighthouse is beside it");
	}

	[Test]
	public async Task APlanLargerThanTheQuotaLeftCannotBeApplied()
	{
		_api.BuildsLeft = 2;
		var cut = await EditWorksAsync();
		await cut.Find("button.map-cell[aria-label='NavMapCell(1, 0)']").ClickAsync();
		await cut.Find(".map-builder input").InputAsync("Boathouse");
		await Click(cut, "NavMapAddToPlan");
		await Click(cut, "NavMapReview");

		await Assert.That(cut.Find(".map-builder-warning").TextContent).IsEqualTo("NavMapQuotaShort(3, 2)");
		await Assert.That(cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapApply(1)").HasAttribute("disabled"))
			.IsTrue();
	}

	[Test]
	public async Task ApplyingKeepsTheChosenRoomAndItsLevel()
	{
		var cut = await EditWorksAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Lighthouse").ClickAsync();
		await cut.Find(".map-builder-x input").ChangeAsync("5");
		await Click(cut, "NavMapReview");
		await Click(cut, "NavMapApply(1)");

		cut.WaitForAssertion(() => cut.Find(".map-applied"));
		await Assert.That(cut.Find(".map-builder-title").TextContent).IsEqualTo("Lighthouse");
	}

	[Test]
	public async Task NewMapCreatesTheObjectGivesItAKindAndOpensIt()
	{
		Arrange();
		_api.Here = new("#0", "Room Zero", null) { CanBuild = true };
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>();
		cut.WaitForAssertion(() => cut.FindAll(".map-list button").First(button => button.TextContent.Trim() == "NavMapNewMap"));

		await cut.FindAll(".map-list button").First(button => button.TextContent.Trim() == "NavMapNewMap").ClickAsync();
		await cut.Find(".map-new-form input").InputAsync("Docks");
		await cut.FindAll(".map-new-form button").First(button => button.TextContent.Trim() == "NavMapCreate").ClickAsync();

		cut.WaitForState(() => _api.Commands.Count == 2);
		await Assert.That(_api.Commands).IsEquivalentTo(["@create Docks", "&MAP`KIND #91=compass"]);
		var navigation = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
		cut.WaitForState(() => navigation.Uri.EndsWith("/map/91", StringComparison.Ordinal));
	}

	[Test]
	public async Task NewMapIsOfferedOnlyToACharacterWhoMayBuild()
	{
		Arrange();
		_api.Here = new("#10", "Quay", WorldMapApiHandler.Harbour);
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await Assert.That(cut.FindAll(".map-list button").Select(button => button.TextContent.Trim())).DoesNotContain("NavMapNewMap");
	}

	[Test]
	public async Task EditingASparseMapOffersOnlyTheCellsBesideItsRooms()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 56));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();

		await Assert.That(cut.FindAll("button.map-cell")).Count().IsEqualTo(16)
			.Because("the eight cells around each room, not the hundred million in the square between them");
	}

	[Test]
	public async Task MovingARoomShowsItWhereItWillBe()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Lighthouse").ClickAsync();
		await Assert.That(cut.Find(".map-builder-x input").GetAttribute("value")).IsEqualTo("0");

		await cut.Find("button.map-cell[aria-label='NavMapCell(1, 1)']").ClickAsync();
		await cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapMoveHere(Lighthouse)").ClickAsync();

		await Assert.That(cut.Find(".map-builder-x input").GetAttribute("value")).IsEqualTo("1").Because("the fields follow the room");
		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(1)");
		await Assert.That(_api.Commands).IsEmpty();
	}

	[Test]
	public async Task DraggingARoomPlansItsMoveToTheCellItLandsIn()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		var canvas = cut.FindComponent<MapCanvas>();
		var zoom = canvas.Instance.Zoom;

		await Assert.That(cut.FindAll("button.map-room[data-map-drag]")).Count().IsEqualTo(3).Because("each room of the builder's on the level on show may be dragged, the shed waiting below the map too");
		await cut.InvokeAsync(() => canvas.Instance.Dragged("#11", 2.4 * MapLayout.Cell * zoom, 0));

		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(1)");
		await Assert.That(cut.Find("[role=status][aria-live=polite]").TextContent).IsEqualTo("NavMapMovedTo(Lighthouse, 2, 1)")
			.Because("the move is read out, to the nearest cell");
		await Assert.That(_api.Commands).IsEmpty();
	}

	[Test]
	public async Task ARoomCannotBeDraggedOntoAnother()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		var canvas = cut.FindComponent<MapCanvas>();

		await cut.InvokeAsync(() => canvas.Instance.Dragged("#11", 0, MapLayout.Cell * canvas.Instance.Zoom));

		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)");
		await Assert.That(cut.Find("[role=status][aria-live=polite]").TextContent).IsEqualTo("NavMapTaken(Lighthouse)");
	}

	[Test]
	public async Task TheChosenRoomMovesAndGrowsByArrowKeys()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 55));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Lighthouse").ClickAsync();
		var canvas = cut.FindComponent<MapCanvas>();

		await Assert.That(cut.FindAll(".map-handle")).Count().IsEqualTo(4).Because("the chosen room shows its four corners");
		await cut.InvokeAsync(() => canvas.Instance.Nudged("#11", 1, 0, big: false, resize: false));
		await cut.InvokeAsync(() => canvas.Instance.Nudged("#11", 1, 0, big: false, resize: true));

		await Assert.That(cut.Find(".map-builder-x input").GetAttribute("value")).IsEqualTo("1");
		await Assert.That(cut.Find("[role=status][aria-live=polite]").TextContent).IsEqualTo("NavMapResizedTo(Lighthouse, 2, 1)");
		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(2)").Because("a place and a size");
	}

	[Test]
	public async Task APinMovesByArrowKeysButIsNotGivenASize()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 65));
		cut.WaitForAssertion(() => cut.Find(".map-room"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();
		var canvas = cut.FindComponent<MapCanvas>();

		await cut.InvokeAsync(() => canvas.Instance.Nudged("#60", 0, 0, big: false, resize: true));
		await cut.InvokeAsync(() => canvas.Instance.Nudged("#60", 1, 0, big: false, resize: true));

		await Assert.That(cut.Find(".map-editbar-count").TextContent).Contains("NavMapChangesWaiting(0)").Because("Ford has no size to change");
	}

	[Test]
	public async Task OnAPictureADragStopsAtTheEdgeAndARoomStoredPastItIsDrawnOnIt()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 65));
		cut.WaitForAssertion(() => cut.Find(".map-room"));
		await cut.FindAll("button").First(button => button.TextContent.Trim() == "NavMapEdit").ClickAsync();

		await Assert.That(cut.FindAll("rect.map-edge-line")).Count().IsEqualTo(1).Because("the picture's edge is drawn while editing");
		await Assert.That(cut.Find(".map-builder").TextContent).Contains("NavMapOutsideCheck(Saltpans)");

		var canvas = cut.FindComponent<MapCanvas>();
		await cut.InvokeAsync(() => canvas.Instance.Dragged("#60", 5000 * canvas.Instance.Zoom, 0));

		await Assert.That(cut.Find("[role=status][aria-live=polite]").TextContent).IsEqualTo("NavMapMovedTo(Ford, 900, 390) NavMapAtEdge")
			.Because("a pin's point stops on the picture's edge");

		await cut.FindAll("button.map-room").First(room => room.TextContent.Trim() == "Saltpans").ClickAsync();
		await cut.FindAll(".map-builder button").First(button => button.TextContent.Trim() == "NavMapBringInside").ClickAsync();

		await Assert.That(cut.Find(".map-builder-x input").GetAttribute("value")).IsEqualTo("840").Because("its whole box is on the 900-pixel picture");
		await Assert.That(cut.Find(".map-builder").TextContent).DoesNotContain("NavMapOutsideCheck");
	}

	[Test]
	public async Task APictureFromAnHttpAddressIsNotLoaded()
	{
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 54));
		cut.WaitForAssertion(() => cut.Find(".map-room"));

		await Assert.That(cut.FindAll("image.map-backdrop")).IsEmpty();
		await Assert.That(cut.FindAll(".map-room--pin")).IsEmpty();
	}

	private static readonly MapOverlayDto Overlay = new("tabletop/tokens", "Tabletop", "api/plugins/tabletop/ui/Tabletop.dll", typeof(TabletopOverlay).FullName!, ["tabletop.*"]);

	private static AngleSharp.Dom.IElement OverlayButton(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut) => cut.Find(".map-overlays button");

	[Test]
	public async Task APluginsOverlayIsDrawnOnTheFlatMapAndTheReaderMayTakeItAway()
	{
		(_api.Overlays, _api.OverlayAssembly) = ([Overlay], await File.ReadAllBytesAsync(typeof(TabletopOverlay).Assembly.Location));
		JSInterop.Mode = JSRuntimeMode.Loose;
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));

		cut.WaitForAssertion(() => cut.Find(".map-overlay-panels[class] .ttop-panel"));
		await Assert.That(cut.FindAll(".map-room").Count).IsGreaterThan(0).Because("the map stays under it");
		await Assert.That(cut.FindAll(".ttop").Count).IsEqualTo(1);
		await Assert.That(OverlayButton(cut).GetAttribute("aria-pressed")).IsEqualTo("true");

		await OverlayButton(cut).ClickAsync(new MouseEventArgs());

		cut.WaitForAssertion(() => { if (cut.FindAll(".ttop, .ttop-panel").Count > 0) throw new InvalidOperationException("The overlay is still there."); });
		await Assert.That(JSInterop.Invocations.Any(call => call.Arguments.Contains("map-overlays-hidden") && call.Arguments.Contains("tabletop/tokens"))).IsTrue();
	}

	[Test]
	public async Task AnOverlayThatCannotBeLoadedIsLeftOutAndThePageSaysSo()
	{
		_api.Overlays = [Overlay];
		JSInterop.Mode = JSRuntimeMode.Loose;
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));

		cut.WaitForAssertion(() => cut.Find(".map-overlays + .map-note, .map-note[role=status]"));
		await Assert.That(OverlayButton(cut).HasAttribute("disabled")).IsTrue();
		await Assert.That(cut.FindAll(".map-room").Count).IsGreaterThan(0);
	}

	private static readonly MapViewDto View = new("map-3d/levels", "3D", "api/plugins/map-3d/ui/Map3D.dll", typeof(Map3DView).FullName!);

	private static AngleSharp.Dom.IElement Chip(IRenderedComponent<SharpMUSH.Client.Pages.WorldMap> cut, string label) =>
		cut.FindAll(".map-views [role=radio]").Single(chip => chip.TextContent.Trim() == label);

	/// <summary>The view's script, as the page calls it: the calls its drawing gets are recorded.</summary>
	private BunitJSModuleInterop Drawing()
	{
		var drawing = JSInterop.SetupModule(_ => true).SetupModule("open", _ => true);
		drawing.Mode = JSRuntimeMode.Loose;
		drawing.Setup<double[]>("show", _ => true).SetResult([0.55, 0.2, 0, 1]);
		return drawing;
	}

	[Test]
	public async Task WithNoPluginViewsThereIsNothingToSwitch()
	{
		Arrange();

		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await Assert.That(cut.FindAll(".map-views")).IsEmpty();
	}

	[Test]
	public async Task APluginsViewTakesTheFlatMapsPlaceAndIsRememberedInTheBrowser()
	{
		(_api.Views, _api.ViewAssembly) = ([View], await File.ReadAllBytesAsync(typeof(Map3DView).Assembly.Location));
		Arrange();
		var drawing = Drawing();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room"));

		await Chip(cut, "3D").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".m3d canvas"));
		cut.WaitForState(() => drawing.Invocations["places"].Count == 2, TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".map-room")).IsEmpty();
		await Assert.That(cut.FindAll(".m3d-spread input").Select(slider => slider.GetAttribute("value"))).IsEquivalentTo(["55", "20"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await cut.FindAll(".m3d-spread input")[1].InputAsync(new ChangeEventArgs { Value = "75" });
		await Assert.That(drawing.Invocations["fade"].Single().Arguments).IsEquivalentTo(new object?[] { 0.75 });
		await Assert.That(JSInterop.Invocations.Any(call => call.Arguments.Contains("map-view") && call.Arguments.Contains("map-3d/levels"))).IsTrue();
		await Assert.That(cut.Find(".map-legend").TextContent).Contains("Deep water").Because("the view told the page which places it drew");
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AnOverlayIsDrawnInAViewThatHasRoomForItAndLeftOutOfOneWithout(bool room)
	{
		(_api.Views, _api.ViewAssembly) = ([View with { Overlays = room }], await File.ReadAllBytesAsync(typeof(Map3DView).Assembly.Location));
		(_api.Overlays, _api.OverlayAssembly) = ([Overlay], await File.ReadAllBytesAsync(typeof(TabletopOverlay).Assembly.Location));
		JSInterop.Mode = JSRuntimeMode.Loose;
		Arrange();
		var drawing = Drawing();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".ttop-panel"));

		await Chip(cut, "3D").ClickAsync();
		cut.WaitForState(() => drawing.Invocations["places"].Count == 2, TimeSpan.FromSeconds(5));

		await Assert.That(cut.FindAll("[data-map-plane] .ttop").Count).IsEqualTo(room ? 1 : 0);
		await Assert.That(cut.FindAll(".ttop-panel, .map-overlays button").Count).IsEqualTo(room ? 2 : 0);
		await Assert.That(drawing.Invocations["putUp"].First().Arguments.Count).IsEqualTo(1).Because("the walls and doors go to the script as one list");

		await Chip(cut, "NavMapViewFlat").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".map-room"));
		cut.WaitForState(() => cut.FindAll(".ttop-panel").Count == 1, TimeSpan.FromSeconds(5));
	}

	[Test]
	public async Task The3DViewDrawsTheMapsTilePicturesAndMaySlantOrLeaveThem()
	{
		(_api.Views, _api.ViewAssembly) = ([View], await File.ReadAllBytesAsync(typeof(Map3DView).Assembly.Location));
		Arrange();
		_api.WildsTiles = Tiles("land/overworld");
		var drawing = Drawing();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));

		await Chip(cut, "3D").ClickAsync();
		cut.WaitForState(() => drawing.Invocations["pictures"].Count == 2, TimeSpan.FromSeconds(5));

		await Assert.That(drawing.Invocations["lend"].Single().Arguments[0]!.ToString()!).EndsWith("/js/map/view.js");
		await Assert.That(_api.PicturesAsked.Count(asked => asked.Contains("apart=true"))).IsEqualTo(2).Because("each of the two levels is read once");
		await cut.FindAll(".m3d-button").First(button => button.TextContent.Trim() == "2.5D").ClickAsync();
		await cut.FindAll(".m3d-button").First(button => button.TextContent.Trim() == "Tile pictures").ClickAsync();
		await Assert.That(drawing.Invocations["slant"].Single().Arguments).IsEquivalentTo(new object?[] { true });
		await Assert.That(drawing.Invocations["tiles"].Single().Arguments).IsEquivalentTo(new object?[] { false });
		await Assert.That(cut.FindAll(".m3d-buttons [aria-pressed=true]").Select(button => button.TextContent.Trim())).IsEquivalentTo(["2.5D"]);
	}

	[Test]
	[Arguments(false, "32", "16")]
	[Arguments(true, "64", "64")]
	public async Task PicturesTooLargeForTheBrowserAreReadAtHalfTheSizeFromThenOn(bool ownSet, string above, string aboveNearer)
	{
		(_api.Views, _api.ViewAssembly) = ([View], await File.ReadAllBytesAsync(typeof(Map3DView).Assembly.Location));
		Arrange();
		_api.WildsTiles = Tiles("land/overworld") with { LevelSets = ownSet ? [new(1, "land/harbour")] : [] };
		var drawing = Drawing();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-place"));
		await Chip(cut, "3D").ClickAsync();
		cut.WaitForState(() => drawing.Invocations["pictures"].Count == 2, TimeSpan.FromSeconds(5));

		await CallAsync("Detail", 64);
		await Assert.That(Sizes()).IsEquivalentTo(["64", "64"]);
		await CallAsync("TooLarge", 0);
		await Assert.That(Sizes()).IsEquivalentTo(["32", above]);
		var asked = _api.PicturesAsked.Count;
		await CallAsync("TooLarge", 0);
		await CallAsync("Detail", 128);

		await Assert.That(Sizes()).IsEquivalentTo(["16", aboveNearer]).Because("the browser said it again, and coming nearer does not ask for more than it can hold; another tile set keeps its size");
		await Assert.That(_api.PicturesAsked.Count).IsEqualTo(asked + 4);

		List<string> Sizes() => [.. _api.PicturesAsked.TakeLast(2).Select(query => System.Web.HttpUtility.ParseQueryString(query)["detail"]!)];

		// The view comes from the plugin's own assembly, so it is called as the browser calls it: by name.
		Task CallAsync(string name, int value) => cut.InvokeAsync(() =>
		{
			var reference = JSInterop.Invocations["open"].Single().Arguments.Single(argument => argument?.GetType().Name.StartsWith("DotNetObjectReference", StringComparison.Ordinal) == true)!;
			var view = reference.GetType().GetProperty("Value")!.GetValue(reference)!;
			return (Task)view.GetType().GetMethod(name)!.Invoke(view, [value])!;
		});
	}

	[Test]
	public async Task WhatIsChosenInAViewIsChosenOnThePage()
	{
		(_api.Views, _api.ViewAssembly) = ([View], await File.ReadAllBytesAsync(typeof(Map3DView).Assembly.Location));
		Arrange();
		var drawing = Drawing();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 59));
		cut.WaitForAssertion(() => cut.Find(".map-room"));
		await Chip(cut, "3D").ClickAsync();
		cut.WaitForState(() => drawing.Invocations["places"].Count == 2, TimeSpan.FromSeconds(5));

		var frame = cut.FindComponent<MapViewFrame>().Instance;
		await cut.InvokeAsync(() => frame.ChoosePlaceAsync(new MapViewPlace(0, 0, 1)));

		cut.WaitForState(() => cut.Find(".map-room-panel").TextContent.Contains("Lookout"));
		await Assert.That(frame.State.Level).IsEqualTo(1);
		await Assert.That(frame.State.Place).IsEqualTo(new MapViewPlace(0, 0, 1));
		await Assert.That(frame.State.Room).IsNull();

		await cut.Find(".map-details [aria-label=NavMapPaletteClose]").ClickAsync();
		await Assert.That(cut.FindAll(".map-room-panel")).IsEmpty();
		await Assert.That(frame.State.Place).IsNull();
	}

	[Test]
	public async Task AViewThatCannotBeLoadedSaysSoAndLeadsBackToTheFlatMap()
	{
		_api.Views = [View];
		Arrange();
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await Chip(cut, "3D").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-view button"));
		await Assert.That(cut.Find(".map-view").TextContent).Contains("NavMapViewFailed");

		await cut.Find(".map-view button").ClickAsync();
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));
		await Assert.That(cut.FindAll(".map-view")).IsEmpty();
	}

	[Test]
	public async Task AViewThatThrowsSaysSoAndLeavesThePageStanding()
	{
		(_api.Views, _api.ViewAssembly) = ([View], await File.ReadAllBytesAsync(typeof(Map3DView).Assembly.Location));
		Arrange();
		JSInterop.SetupModule(_ => true).SetupModule("open", _ => true).Setup<double[]>("show", _ => true)
			.SetException(new Microsoft.JSInterop.JSException("the shader did not compile"));
		var cut = Render<SharpMUSH.Client.Pages.WorldMap>(parameters => parameters.Add(p => p.Id, 50));
		cut.WaitForAssertion(() => cut.Find(".map-room--here"));

		await Chip(cut, "3D").ClickAsync();

		cut.WaitForState(() => cut.Find(".map-view").TextContent.Contains("NavMapViewFailed"));
		await Assert.That(cut.Find(".map-tree").TextContent).Contains("Harbour");
	}
}

public class MapLayoutTests
{
	private static MapDto Map(string kind, MapRoomDto[] rooms, MapExitDto[] exits, string? here = null) =>
		new(new("#50", "Test", kind, null), null, rooms, exits, here, false);

	private static MapExitDto Exit(int id, string name, string from, string to) => new($"#{id}", name, [], from, to, null);

	[Test]
	public async Task ACoordinateMapPutsNorthUp()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "South", [0, 0, 0], null), new("#2", "North", [0, 1, 0], null)], []));

		await Assert.That(layout.Rooms["#2"].Y).IsLessThan(layout.Rooms["#1"].Y);
		await Assert.That(layout.Rooms["#2"].X).IsEqualTo(layout.Rooms["#1"].X);
	}

	[Test]
	public async Task ARoomSizeCoversMoreCellsNorthAndEastOfItsCorner()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Hall", [0, 0, 0], [2, 3]), new("#2", "Cell", [0, 0, 0], null)], []));

		await Assert.That(layout.Rooms["#1"].Width).IsEqualTo(2 * MapLayout.Cell);
		await Assert.That(layout.Rooms["#1"].Height).IsEqualTo(3 * MapLayout.Cell);
		await Assert.That(layout.Rooms["#1"].Y + layout.Rooms["#1"].Height).IsEqualTo(layout.Rooms["#2"].Y + layout.Rooms["#2"].Height)
			.Because("both stand on the same south-west cell");
	}

	[Test]
	public async Task ACompassMapPlacesRoomsByTheirExits()
	{
		var layout = new MapLayout(Map(MapKinds.Compass,
			[new("#1", "Gate", null, null), new("#2", "Road", null, null), new("#3", "Tower top", null, null), new("#4", "Well", null, null)],
			[Exit(10, "North", "#1", "#2"), new("#11", "Climb", ["u"], "#2", "#3", null), Exit(12, "West", "#4", "#1")], here: "#1"));

		await Assert.That(layout.Rooms["#2"].Y).IsLessThan(layout.Rooms["#1"].Y);
		await Assert.That(layout.Rooms["#3"].Level).IsEqualTo(1);
		await Assert.That(layout.Rooms["#4"].X).IsGreaterThan(layout.Rooms["#1"].X)
			.Because("west from the well reaches the gate, so the well is east of it");
		await Assert.That(layout.Rooms.Values.All(room => room.Placed)).IsTrue();
	}

	[Test]
	public async Task ACompassMapKeepsAStoredCell()
	{
		var layout = new MapLayout(Map(MapKinds.Compass,
			[new("#1", "Gate", [5, 5, 0], null), new("#2", "Road", null, null)], [Exit(10, "n", "#1", "#2")]));

		await Assert.That(layout.Rooms["#1"].X).IsEqualTo(5 * MapLayout.Cell);
		await Assert.That(layout.Rooms["#2"].X).IsEqualTo(5 * MapLayout.Cell);
		await Assert.That(layout.Rooms["#2"].Y).IsEqualTo(layout.Rooms["#1"].Y - MapLayout.Cell);
	}

	[Test]
	public async Task ACompassHexMapStepsToTheHexagonsAnExitFaces()
	{
		var layout = new MapLayout(Map(MapKinds.Compass,
			[new("#1", "Ford", [2, 2, 0], null), new("#2", "Bank", null, null), new("#3", "Reeds", null, null)],
			[Exit(10, "ne", "#1", "#2"), Exit(11, "Southwest", "#1", "#3")]) with
		{ Space = new(MapSpaces.Hex, -5, -5, 5, 5, [0]) });

		await Assert.That(layout.Spot(layout.Rooms["#2"])).IsEqualTo((3.0, 2.0, 0)).Because("a hex's northeast side faces (x+1, y)");
		await Assert.That(layout.Spot(layout.Rooms["#3"])).IsEqualTo((1.0, 2.0, 0)).Because("a hex's southwest side faces (x-1, y)");
	}

	[Test]
	public async Task ACompassPointyHexMapStepsToTheHexagonsAnExitFaces()
	{
		var layout = new MapLayout(Map(MapKinds.Compass,
			[new("#1", "Ford", [2, 2, 0], null), new("#2", "Bank", null, null), new("#3", "Reeds", null, null)],
			[Exit(10, "ne", "#1", "#2"), Exit(11, "North", "#2", "#3")]) with
		{ Space = new(MapSpaces.PointyHex, -5, -5, 5, 5, [0]) });

		await Assert.That(layout.Spot(layout.Rooms["#2"])).IsEqualTo((2.0, 3.0, 0)).Because("a pointy hex's northeast side faces (x, y+1)");
		await Assert.That(layout.Spot(layout.Rooms["#3"])).IsEqualTo((1.0, 5.0, 0)).Because("north goes round a corner to (x-1, y+2)");
	}

	[Test]
	public async Task ExitNamesGiveAHexMapsAxialSteps()
	{
		await Assert.That(CompassPlaces.Direction(new("#1", "Northeast", [], "#1", "#2", null), MapSpaces.Hex)).IsEqualTo((1, 0, 0));
		await Assert.That(CompassPlaces.Direction(new("#1", "Out", ["sw"], "#1", "#2", null), MapSpaces.Hex)).IsEqualTo((-1, 0, 0));
		await Assert.That(CompassPlaces.Direction(new("#1", "East", [], "#1", "#2", null), MapSpaces.Hex)).IsEqualTo((2, -1, 0))
			.Because("east goes round a flat hex's corner");
		await Assert.That(CompassPlaces.Direction(new("#1", "Northeast", [], "#1", "#2", null), MapSpaces.PointyHex)).IsEqualTo((0, 1, 0));
		await Assert.That(CompassPlaces.Direction(new("#1", "East", [], "#1", "#2", null), MapSpaces.PointyHex)).IsEqualTo((1, 0, 0));
		await Assert.That(CompassPlaces.Direction(new("#1", "n", [], "#1", "#2", null), MapSpaces.PointyHex)).IsEqualTo((-1, 2, 0))
			.Because("north goes round a pointy hex's corner");
	}

	[Test]
	public async Task AnUnconnectedCompassWingIsDrawnApart()
	{
		var layout = new MapLayout(Map(MapKinds.Compass,
			[new("#1", "A", null, null), new("#2", "B", null, null), new("#3", "C", null, null)], [Exit(10, "east", "#1", "#2")]));

		var cells = layout.Rooms.Values.Select(room => (room.X, room.Y, room.Level)).ToList();
		await Assert.That(cells.Distinct().Count()).IsEqualTo(3);
	}

	[Test]
	public async Task AGraphMapCentresARoomOnItsPoint()
	{
		var layout = new MapLayout(Map(MapKinds.Graph, [new("#1", "Square", [200, 100], null), new("#2", "Nowhere", null, null)], []));

		await Assert.That(layout.Rooms["#1"].X + layout.Rooms["#1"].Width / 2).IsEqualTo(200);
		await Assert.That(layout.Rooms["#2"].Placed).IsFalse();
		await Assert.That(layout.Unplaced(0).Single().Room.Id).IsEqualTo("#2");
	}

	[Test]
	public async Task ARoomInsideAnotherIsDrawnOverIt()
	{
		// Room Zero sized 3 x 3 pixels at (1, 1), inside Room One's box at (0, 0): drawn first, it was hidden under it.
		var layout = new MapLayout(Map(MapKinds.Graph, [new("#0", "Room Zero", [1, 1], [3, 3]), new("#87", "Room One", [0, 0], null)], []));

		await Assert.That(layout.On(0).Select(room => room.Room.Id)).IsEquivalentTo(["#87", "#0"])
			.Because("both are drawn");
		await Assert.That(layout.On(0).First().Room.Id).IsEqualTo("#87").Because("the larger room is drawn first, so the smaller one stays in view");
		await Assert.That(layout.Rooms["#0"].Width).IsEqualTo(MapLayout.MinGraphRoom)
			.Because("a room a few pixels across is still drawn large enough to see and choose");
		await Assert.That(layout.Rooms["#0"].X + layout.Rooms["#0"].Width / 2).IsEqualTo(1);
	}

	[Test]
	public async Task AnUnplacedRoomIsDrawnOnTheLevelItsExitsReach()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates,
			[new("#1", "Hall", [0, 0, 0], null), new("#2", "Attic", [0, 0, 1], null), new("#3", "Crawlspace", null, null), new("#4", "Shed", null, null)],
			[Exit(10, "Hatch", "#2", "#3")]));

		await Assert.That(layout.Unplaced(1).Select(room => room.Room.Id)).IsEquivalentTo(["#3"]);
		await Assert.That(layout.Unplaced(0).Select(room => room.Room.Id)).IsEquivalentTo(["#4"])
			.Because("a room no exit joins to the map is drawn on the ground level");
	}

	[Test]
	public async Task ASpotIsWhereTheMapDrewTheRoom()
	{
		var compass = new MapLayout(Map(MapKinds.Compass,
			[new("#1", "Gate", [5, 5, 0], null), new("#2", "Road", null, null), new("#3", "Loft", null, null)],
			[Exit(10, "n", "#1", "#2"), Exit(11, "up", "#2", "#3")]));
		var hall = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Hall", [2, 3, 0], [2, 3])], []));
		var yard = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Yard", [0, 0, 0], [1, 1])], []));
		var square = new MapLayout(Map(MapKinds.Graph, [new("#1", "Square", [200, 100], null)], []));

		await Assert.That(compass.Spot(compass.Rooms["#2"])).IsEqualTo((5.0, 6.0, 0)).Because("Road has no cell stored; its exit puts it there");
		await Assert.That(compass.Spot(compass.Rooms["#3"])).IsEqualTo((5.0, 6.0, 1));
		await Assert.That(hall.Spot(hall.Rooms["#1"])).IsEqualTo((2.0, 3.0, 0)).Because("a room's spot is its south-west cell");
		await Assert.That(double.IsNegative(yard.Spot(yard.Rooms["#1"]).Y)).IsFalse().Because("the Y field would show -0");
		await Assert.That(square.Spot(square.Rooms["#1"])).IsEqualTo((200.0, 100.0, 0));
	}

	[Test]
	public async Task ExitNamesAndAliasesGiveTheirDirection()
	{
		await Assert.That(CompassPlaces.Direction(new("#1", "Out", ["o"], "#1", "#2", null))).IsNull();
		await Assert.That(CompassPlaces.Direction(new("#1", "Ladder", ["U"], "#1", "#2", null))).IsEqualTo((0, 0, 1));
		await Assert.That(CompassPlaces.Direction(new("#1", "Southwest", [], "#1", "#2", null))).IsEqualTo((-1, -1, 0));
	}

	[Test]
	public async Task StoredPlacesWidenTheDrawingAndAddTheirLevels()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Camp", [0, 0, 0], null)], []) with
		{
			Space = new(MapSpaces.Square, -3, -2, 4, 5, [-1, 0]),
		});

		await Assert.That(layout.Levels).IsEquivalentTo([-1, 0]);
		await Assert.That(layout.Bounds(0)).IsEqualTo((-3 * MapLayout.Cell, -6 * MapLayout.Cell, 5 * MapLayout.Cell, 2 * MapLayout.Cell));
		await Assert.That(layout.Bounds(0, includePlaces: false)).IsEqualTo((0d, -MapLayout.Cell, MapLayout.Cell, 0d));
		await Assert.That(new MapLayout(Map(MapKinds.Graph, [], []) with { Space = new(MapSpaces.Square, 0, 0, 1, 1, [0]) }).Space).IsNull()
			.Because("a picture places rooms by its pixels, not by cells");
		await Assert.That(new MapLayout(Map(MapKinds.Coordinates, [], []) with { Space = new("octagon", 0, 0, 1, 1, [0]) }).Space).IsNull()
			.Because("this portal draws square, hex and graph places only");
		await Assert.That(new MapLayout(Map(MapKinds.Coordinates, [], []) with { Space = new(MapSpaces.Graph, 0, 0, 1, 1, [0]) }).HasWays).IsTrue();
	}

	[Test]
	[Arguments(MapSpaces.Square)]
	[Arguments(MapSpaces.Hex)]
	[Arguments(MapSpaces.PointyHex)]
	public async Task AnIconRepeatedAtThePlacesRepeatFallsInTheMiddleOfEveryPlace(string kind)
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [], []) with { Space = new(kind, -60, -60, 60, 60, [0]) });
		var (across, down) = layout.PlaceRepeat;

		foreach (var (x, y) in from x in Enumerable.Range(-60, 121) from y in Enumerable.Range(-60, 121) select (x, y))
		{
			var first = !layout.IsHex ? layout.PlaceCentre(0, 0) : layout.IsPointy ? layout.PlaceCentre(0, y & 1) : layout.PlaceCentre(x & 1, 0);
			var (cx, cy) = layout.PlaceCentre(x, y);
			var (columns, rows) = ((cx - first.X) / across, (cy - first.Y) / down);
			if (Math.Abs(columns - Math.Round(columns)) + Math.Abs(rows - Math.Round(rows)) > 1e-6) Assert.Fail($"({x}, {y}) is {columns} across and {rows} down");
		}
		await Task.CompletedTask;
	}

	[Test]
	public async Task AHexMapsPlacesAreFlatToppedHexagonsAtTheirAxialCoordinates()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Camp", [1, 0, 0], null)], []) with
		{
			Space = new(MapSpaces.Hex, -2, -2, 2, 2, [0]),
		});
		var (s, h) = (MapLayout.HexSide, MapLayout.HexHeight);

		await Assert.That(layout.IsHex).IsTrue();
		await Assert.That(layout.PlaceCentre(0, 1)).IsEqualTo((0d, -h)).Because("north is a row up");
		await Assert.That(layout.PlaceCentre(1, 0)).IsEqualTo((1.5 * s, -h / 2)).Because("northeast is a column east and half a row up");
		foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, -1), (-1, 1), (-2, 2), (2, -2), (0, -2) })
		{
			var (cx, cy) = layout.PlaceCentre(x, y);
			await Assert.That(layout.PlaceAt(cx, cy)).IsEqualTo((x, y));
			await Assert.That(layout.PlaceAt(cx + 0.9 * h / 2, cy)).IsEqualTo((x, y)).Because("a point inside the hexagon is on it");
		}
		await Assert.That(layout.PlaceAt(0.95 * s, 0)).IsEqualTo((0, 0));
		await Assert.That(layout.PlaceAt(1.05 * s, -h / 4)).IsEqualTo((1, 0)).Because("past the east corner is the northeast place");

		var camp = layout.Rooms["#1"];
		await Assert.That((camp.X + camp.Width / 2, camp.Y + camp.Height / 2)).IsEqualTo(layout.PlaceCentre(1, 0));
		await Assert.That(layout.Spot(camp)).IsEqualTo((1d, 0d, 0));

		await Assert.That(layout.HexEdge(0, 0, "e")).IsNull();
		var north = layout.HexEdge(0, 0, "n")!.Value;
		await Assert.That(new[] { north.Y1, north.Y2, north.Dx, north.Dy }.Select(value => Math.Round(value, 9)))
			.IsEquivalentTo([Math.Round(-h / 2, 9), Math.Round(-h / 2, 9), 0d, -1d]);
		var southwest = layout.HexEdge(1, 0, "sw")!.Value;
		var northeast = layout.HexEdge(0, 0, "ne")!.Value;
		await Assert.That(Math.Abs(southwest.X1 - northeast.X2) + Math.Abs(southwest.Y1 - northeast.Y2)
				+ Math.Abs(southwest.X2 - northeast.X1) + Math.Abs(southwest.Y2 - northeast.Y1)).IsLessThan(1e-9)
			.Because("a place's southwest edge is its neighbour's northeast edge");

		// The places' box runs from the west corner of the west column to the east corner of the east one, and from the
		// north side of the north-east corner's place to the south side of the south-west one's.
		var bounds = layout.Bounds(0);
		await Assert.That(bounds.Left).IsEqualTo(-3 * s - s);
		await Assert.That(bounds.Right).IsEqualTo(3 * s + s);
		await Assert.That(bounds.Top).IsEqualTo(-(2 + 1) * h - h / 2);
		await Assert.That(bounds.Bottom).IsEqualTo((2 + 1) * h + h / 2);

		var view = layout.PlacesIn(-s, -h, s, h);
		await Assert.That(view.Left <= -1 && view.Right >= 1 && view.Bottom <= -1 && view.Top >= 1).IsTrue()
			.Because($"a view around the middle holds the places around it, not {view}");
	}

	[Test]
	public async Task APointyHexMapsPlacesArePointyToppedHexagonsAtTheirAxialCoordinates()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Camp", [0, 1, 0], null)], []) with
		{
			Space = new(MapSpaces.PointyHex, -2, -2, 2, 2, [0]),
		});
		var (s, h) = (MapLayout.HexSide, MapLayout.HexHeight);

		await Assert.That((layout.IsHex, layout.IsPointy)).IsEqualTo((true, true));
		await Assert.That(layout.PlaceCentre(1, 0)).IsEqualTo((h, -0d)).Because("east is a place's width east");
		await Assert.That(layout.PlaceCentre(0, 1)).IsEqualTo((h / 2, -1.5 * s)).Because("northeast is a row up and half a place east");
		foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, -1), (-1, 1), (-2, 2), (2, -2), (0, -2) })
		{
			var (cx, cy) = layout.PlaceCentre(x, y);
			await Assert.That(layout.PlaceAt(cx, cy)).IsEqualTo((x, y));
			await Assert.That(layout.PlaceAt(cx, cy - 0.9 * s)).IsEqualTo((x, y)).Because("a point inside the hexagon is on it");
		}
		await Assert.That(layout.PlaceAt(0.1 * s, -1.05 * s)).IsEqualTo((0, 1)).Because("past the north corner, to its east, is the northeast place");

		var camp = layout.Rooms["#1"];
		await Assert.That((camp.X + camp.Width / 2, camp.Y + camp.Height / 2)).IsEqualTo(layout.PlaceCentre(0, 1));
		await Assert.That(layout.Spot(camp)).IsEqualTo((0d, 1d, 0));

		await Assert.That(layout.HexEdge(0, 0, "n")).IsNull();
		var east = layout.HexEdge(0, 0, "e")!.Value;
		await Assert.That(new[] { east.X1, east.X2, east.Dx, east.Dy }.Select(value => Math.Round(value, 9)))
			.IsEquivalentTo([Math.Round(h / 2, 9), Math.Round(h / 2, 9), 1d, 0d]);
		var southwest = layout.HexEdge(0, 1, "sw")!.Value;
		var northeast = layout.HexEdge(0, 0, "ne")!.Value;
		await Assert.That(Math.Abs(southwest.X1 - northeast.X2) + Math.Abs(southwest.Y1 - northeast.Y2)
				+ Math.Abs(southwest.X2 - northeast.X1) + Math.Abs(southwest.Y2 - northeast.Y1)).IsLessThan(1e-9)
			.Because("a place's southwest edge is its neighbour's northeast edge");

		var bounds = layout.Bounds(0);
		await Assert.That((bounds.Left, bounds.Right)).IsEqualTo(((-2 - 1) * h - h / 2, (2 + 1) * h + h / 2));
		await Assert.That((bounds.Top, bounds.Bottom)).IsEqualTo((-3 * s - s, 3 * s + s));
		var view = layout.PlacesIn(-h, -s, h, s);
		await Assert.That(view.Left <= -1 && view.Right >= 1 && view.Bottom <= -1 && view.Top >= 1).IsTrue()
			.Because($"a view around the middle holds the places around it, not {view}");
	}

	[Test]
	public async Task AWindowOfPlacesIsTheViewAndHalfAgainWithinTheStoredPlacesAndAtMost128ASide()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [], []) with
		{
			Space = new(MapSpaces.Square, -1000, -1000, 1000, 1000, [0]),
		});

		await Assert.That(layout.Window((0, 0, 9, 9))).IsEqualTo((-5, -5, 14, 14));
		await Assert.That(layout.Window((-1000, -1000, -991, -991))).IsEqualTo((-1000, -1000, -986, -986));
		await Assert.That(layout.Window((-200, 0, 199, 9))).IsEqualTo((-64, -5, 63, 14))
			.Because("a view wider than one read holds is read around its middle");
		await Assert.That(layout.Window((2000, 0, 2010, 10))).IsNull();
		await Assert.That(MapLayout.CellsIn(-1, -2 * MapLayout.Cell + 1, MapLayout.Cell, 0)).IsEqualTo((-1, 0, 1, 1));
	}

	[Test]
	public async Task PlacesReadAlreadyHoldAViewInsideThemOrTheMostOneReadMayHold()
	{
		var layout = new MapLayout(Map(MapKinds.Coordinates, [], []) with
		{
			Space = new(MapSpaces.Square, -1000, -1000, 1000, 1000, [0, 1]),
		});
		var read = new MapCellsDto(0, -5, -5, 14, 14, [], [], false);

		await Assert.That(layout.Holds(read, 0, (0, 0, 9, 9))).IsTrue();
		await Assert.That(layout.Holds(read, 1, (0, 0, 9, 9))).IsFalse().Because("it is another level's");
		await Assert.That(layout.Holds(read, 0, (10, 0, 19, 9))).IsFalse();
		await Assert.That(layout.Holds(null, 0, (5000, 5000, 5001, 5001))).IsTrue().Because("there is nothing there to read");
		var widest = new MapCellsDto(0, -64, -5, 63, 14, [], [], false);
		await Assert.That(layout.Holds(widest, 0, (-200, 0, 199, 9))).IsTrue();
	}

	[Test]
	public async Task ARegionIsPlacedAsARoomIs()
	{
		var map = Map(MapKinds.Coordinates, [new("#1", "Quay", [0, 0, 0], null)], []);
		var layout = new MapLayout(map with
		{
			Regions = [new("#60", "Old Town", [2, 0, 0], [2, 2]), new("#61", "Docks", null, null)],
		});

		await Assert.That(layout.Rooms["#60"].Region).IsTrue();
		await Assert.That(layout.Rooms["#60"].X).IsEqualTo(2 * MapLayout.Cell);
		await Assert.That(layout.Rooms["#60"].Width).IsEqualTo(2 * MapLayout.Cell);
		await Assert.That(layout.Rooms["#61"].Placed).IsFalse();
		await Assert.That(layout.Unplaced(0).Select(room => room.Room.Name)).IsEquivalentTo(["Docks"]);
	}

	[Test]
	public async Task APictureMapDrawsEveryRoomOnThePicture()
	{
		var layout = new MapLayout(Map(MapKinds.Graph,
			[new("#1", "Pier", [-40, 50], null), new("#2", "Hall", [390, 290], [100, 60]), new("#3", "Giant", [200, 150], [900, 900])], []) with
		{ Size = [400, 300] });

		await Assert.That((layout.Rooms["#1"].X + layout.Rooms["#1"].Width / 2, layout.Rooms["#1"].Outside)).IsEqualTo((0.0, true))
			.Because("a room with no size is a point, kept on the picture");
		await Assert.That((layout.Rooms["#2"].X, layout.Rooms["#2"].Y, layout.Rooms["#2"].Outside)).IsEqualTo((300.0, 240.0, true))
			.Because("a box reaching past the edge is drawn against it");
		await Assert.That((layout.Rooms["#3"].Width, layout.Rooms["#3"].Height)).IsEqualTo((400.0, 300.0));
		await Assert.That(layout.Bounds(0, includeUnplaced: false)).IsEqualTo((0.0, 0.0, 400.0, 300.0));
	}

	[Test]
	public async Task AMoveOnAPictureStaysOnItAndAMoveOnAGridGoesToTheNearestCell()
	{
		var picture = new MapLayout(Map(MapKinds.Graph, [new("#1", "Hall", [100, 100], [100, 60])], []) with { Size = [400, 300] });
		var grid = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Hall", [0, 0, 2], [2, 1]), new("#2", "Shed", [4, 0, 2], null)], []));

		await Assert.That(picture.Moved(picture.Rooms["#1"], 33.4, -10)).IsEqualTo(new MapReshape(133, 90, 0));
		await Assert.That(picture.Moved(picture.Rooms["#1"], 1000, 1000)).IsEqualTo(new MapReshape(350, 270, 0, AtEdge: true));
		await Assert.That(grid.Moved(grid.Rooms["#1"], 1.4 * MapLayout.Cell, -0.6 * MapLayout.Cell)).IsEqualTo(new MapReshape(1, 1, 2));
		await Assert.That(grid.Moved(grid.Rooms["#1"], 3 * MapLayout.Cell, 0)).IsNull()
			.Because("two cells wide, its east cell would land on the shed");
	}

	[Test]
	public async Task ArrowKeysStepToTheNextCellOrHexagon()
	{
		var grid = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Hall", [0, 0, 0], null)], []));
		MapLayout Hex(string space) => new(Map(MapKinds.Coordinates, [new("#1", "Ford", [0, 0, 0], null)], []) with
		{
			Space = new(space, -5, -5, 5, 5, [0]),
		});
		var flat = Hex(MapSpaces.Hex);
		var pointy = Hex(MapSpaces.PointyHex);
		var picture = new MapLayout(Map(MapKinds.Graph, [new("#1", "Hall", [100, 100], null)], []) with { Size = [400, 300] });

		await Assert.That(grid.Nudged(grid.Rooms["#1"], 0, -1, big: false)).IsEqualTo(new MapReshape(0, 1, 0)).Because("up the screen is north");
		await Assert.That(flat.Nudged(flat.Rooms["#1"], 1, 0, big: false)).IsEqualTo(new MapReshape(1, -1, 0)).Because("right is the south-east hexagon");
		await Assert.That(flat.Nudged(flat.Rooms["#1"], 1, 0, big: true)).IsEqualTo(new MapReshape(1, 0, 0)).Because("Shift takes the north-east one");
		await Assert.That(pointy.Nudged(pointy.Rooms["#1"], 0, -1, big: false)).IsEqualTo(new MapReshape(0, 1, 0)).Because("up is the north-east hexagon");
		await Assert.That(pointy.Nudged(pointy.Rooms["#1"], 1, 0, big: false)).IsEqualTo(new MapReshape(1, 0, 0));
		await Assert.That(picture.Nudged(picture.Rooms["#1"], 1, 0, big: true)).IsEqualTo(new MapReshape(100 + 5 * MapLayout.PictureStep, 100, 0));
	}

	[Test]
	public async Task AResizeMovesOneCornerAndKeepsTheOther()
	{
		var grid = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Hall", [0, 0, 0], null)], []));
		var picture = new MapLayout(Map(MapKinds.Graph, [new("#1", "Hall", [100, 100], [100, 60])], []) with { Size = [400, 300] });
		var hex = new MapLayout(Map(MapKinds.Coordinates, [new("#1", "Ford", [0, 0, 0], null)], []) with { Space = new(MapSpaces.Hex, -5, -5, 5, 5, [0]) });

		await Assert.That(grid.Resized(grid.Rooms["#1"], 0, 0, MapLayout.Cell, MapLayout.Cell)).IsEqualTo(new MapReshape(0, -1, 0, 2, 2))
			.Because("growing down the screen moves its south-west cell south");
		await Assert.That(grid.Resized(grid.Rooms["#1"], 0, 0, -3 * MapLayout.Cell, 0)).IsEqualTo(new MapReshape(0, 0, 0, 1, 1))
			.Because("a room is at least one cell");
		await Assert.That(picture.Resized(picture.Rooms["#1"], -500, 0, 0, 0)).IsEqualTo(new MapReshape(75, 100, 0, 150, 60, AtEdge: true))
			.Because("its west edge stops at the picture's, and its east edge stays");
		await Assert.That(hex.Resized(hex.Rooms["#1"], 0, 0, 10, 10)).IsNull();
	}
}
