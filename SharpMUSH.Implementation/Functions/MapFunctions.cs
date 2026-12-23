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

	/// <summary>The size of a drawing no size is given for: a terminal's 80 columns, and 25 lines with a heading and a key.</summary>
	private const int MapWidth = 79;
	private const int MapHeight = 21;

	/// <summary>What <c>mapdraw()</c> tells of a drawing, in the order JSON has them.</summary>
	private static readonly string[] MapFields = ["text", "level", "rooms", "hidden", "exits", "kinds"];

	/// <summary>
	/// <c>mapdraw([&lt;room&gt;[, &lt;width&gt;[, &lt;height&gt;[, &lt;mark&gt;[, &lt;fields&gt;[, &lt;osep&gt;[, &lt;room-attr&gt;[,
	/// &lt;exit-attr&gt;[, &lt;arg&gt;...]]]]]]]]])</c>: the map of rooms the room is on, drawn in text around it with what the
	/// executor may see, its rooms where the World map has them. <c>room-attr</c> draws each room and <c>exit-attr</c> each
	/// character of an exit's line; both get the extra arguments after their own.
	/// </summary>
	[SharpFunction(Name = "mapdraw", MinArgs = 0, MaxArgs = 33, Flags = FunctionFlags.Regular,
		ParameterNames = ["room", "width", "height", "mark", "fields", "osep", "room-attr", "exit-attr", "arg..."])]
	public async ValueTask<CallState> MapDraw(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var located = await LocateService.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor,
			GraphArgument(parser, 0) is { Length: > 0 } name ? name : "here", LocateFlags.All);
		if (located is Error<CallState> error) return error.Value;
		if (located is not AnySharpObject { IsRoom: true } room) return new CallState(ErrorMessages.Returns.NotARoom);

		if (Size(1, MapWidth) is not { } width) return new CallState(MapBadWidth);
		if (Size(2, MapHeight) is not { } height) return new CallState(MapBadHeight);
		var mark = GraphArgument(parser, 3) is { Length: > 0 } given ? StringInfo.GetNextTextElement(given) : "";
		var words = GraphArgument(parser, 4).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
		var json = words.Contains("json");
		var fields = words.Where(word => word != "json").ToList();
		if (fields.Count > MapFields.Length || fields.Except(MapFields).Any()) return new CallState(MapBadField);
		if (fields.Count == 0) fields = json ? [.. MapFields] : ["text"];

		var errors = new ListEvaluationErrors();
		var osep = await errors.OutputSeparatorAsync(parser, 5, MarkupText.Plain(fields.Count > 1 ? "|" : " "));
		var (roomCall, exitCall) = ((GraphCall?)null, (GraphCall?)null);
		if (GraphArgument(parser, 6).Length > 0)
		{
			switch (await GraphCallAsync(parser, executor, GraphArgumentMarkup(parser, 6)))
			{
				case CallState refusal: return errors.Complete(refusal);
				case GraphCall call: roomCall = call; break;
			}
		}
		if (GraphArgument(parser, 7).Length > 0)
		{
			switch (await GraphCallAsync(parser, executor, GraphArgumentMarkup(parser, 7)))
			{
				case CallState refusal: return errors.Complete(refusal);
				case GraphCall call: exitCall = call; break;
			}
		}

		var ct = ExecutionBudget.CurrentToken;
		if (await room.Object().Zone.WithCancellation(ct) is not AnySharpObject zone) return new CallState(MapNone);
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(parser.ServiceProvider);
		if (await reader.ReadAsync(executor, zone.Object().DBRef.Number, ct, placesOnly: true) is not MapDto map) return new CallState(MapNone);
		if (RoomDrawing.Of(map, $"#{room.Object().DBRef.Number}", width, height, mark) is not { } drawing) return new CallState(MapNoPlace);

		var text = fields.Contains("text")
			? await MapTextAsync(drawing, roomCall, exitCall, GraphExtraArguments(parser, 8), errors)
			: MarkupText.Empty;
		return errors.Complete(json
			? new CallState(new JsonObject(fields.Distinct().Select(field => KeyValuePair.Create(field, MapNode(drawing, field, text)))).ToJsonString(JsonHelpers.RelaxedJsonOptions))
			: new CallState(MarkupText.Join(osep, fields.Count > 1
				? fields.Select(field => MapValue(drawing, field, text) is { } value ? value : MarkupText.Plain(string.Join(' ', MapList(drawing, field))))
				: MapValue(drawing, fields[0], text) is { } single ? [single] : MapList(drawing, fields[0]).Select(item => MarkupText.Plain(item)))));

		int? Size(int argument, int unset) => GraphArgument(parser, argument) is not { Length: > 0 } text ? unset
			: int.TryParse(text, out var size) && size is >= 3 and <= 500 ? size : null;
	}

	/// <summary>The drawing's text, each room as <paramref name="room"/> draws it and each exit's characters as <paramref name="exit"/> does.</summary>
	private static async ValueTask<MString> MapTextAsync(RoomDrawing drawing, GraphCall? room, GraphCall? exit, List<CallState> extra,
		ListEvaluationErrors errors)
	{
		var rooms = new Dictionary<string, MString>();
		foreach (var each in room is null ? [] : drawing.Rooms)
		{
			rooms[each.Id] = errors.Record(await room!(GraphArguments(extra, new CallState(each.Id), new CallState(each.Char), new CallState(each.Kind?.Type ?? ""),
				new CallState(each.Kind?.Tone ?? ""), new CallState(each.Width), new CallState(each.Lines))));
		}
		var strokes = new Dictionary<DrawnExit, MString>();
		foreach (var each in exit is null ? [] : drawing.Strokes)
		{
			strokes[each] = errors.Record(await exit!(GraphArguments(extra, new CallState(each.Id), new CallState(each.Char.ToString()), new CallState(each.Back ?? ""))));
		}
		return drawing.Text(rooms, strokes);
	}

	/// <summary>A field that is one value; null for one that is a list.</summary>
	private static MString? MapValue(RoomDrawing drawing, string field, MString text) => field switch
	{
		"text" => text,
		"level" => MarkupText.Plain(drawing.Level.ToString(CultureInfo.InvariantCulture)),
		_ => null,
	};

	private static IEnumerable<string> MapList(RoomDrawing drawing, string field) => field switch
	{
		"rooms" => drawing.Rooms.Select(room => room.Id),
		"hidden" => drawing.Hidden,
		"exits" => drawing.Missed.Select(exit => $"{exit.From}/{exit.To}"),
		_ => drawing.Kinds.Select(kind => kind.Type),
	};

	private static JsonNode? MapNode(RoomDrawing drawing, string field, MString text) => field switch
	{
		"text" => text.ToPlainText(),
		"level" => drawing.Level,
		"rooms" => new JsonArray([.. drawing.Rooms.Select(room =>
		{
			var node = new JsonObject { ["id"] = room.Id, ["char"] = room.Char, ["x"] = room.X, ["y"] = room.Y };
			if (room.Kind is { } kind) node["type"] = kind.Type;
			return node;
		})]),
		"hidden" => new JsonArray([.. drawing.Hidden.Select(room => JsonValue.Create(room))]),
		"exits" => new JsonArray([.. drawing.Missed.Select(exit => new JsonArray(exit.From, exit.To))]),
		_ => new JsonArray([.. drawing.Kinds.Select(kind =>
		{
			var node = new JsonObject { ["type"] = kind.Type, ["char"] = kind.Char, ["label"] = kind.Label };
			if (kind.Tone is { } tone) node["tone"] = tone;
			return node;
		})]),
	};
}
