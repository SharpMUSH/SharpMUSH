using System.Globalization;
using System.Text.Json.Nodes;
using MarkupString.Ansi;
using MarkupString.Html;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Implementation.TileMaps;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	private const string MapNone = "#-1 NOT ON A MAP";
	private const string MapNoPlace = "#-1 NO PLACE ON THE MAP";
	private const string MapBadWidth = "#-1 BAD WIDTH";
	private const string MapBadHeight = "#-1 BAD HEIGHT";
	private const string MapBadField = "#-1 BAD FIELD";
	private const string MapBadKind = "#-1 BAD KIND";
	private const string MapBadPlace = "#-1 BAD PLACE";
	private const string MapNoReality = "#-1 NO SUCH REALITY";
	private const string MapNoWorld = "#-1 NOT A WORLD MAP";

	private const string MapBadMark = "#-1 BAD MARK";

	/// <summary>What <c>mapimage()</c>'s attribute returns to leave a place out of the picture.</summary>
	private const string MapDrawnAsNothing = "none";

	/// <summary>The size of a picture in pixels when the caller gives none.</summary>
	private const int MapImageWidth = 480;
	private const int MapImageHeight = 320;

	/// <summary>The screen of a target nobody has told the server of, as <c>width()</c> and <c>height()</c> have it.</summary>
	private const int MapWidth = 78;
	private const int MapHeight = 24;

	/// <summary>The fewest and the most characters across, and lines down, a drawing may take.</summary>
	private const int MapLeast = 3;
	private const int MapMost = 500;

	/// <summary>What <c>mapinfo()</c> tells of a map, in the order JSON has it.</summary>
	private static readonly string[] MapFields = ["map", "kind", "level", "rooms", "hidden", "exits", "types", "reality"];

	/// <summary>
	/// <c>mapdraw([&lt;target&gt;[, &lt;where&gt;[, &lt;width&gt;[, &lt;height&gt;[, &lt;kind&gt;[, &lt;mark&gt;[, &lt;room-attr&gt;[,
	/// &lt;exit-attr&gt;[, &lt;arg&gt;...]]]]]]]]])</c>: a map drawn in text, with what the target may see, around where they are or
	/// another room or position. <c>room-attr</c> draws each room or place and <c>exit-attr</c> each character of an exit's line,
	/// both run as the executor; they get the extra arguments after their own.
	/// </summary>
	[SharpFunction(Name = "mapdraw", MinArgs = 0, MaxArgs = 33, Flags = FunctionFlags.Regular,
		ParameterNames = ["target", "where", "width", "height", "kind", "mark", "room-attr", "exit-attr", "arg..."])]
	public async ValueTask<CallState> MapDraw(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await MapViewAsync(parser, MapDrawings.Character(GraphArgument(parser, 5))) switch
		{
			CallState refusal => refusal,
			MapView view => await MapDrawnAsync(parser, view),
			_ => new CallState(MapNone),
		};

	/// <summary>
	/// <c>mapinfo([&lt;target&gt;[, &lt;where&gt;[, &lt;width&gt;[, &lt;height&gt;[, &lt;kind&gt;[, &lt;fields&gt;[, &lt;osep&gt;]]]]]]])</c>: what the map
	/// <c>mapdraw()</c> draws from the same first five arguments has on it, as fields or as JSON.
	/// </summary>
	[SharpFunction(Name = "mapinfo", MinArgs = 0, MaxArgs = 7, Flags = FunctionFlags.Regular,
		ParameterNames = ["target", "where", "width", "height", "kind", "fields", "osep"])]
	public async ValueTask<CallState> MapInfo(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var words = GraphArgument(parser, 5).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
		var json = words.Contains("json");
		var fields = words.Where(word => word != "json").ToList();
		if (fields.Count > MapFields.Length || fields.Except(MapFields).Any()) return new CallState(MapBadField);
		var every = fields.Count == 0;
		if (every) fields = json ? [.. MapFields] : ["map"];

		return await MapViewAsync(parser, "") switch
		{
			CallState refusal => refusal,
			// Every field of a map with one reality to see says nothing of realities.
			MapView view when json => new CallState(new JsonObject(fields.Distinct().Where(field => !every || field != "reality" || view.Reality is not null).Select(field => KeyValuePair.Create(field, MapNode(view, field))))
				.ToJsonString(JsonHelpers.RelaxedJsonOptions)),
			MapView view => await Told(view),
			_ => new CallState(MapNone),
		};

		async ValueTask<CallState> Told(MapView view)
		{
			var errors = new ListEvaluationErrors();
			var osep = await errors.OutputSeparatorAsync(parser, 6, MarkupText.Plain(fields.Count > 1 ? "|" : " "));
			return errors.Complete(new CallState(MarkupText.Join(osep, fields.Count > 1
				? fields.Select(field => MarkupText.Plain(string.Join(' ', MapList(view, field))))
				: MapList(view, fields[0]).Select(item => MarkupText.Plain(item)))));
		}
	}

	/// <summary>The options of <c>mapimage()</c>, read from JSON.</summary>
	private sealed record MapImageOptions(int Tile, string? Palette, string? Mark, bool Moving);

	private static readonly OptionSchema<MapImageOptions> MapImageSchema = OptionSchema<MapImageOptions>.Empty
		.Int("tile", 8, 128, (options, pixels) => options with { Tile = pixels })
		.NonEmptyText("palette", (options, name) => options with { Palette = name.ToPlainText().Trim() })
		.Custom("mark", (options, name) => TilePictureName.Read(name.ToPlainText()) is { } picture ? options with { Mark = picture.ToString() } : new Error<string>(MapBadMark))
		.Flag("moving", (options, moving) => options with { Moving = moving });

	/// <summary>
	/// <c>mapimage([&lt;target&gt;[, &lt;where&gt;[, &lt;width&gt;[, &lt;height&gt;[, &lt;options&gt;[, &lt;place-attr&gt;[, &lt;arg&gt;...]]]]]]])</c>: the
	/// address of a picture of a World map, for <c>image()</c>, <c>figure()</c> and other functions that take a picture. It shows only what the
	/// target may see. <c>place-attr</c> says what each place is drawn as, run as the executor.
	/// </summary>
	[SharpFunction(Name = "mapimage", MinArgs = 0, MaxArgs = 31, Flags = FunctionFlags.Regular,
		ParameterNames = ["target", "where", "width", "height", "options", "place-attr", "arg..."])]
	public async ValueTask<CallState> MapImage(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (Pixels(2, MapImageWidth) is not { } width) return new CallState(MapBadWidth);
		if (Pixels(3, MapImageHeight) is not { } height) return new CallState(MapBadHeight);
		return MapImageSchema.Apply(GraphArgumentMarkup(parser, 4), new(0, null, null, false)) switch
		{
			Error<string> error => new CallState(error.Value),
			MapImageOptions options => await MapNamedAsync(parser) switch
			{
				CallState refusal => refusal,
				MapNamed named => await MapImageAsync(parser, named, options, width, height),
				_ => new CallState(MapNone),
			},
			_ => new CallState(ErrorMessages.Returns.InvalidArgument),
		};

		int? Pixels(int argument, int otherwise) => GraphArgument(parser, argument) is not { Length: > 0 } text ? otherwise
			: int.TryParse(text, out var size) && size is >= MapImageSpec.Least and <= MapImageSpec.Most ? size : null;
	}

	private async ValueTask<CallState> MapImageAsync(IMUSHCodeParser parser, MapNamed named, MapImageOptions options, int width, int height)
	{
		var ct = ExecutionBudget.CurrentToken;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		GraphCall? drawnAs = null;
		if (GraphArgument(parser, 5).Length > 0)
		{
			switch (await GraphCallAsync(parser, executor, GraphArgumentMarkup(parser, 5)))
			{
				case CallState refusal: return refusal;
				case GraphCall call: drawnAs = call; break;
			}
		}

		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(parser.ServiceProvider);
		var number = named.Map.Object().DBRef.Number;
		if (await reader.ReadAsync(named.Target, number, ct, placesOnly: true, asked: named.Reality) is not MapDto read) return new CallState(MapNone);
		if (read.Space is null && read.Map.Kind == MapKinds.Graph) return new CallState(MapNoWorld);
		if ((read.Space is null ? RoomPlan.Centre(read, named.Centre) : PlaceDrawing.Centre(read, named.Centre)) is not { } centre) return new CallState(MapNoPlace);

		var (errors, extra) = (new ListEvaluationErrors(), GraphExtraArguments(parser, 6));
		var spec = new MapImageSpec(centre, width, height)
		{
			Tile = options.Tile,
			Palette = options.Palette,
			Mark = options.Mark,
			Moving = options.Moving,
			Change = drawnAs is null ? null : ChangedAsync,
			ChangeRoom = drawnAs is null ? null : ChangedRoomAsync,
		};
		return await parser.ServiceProvider.GetRequiredService<MapPictureService>()
			.ImageAsync(reader, named.Target, number, spec, read.Reality ?? named.Reality, ct) switch
		{
			string address => errors.Complete(new CallState(address)),
			Error<string> error => new CallState(error.Value),
			_ => new CallState(MapNone),
		};

		async ValueTask<MapCellDto?> ChangedAsync(MapCellDto place)
		{
			return await DrawnAsAsync(place.Id, place.Type, place.Tile) switch
			{
				"" => place,
				MapDrawnAsNothing => null,
				var given when given.Contains('/') => TilePictureName.ReadSized(given) is var (tile, size) ? place with { Tile = tile, TileSize = size } : place,
				var given => place with { Type = given },
			};
		}

		async ValueTask<MapRoomDto?> ChangedRoomAsync(MapRoomDto room)
		{
			return await DrawnAsAsync(room.Id, room.Environment, room.Tile) switch
			{
				"" => room,
				MapDrawnAsNothing => null,
				var given when given.Contains('/') => TilePictureName.ReadSized(given) is var (tile, _) ? room with { Tile = tile } : room,
				var given when StandardTypes.IsLandmark(given) => room with { Landmark = given, Tile = null },
				var given => room with { Environment = given, Landmark = null, Tile = null },
			};
		}

		async ValueTask<string> DrawnAsAsync(string? id, string? type, string? picture) =>
			errors.Record(await drawnAs!(GraphArguments(extra, new CallState(id ?? ""), new CallState(type ?? ""), new CallState(picture ?? ""))))
				.ToPlainText().Trim().ToLowerInvariant();
	}

	/// <summary>
	/// The drawing's text, its rooms and exits drawn by the attributes at <c>mapdraw()</c>'s arguments 6 and 7. Without the
	/// first, a room has its type's tone and its name, and is a link for a target who may go there.
	/// </summary>
	private async ValueTask<CallState> MapDrawnAsync(IMUSHCodeParser parser, MapView view)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var errors = new ListEvaluationErrors();
		var calls = new GraphCall?[2];
		for (var each = 0; each < calls.Length; each++)
		{
			if (GraphArgument(parser, 6 + each).Length == 0) continue;
			switch (await GraphCallAsync(parser, executor, GraphArgumentMarkup(parser, 6 + each)))
			{
				case CallState refusal: return refusal;
				case GraphCall call: calls[each] = call; break;
			}
		}
		return errors.Complete(new CallState(MarkupText.Wrap(MapMarkup, await MapTextAsync(view.Drawing, calls[0], calls[1],
			GraphExtraArguments(parser, 8), errors, calls[0] is null ? await MapLooksAsync(view) : null))));
	}

	/// <summary>What the portal knows a drawn map by, to set its lines so that they meet.</summary>
	private static readonly IMarkup MapMarkup = HtmlMarkup.Tag("span", new HtmlAttribute("class", "map-drawing"));

	/// <summary>How each room of <paramref name="view"/> looks when no attribute draws it.</summary>
	private async ValueTask<Dictionary<DrawnRoom, RoomLook>> MapLooksAsync(MapView view)
	{
		var looks = new Dictionary<DrawnRoom, RoomLook>();
		var from = $"#{(await view.Target.Where()).Object().DBRef.Number}";
		var ways = view.Exits.Where(exit => exit.Source == from && exit.Destination is not null).ToLookup(exit => exit.Destination!);
		foreach (var room in view.Drawing.Rooms)
		{
			var tone = room.Type?.Tone is { } name && ToneMarkup.TryParse(name, out var found)
				? ToneMarkup.Colour(found, HousePalette()?[found.Role] ?? ToneMarkup.Standard(found.Role))
				: null;
			// A place is somewhere to go when a room stands on it.
			var there = view.Drawing.Kind == PlaceDrawing.Places ? room.Standing : room.Id;
			looks[room] = new(tone, there is not null && there != from && await MapWayAsync(view.Target, there, ways[there]) is { } command
				? Ansi.Create(linkUrl: command, linkKind: LinkKind.Command, linkText: room.Name)
				: HtmlMarkup.Tag("span", new HtmlAttribute("title", room.Name)));
		}
		return looks;
	}

	/// <summary>
	/// The command that takes <paramref name="traveller"/> to the room <paramref name="there"/>: through the first of
	/// <paramref name="exits"/>, those that lead there from where they are, whose lock they pass, else by teleport. Null when
	/// they may do neither.
	/// </summary>
	private async ValueTask<string?> MapWayAsync(AnySharpObject traveller, string there, IEnumerable<MapExitDto> exits)
	{
		if (traveller.AsOptionalContent is not AnySharpContent || traveller.IsExit) return null;
		foreach (var way in exits)
		{
			if (await Find(way.Id) is AnySharpObject exit && await PermissionService.PassesLock(traveller, exit, LockType.Basic)) return $"goto {way.Id}";
		}
		return await Find(there) is AnySharpObject { AsOptionalContainer: AnySharpContainer room }
			&& await TeleportHelpers.MayTeleportAsync(TeleportServices, traveller, room) ? $"@tel {there}" : null;

		async ValueTask<AnyOptionalSharpObject> Find(string dbref) =>
			await Mediator.Send(new GetObjectNodeQuery(new DBRef(int.Parse(dbref.AsSpan(1), CultureInfo.InvariantCulture))));
	}

	/// <summary>A drawing, the map it is of by its dbref, whose view it is, the exits they see on the map, and the reality it is drawn in when there are several.</summary>
	private sealed record MapView(string Map, IMapDrawing Drawing, AnySharpObject Target, IReadOnlyList<MapExitDto> Exits, string? Reality);

	/// <summary>The map that the arguments describe, or the error that the function returns.</summary>
	private union ReadMap(MapView, CallState);

	/// <summary>The first two arguments of a map function: whose view it is, the map, the room or position on it, and the reality if one is given.</summary>
	private sealed record MapNamed(AnySharpObject Target, AnySharpObject Map, MapCentre Centre, string? Reality);

	/// <summary>The arguments read, or the error that the function returns.</summary>
	private union ReadNamed(MapNamed, CallState);

	/// <summary>
	/// Reads the first two arguments. <c>target</c> is whose view it is; the default is the executor. <c>where</c> is a room,
	/// <c>&lt;room&gt;/&lt;reality&gt;</c> or <c>&lt;map&gt;[/&lt;reality&gt;]/&lt;x&gt; &lt;y&gt; &lt;z&gt;</c>; the default is the room the target is in.
	/// </summary>
	private async ValueTask<ReadNamed> MapNamedAsync(IMUSHCodeParser parser)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var target = executor;
		if (GraphArgument(parser, 0) is { Length: > 0 } other)
		{
			switch (await LocateService.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor, other, LocateFlags.All))
			{
				case Error<CallState> error: return error.Value;
				case AnySharpObject found: target = found; break;
			}
			// Only someone who controls the target or has See_All may ask what the target can see.
			if (!await PermissionService.Controls(executor, target) && !await executor.IsSee_All())
			{
				return new CallState(PermissionRefusal.NotControlled(target, SeeAllScopes).ReturnText);
			}
		}

		var ct = ExecutionBudget.CurrentToken;
		AnySharpObject? map;
		MapCentre centre;
		var where = GraphArgument(parser, 1);
		// <map>[/<reality>]/<position>, or [<room>][/<reality>].
		var layers = parser.ServiceProvider.GetRequiredService<IRealityLayers>();
		var last = where.LastIndexOf('/');
		var position = last < 0 ? null : MapPosition(where[(last + 1)..]);
		var named = position is null ? where : where[..last];
		string? reality = null;
		if (named.LastIndexOf('/') is >= 0 and var slash)
		{
			var layer = named[(slash + 1)..].Trim();
			if (await layers.LayerAsync(layer, ct) is not string known)
				return new CallState(position is null && !(RealityPolicy.ValidLayerName(layer) && layer.Any(char.IsAsciiLetter)) ? MapBadPlace : MapNoReality);
			reality = known;
			named = named[..slash].Trim();
		}
		if (named.Length == 0 && position is null)
		{
			var room = (await LocateService.Room(target)).WithExitOption();
			(map, centre) = (await ZoneAsync(room), MapCentre.OfRoom($"#{room.Object().DBRef.Number}"));
		}
		else
		{
			var located = await LocateService.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor,
				named, LocateFlags.All);
			if (located is Error<CallState> error) return error.Value;
			if (located is not AnySharpObject found || (position is null && !found.IsRoom)) return new CallState(ErrorMessages.Returns.NotARoom);
			(map, centre) = position is { } at ? (found, at) : (await ZoneAsync(found), MapCentre.OfRoom($"#{found.Object().DBRef.Number}"));
		}

		if (map is null) return new CallState(MapNone);
		// A reality that the target cannot see the map in gives the same error as one that does not exist, so that it stays secret.
		if (reality is not null && !(await layers.PerceivedAsync(target.Object().DBRef, map.Object().DBRef, ct)).Contains(reality)) return new CallState(MapNoReality);

		return new MapNamed(target, map, centre, reality);

		// A room is on the map it is zoned to; a position names its map.
		async ValueTask<AnySharpObject?> ZoneAsync(AnySharpObject room) =>
			await room.Object().Zone.WithCancellation(ct) is AnySharpObject zone ? zone : null;
	}

	/// <summary>
	/// The map the first five arguments name, with <paramref name="mark"/> at its centre: the first two as
	/// <see cref="MapNamedAsync"/> reads them; <c>width</c> and <c>height</c>, else the target's screen; and <c>kind</c>, else what the map says.
	/// </summary>
	private async ValueTask<ReadMap> MapViewAsync(IMUSHCodeParser parser, string mark)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await MapNamedAsync(parser) switch
		{
			CallState refusal => refusal,
			MapNamed named => await ViewAsync(named),
			_ => new CallState(MapNone),
		};

		async ValueTask<ReadMap> ViewAsync(MapNamed named)
		{
			var (target, map, centre, reality) = named;
			if (await SizeAsync(2, "WIDTH", MapWidth) is not { } width) return new CallState(MapBadWidth);
			if (await SizeAsync(3, "HEIGHT", MapHeight) is not { } height) return new CallState(MapBadHeight);
			var asked = GraphArgument(parser, 4);
			var told = asked.Equals(PlaceDrawing.Places, StringComparison.OrdinalIgnoreCase) ? PlaceDrawing.Places : MapKinds.Parse(asked);
			if (asked.Length > 0 && told is null) return new CallState(MapBadKind);
			return await DrawMapAsync(parser, target, map, centre, new(width, height, mark), told, reality, ExecutionBudget.CurrentToken) switch
			{
				MapView view => view,
				Error<string> refusal => new CallState(refusal.Value),
				_ => new CallState(MapNone),
			};

			async ValueTask<int?> SizeAsync(int argument, string dimension, int unknown)
			{
				if (GraphArgument(parser, argument) is { Length: > 0 } text) return int.TryParse(text, out var size) && size is >= MapLeast and <= MapMost ? size : null;
				var connection = await ArgHelpers.VisibleConnectionAsync(ConnectionService, executor, target.Object().DBRef);
				return int.TryParse(connection?.Metadata.GetValueOrDefault(dimension), out var screen) && screen > 0
					? Math.Clamp(screen, MapLeast, MapMost)
					: unknown;
			}
		}
	}

	/// <summary>The most characters across and lines down a drawing may take, and the character that marks its centre, if any.</summary>
	private readonly record struct MapSheet(int Width, int Height, string Mark);

	/// <summary>A map drawn, or why it is not.</summary>
	private union DrawnMap(MapView, Error<string>);

	/// <summary>
	/// Draws <paramref name="map"/> around <paramref name="centre"/>, as <paramref name="told"/> says or else as the map is: its
	/// places when it is a world map and the centre is a position or a room standing on one, else its rooms by its own kind.
	/// </summary>
	private static async ValueTask<DrawnMap> DrawMapAsync(IMUSHCodeParser parser, AnySharpObject viewer, AnySharpObject map, MapCentre centre,
		MapSheet sheet, string? told, string? reality, CancellationToken ct)
	{
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(parser.ServiceProvider);
		var number = map.Object().DBRef.Number;
		if (await reader.ReadAsync(viewer, number, ct, placesOnly: true, kind: MapKinds.Parse(told), unpublished: told is not null,
			asked: reality) is not MapDto read) return new Error<string>(MapNone);

		var place = PlaceDrawing.Centre(read, centre);
		if (told == PlaceDrawing.Places || (told is null && read.Space is not null && place is not null))
		{
			if (read.Space is null) return new Error<string>(MapNoWorld);
			if (place is not { } at) return new Error<string>(MapNoPlace);
			var view = PlaceDrawing.View.Of(read.Space, at, sheet.Width, sheet.Height);
			var cells = !view.Empty && await reader.CellsAsync(viewer, number, view.Window, ct, unpublished: told is not null, asked: read.Reality ?? reality) is MapCellsDto window ? window.Cells : [];
			return Seen(PlaceDrawing.Of(read, view, cells, sheet.Mark));
		}
		return RoomDrawing.Of(read, centre, sheet.Width, sheet.Height, sheet.Mark) is { } drawing ? Seen(drawing) : new Error<string>(MapNoPlace);

		MapView Seen(IMapDrawing drawn) => new($"#{number}", drawn, viewer, read.Exits, read.Reality);
	}

	/// <summary>
	/// The position <paramref name="text"/> gives as x and y, or x, y and z, with commas or spaces between: a comma typed in a
	/// function would end the argument. Null when it is none.
	/// </summary>
	private static MapCentre? MapPosition(string text)
	{
		var axes = text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
			.Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var at) && Math.Abs(at) <= CompassPlaces.Furthest ? at : double.NaN)
			.ToArray();
		return axes.Length is 2 or 3 && !axes.Any(double.IsNaN) ? MapCentre.OfPosition(axes[0], axes[1], axes.Length > 2 ? axes[2] : 0) : null;
	}

	/// <summary>The drawing's text, each room as <paramref name="room"/> draws it and each exit's characters as <paramref name="exit"/> does.</summary>
	private static async ValueTask<MString> MapTextAsync(IMapDrawing drawing, GraphCall? room, GraphCall? exit, List<CallState> extra,
		ListEvaluationErrors errors, IReadOnlyDictionary<DrawnRoom, RoomLook>? looks)
	{
		var rooms = new Dictionary<string, MString>();
		foreach (var each in room is null ? [] : drawing.Rooms)
		{
			rooms[each.Id] = errors.Record(await room!(GraphArguments(extra, new CallState(each.Id), new CallState(each.Char), new CallState(each.Type?.Type ?? ""),
				new CallState(each.Type?.Tone ?? ""), new CallState(each.Width), new CallState(each.Lines))));
		}
		var strokes = new Dictionary<DrawnExit, MString>();
		foreach (var each in exit is null ? [] : drawing.Strokes)
		{
			strokes[each] = errors.Record(await exit!(GraphArguments(extra, new CallState(each.Id), new CallState(each.Char.ToString()), new CallState(each.Back ?? ""))));
		}
		return drawing.Text(rooms, strokes, looks);
	}

	private static IEnumerable<string> MapList(MapView view, string field) => field switch
	{
		"map" => [view.Map],
		"kind" => [view.Drawing.Kind],
		"level" => [view.Drawing.Level.ToString(CultureInfo.InvariantCulture)],
		"rooms" => view.Drawing.Rooms.Select(room => room.Id),
		"hidden" => view.Drawing.Hidden,
		"exits" => view.Drawing.Missed.Select(exit => $"{exit.From}/{exit.To}"),
		"reality" => view.Reality is { } reality ? [reality] : [],
		_ => view.Drawing.Types.Select(type => type.Type),
	};

	private static JsonNode? MapNode(MapView view, string field) => field switch
	{
		"map" => view.Map,
		"kind" => view.Drawing.Kind,
		"level" => view.Drawing.Level,
		"rooms" => new JsonArray([.. view.Drawing.Rooms.Select(room =>
		{
			var node = new JsonObject { ["id"] = room.Id, ["char"] = room.Char, ["x"] = room.X, ["y"] = room.Y };
			if (room.Type is { } type) node["type"] = type.Type;
			if (room.Standing is { } standing) node["room"] = standing;
			return node;
		})]),
		"reality" => view.Reality,
		"hidden" => new JsonArray([.. view.Drawing.Hidden.Select(room => JsonValue.Create(room))]),
		"exits" => new JsonArray([.. view.Drawing.Missed.Select(exit => new JsonArray(exit.From, exit.To))]),
		_ => new JsonArray([.. view.Drawing.Types.Select(type =>
		{
			var node = new JsonObject { ["type"] = type.Type, ["char"] = type.Char, ["label"] = type.Label };
			if (type.Tone is { } tone) node["tone"] = tone;
			return node;
		})]),
	};
}
