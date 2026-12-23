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
	private const string MapSize = "#-1 SIZE MUST BE 3 TO 500";
	private const string MapOutput = "#-1 OUTPUT MUST BE TEXT OR JSON";

	/// <summary>The size of a drawing no size is given for: a terminal's 80 columns, and 25 lines with a heading and a key.</summary>
	private const int MapWidth = 79;
	private const int MapHeight = 21;

	/// <summary>
	/// <c>mapdraw([&lt;room&gt;[, &lt;width&gt;[, &lt;height&gt;[, &lt;mark&gt;[, &lt;output&gt;]]]]])</c>: the map of rooms the
	/// room is on, drawn in text around it with what the executor may see, its rooms where the World map has them.
	/// </summary>
	[SharpFunction(Name = "mapdraw", MinArgs = 0, MaxArgs = 5, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["room", "width", "height", "mark", "output"])]
	public async ValueTask<CallState> MapDraw(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var name = Arg(0);
		var located = await LocateService.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor,
			name.Length > 0 ? name : "here", LocateFlags.All);
		if (located is Error<CallState> error) return error.Value;
		if (located is not AnySharpObject { IsRoom: true } room) return new CallState(ErrorMessages.Returns.NotARoom);

		if (Size(1, MapWidth) is not { } width || Size(2, MapHeight) is not { } height) return new CallState(MapSize);
		var mark = Arg(3) is { Length: > 0 } given ? StringInfo.GetNextTextElement(given) : "@";
		var output = Arg(4).Trim().ToLowerInvariant();
		if (output is not ("" or "text" or "json")) return new CallState(MapOutput);

		var ct = ExecutionBudget.CurrentToken;
		if (await room.Object().Zone.WithCancellation(ct) is not AnySharpObject zone) return new CallState(MapNone);
		var reader = ActivatorUtilities.CreateInstance<WorldMapReader>(parser.ServiceProvider);
		if (await reader.ReadAsync(executor, zone.Object().DBRef.Number, ct, placesOnly: true) is not MapDto map) return new CallState(MapNone);
		if (RoomDrawing.Of(map, $"#{room.Object().DBRef.Number}", width, height, mark) is not { } drawing) return new CallState(MapNoPlace);
		return new CallState(output == "json" ? MapJson(drawing).ToJsonString(JsonHelpers.RelaxedJsonOptions) : drawing.Text);

		string Arg(int argument) => ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, argument, string.Empty).ToPlainText();

		int? Size(int argument, int unset) => Arg(argument).Trim() is not { Length: > 0 } text ? unset
			: int.TryParse(text, out var size) && size is >= 3 and <= 500 ? size : null;
	}

	private static JsonObject MapJson(RoomDrawing drawing) => new()
	{
		["text"] = drawing.Text,
		["level"] = drawing.Level,
		["rooms"] = new JsonArray([.. drawing.Rooms.Select(room => JsonValue.Create(room))]),
		["hidden"] = new JsonArray([.. drawing.Hidden.Select(room => JsonValue.Create(room))]),
		["exits"] = new JsonArray([.. drawing.Exits.Select(exit => new JsonArray(exit.From, exit.To))]),
		["kinds"] = new JsonArray([.. drawing.Kinds.Select(kind => new JsonObject { ["char"] = kind.Char, ["label"] = kind.Label })]),
	};
}
