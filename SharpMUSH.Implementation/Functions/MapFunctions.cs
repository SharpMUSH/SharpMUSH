using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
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
	private const string MapNoWorld = "#-1 NOT A WORLD MAP";

	/// <summary>The size of a drawing no size is given for: a terminal's 80 columns, and 25 lines with a heading and a key.</summary>
	private const int MapWidth = 79;
	private const int MapHeight = 21;

	/// <summary>What <c>mapdraw()</c> tells of a drawing, in the order JSON has them.</summary>
	private static readonly string[] MapFields = ["text", "kind", "level", "rooms", "hidden", "exits", "types"];

	/// <summary>
	/// <c>mapdraw([&lt;where&gt;[, &lt;width&gt;[, &lt;height&gt;[, &lt;mark&gt;[, &lt;fields&gt;[, &lt;osep&gt;[, &lt;kind&gt;[,
	/// &lt;room-attr&gt;[, &lt;exit-attr&gt;[, &lt;arg&gt;...]]]]]]]]]])</c>: a map drawn in text around a room or a position on it,
	/// with what the executor may see, its rooms where the World map has them. How it is drawn follows from the map unless
	/// <c>kind</c> says. <c>room-attr</c> draws each room or place and <c>exit-attr</c> each character of an exit's line; both
	/// get the extra arguments after their own.
	/// </summary>
	[SharpFunction(Name = "mapdraw", MinArgs = 0, MaxArgs = 34, Flags = FunctionFlags.Regular,
		ParameterNames = ["where", "width", "height", "mark", "fields", "osep", "kind", "room-attr", "exit-attr", "arg..."])]
	public async ValueTask<CallState> MapDraw(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var where = GraphArgument(parser, 0) is { Length: > 0 } given ? given : "here";
		var slash = where.LastIndexOf('/');
		var located = await LocateService.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor,
			slash < 0 ? where : where[..slash], LocateFlags.All);
		if (located is Error<CallState> error) return error.Value;
		if (located is not AnySharpObject found) return new CallState(ErrorMessages.Returns.NotARoom);
		MapCentre centre;
		if (slash >= 0)
		{
			if (MapPosition(where[(slash + 1)..]) is not { } position) return new CallState(MapBadPlace);
			centre = position;
		}
		else if (found.IsRoom) centre = MapCentre.OfRoom($"#{found.Object().DBRef.Number}");
		else return new CallState(ErrorMessages.Returns.NotARoom);

		if (Size(1, MapWidth) is not { } width) return new CallState(MapBadWidth);
		if (Size(2, MapHeight) is not { } height) return new CallState(MapBadHeight);
		var mark = GraphArgument(parser, 3) is { Length: > 0 } marked ? StringInfo.GetNextTextElement(marked) : "";
		var words = GraphArgument(parser, 4).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
		var json = words.Contains("json");
		var fields = words.Where(word => word != "json").ToList();
		if (fields.Count > MapFields.Length || fields.Except(MapFields).Any()) return new CallState(MapBadField);
		if (fields.Count == 0) fields = json ? [.. MapFields] : ["text"];

		var asked = GraphArgument(parser, 6);
		var told = asked.Equals(PlaceDrawing.Places, StringComparison.OrdinalIgnoreCase) ? PlaceDrawing.Places : MapKinds.Parse(asked);
		if (asked.Length > 0 && told is null) return new CallState(MapBadKind);

		var errors = new ListEvaluationErrors();
		var osep = await errors.OutputSeparatorAsync(parser, 5, MarkupText.Plain(fields.Count > 1 ? "|" : " "));
		var (roomCall, exitCall) = ((GraphCall?)null, (GraphCall?)null);
		if (GraphArgument(parser, 7).Length > 0)
		{
			switch (await GraphCallAsync(parser, executor, GraphArgumentMarkup(parser, 7)))
			{
				case CallState refusal: return errors.Complete(refusal);
				case GraphCall call: roomCall = call; break;
			}
		}
		if (GraphArgument(parser, 8).Length > 0)
		{
			switch (await GraphCallAsync(parser, executor, GraphArgumentMarkup(parser, 8)))
			{
				case CallState refusal: return errors.Complete(refusal);
				case GraphCall call: exitCall = call; break;
			}
		}

		var ct = ExecutionBudget.CurrentToken;
		// A room is on the map it is zoned to; a position names its map.
		var map = slash >= 0 ? found : await found.Object().Zone.WithCancellation(ct) is AnySharpObject zone ? zone : null;
		if (map is null) return new CallState(MapNone);
		IMapDrawing drawing;
		switch (await DrawMapAsync(parser, executor, map, centre, new(width, height, mark), told, ct))
		{
			case Error<string> refusal: return new CallState(refusal.Value);
			case PlaceDrawing places: drawing = places; break;
			case RoomDrawing rooms: drawing = rooms; break;
			default: return new CallState(MapNone);
		}
		var text = fields.Contains("text")
			? await MapTextAsync(drawing, roomCall, exitCall, GraphExtraArguments(parser, 9), errors)
			: MarkupText.Empty;
		return errors.Complete(json
			? new CallState(new JsonObject(fields.Distinct().Select(field => KeyValuePair.Create(field, MapNode(drawing, field, text)))).ToJsonString(JsonHelpers.RelaxedJsonOptions))
			: new CallState(MarkupText.Join(osep, fields.Count > 1
				? fields.Select(field => MapValue(drawing, field, text) is { } value ? value : MarkupText.Plain(string.Join(' ', MapList(drawing, field))))
				: MapValue(drawing, fields[0], text) is { } single ? [single] : MapList(drawing, fields[0]).Select(item => MarkupText.Plain(item)))));

		int? Size(int argument, int unset) => GraphArgument(parser, argument) is not { Length: > 0 } text ? unset
			: int.TryParse(text, out var size) && size is >= 3 and <= 500 ? size : null;
	}

	/// <summary>The most characters across and lines down a drawing may take, and the character that marks its centre, if any.</summary>
	private readonly record struct MapSheet(int Width, int Height, string Mark);

	/// <summary>A map drawn by its rooms or by its places, or why it is not.</summary>
	private union DrawnMap(RoomDrawing, PlaceDrawing, Error<string>);

	/// <summary>
	/// Draws <paramref name="map"/> around <paramref name="centre"/>, as <paramref name="told"/> says or else as the map is: its
	/// places when it is a world map and the centre is a position or a room standing on one, else its rooms by its own kind.
	/// </summary>
	private static async ValueTask<DrawnMap> DrawMapAsync(IMUSHCodeParser parser, AnySharpObject viewer, AnySharpObject map, MapCentre centre,
		MapSheet sheet, string? told, CancellationToken ct)
	{
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(parser.ServiceProvider);
		var number = map.Object().DBRef.Number;
		if (await reader.ReadAsync(viewer, number, ct, placesOnly: true, kind: MapKinds.Parse(told)) is not MapDto read) return new Error<string>(MapNone);

		var place = PlaceDrawing.Centre(read, centre);
		if (told == PlaceDrawing.Places || (told is null && read.Space is not null && place is not null))
		{
			if (read.Space is null) return new Error<string>(MapNoWorld);
			if (place is not { } at) return new Error<string>(MapNoPlace);
			var view = PlaceDrawing.View.Of(read.Space, at, sheet.Width, sheet.Height);
			var cells = !view.Empty && await reader.CellsAsync(viewer, number, view.Window, ct) is MapCellsDto window ? window.Cells : [];
			return PlaceDrawing.Of(read, view, cells, sheet.Mark);
		}
		return RoomDrawing.Of(read, centre, sheet.Width, sheet.Height, sheet.Mark) is { } drawing ? drawing : new Error<string>(MapNoPlace);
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
		ListEvaluationErrors errors)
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
		return drawing.Text(rooms, strokes);
	}

	/// <summary>A field that is one value; null for one that is a list.</summary>
	private static MString? MapValue(IMapDrawing drawing, string field, MString text) => field switch
	{
		"text" => text,
		"kind" => MarkupText.Plain(drawing.Kind),
		"level" => MarkupText.Plain(drawing.Level.ToString(CultureInfo.InvariantCulture)),
		_ => null,
	};

	private static IEnumerable<string> MapList(IMapDrawing drawing, string field) => field switch
	{
		"rooms" => drawing.Rooms.Select(room => room.Id),
		"hidden" => drawing.Hidden,
		"exits" => drawing.Missed.Select(exit => $"{exit.From}/{exit.To}"),
		_ => drawing.Types.Select(type => type.Type),
	};

	private static JsonNode? MapNode(IMapDrawing drawing, string field, MString text) => field switch
	{
		"text" => text.ToPlainText(),
		"kind" => drawing.Kind,
		"level" => drawing.Level,
		"rooms" => new JsonArray([.. drawing.Rooms.Select(room =>
		{
			var node = new JsonObject { ["id"] = room.Id, ["char"] = room.Char, ["x"] = room.X, ["y"] = room.Y };
			if (room.Type is { } type) node["type"] = type.Type;
			if (room.Standing is { } standing) node["room"] = standing;
			return node;
		})]),
		"hidden" => new JsonArray([.. drawing.Hidden.Select(room => JsonValue.Create(room))]),
		"exits" => new JsonArray([.. drawing.Missed.Select(exit => new JsonArray(exit.From, exit.To))]),
		_ => new JsonArray([.. drawing.Types.Select(type =>
		{
			var node = new JsonObject { ["type"] = type.Type, ["char"] = type.Char, ["label"] = type.Label };
			if (type.Tone is { } tone) node["tone"] = tone;
			return node;
		})]),
	};
}
