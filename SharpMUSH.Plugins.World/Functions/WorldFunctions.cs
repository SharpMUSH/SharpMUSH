using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Common;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Plugins.World.Functions;

/// <summary>
/// The <c>world…</c> functions, named for <c>@world</c>: <c>worldcell()</c> reads a place, <c>worldway()</c> a way out
/// of one, <c>worlddraw()</c> draws the places around one as text or gives a field of each, and <c>worldrow()</c> gives a
/// field of each place in a row. They read only. A place whose data hides it
/// reads as bare terrain, and its data shows only <c>render</c> and <c>info</c>, to whoever may not examine the map.
/// <c>worldroom()</c> gives the room standing on a place, lending it one, and <c>worldplace()</c> the place a room
/// stands on. Each that takes a field takes several, with spaces between, and gives them as JSON when <c>json</c> is one
/// of the words.
/// </summary>
public static class WorldFunctions
{
	public const string BadWidth = "#-1 BAD WIDTH";
	public const string BadLevels = "#-1 BAD LEVELS";
	public const string NotAWorldMap = "#-1 NOT A WORLD MAP";
	public const string BadPlace = "#-1 BAD PLACE";
	public const string BadField = "#-1 BAD FIELD";
	public const string BadDirection = "#-1 BAD DIRECTION";
	public const string BadRadius = "#-1 BAD RADIUS";
	public const string NotARoom = "#-1 NOT A ROOM";
	public const string TooFar = "#-1 TOO FAR";
	public const string NoSuchReality = "#-1 NO SUCH REALITY";

	/// <summary>The furthest <c>worlddraw()</c> reaches from its centre.</summary>
	public const int MaxRadius = 20;

	/// <summary>The most places <c>worldrow()</c> gives.</summary>
	public const int MaxWidth = 100;

	/// <summary>The most places read when each level is a layer of its own.</summary>
	public const int MaxLayeredPlaces = 20_000;

	/// <summary>What goes between the fields of one place of a row.</summary>
	private const string FieldSeparator = "^";

	/// <summary>What <c>worldmap()</c> tells of a map.</summary>
	private enum MapField { Space, Sides, Ways, Names, Levels, Box, Realities, Reality }

	/// <summary>What <c>worldway()</c> tells of a way.</summary>
	private enum WayField { State, Reason, To }

	/// <summary>What <c>worldline()</c> tells of the line between two places.</summary>
	private enum LineField { Clear, Places, Stop, Distance }

	/// <summary>What <c>worldplace()</c> tells of where a room stands.</summary>
	private enum StandField { Coords, X, Y, Z, Map, Id, Permanent }

	private sealed record Reading(AnySharpObject Map, WorldLand Land, WorldMapRecord Record, WorldStore Store, WorldLegend Legend, bool Examine)
	{
		/// <summary>The same map as <paramref name="reality"/> has it.</summary>
		public Reading In(string reality, IAttributeService attributes)
		{
			var land = Land with { Reality = reality };
			return this with { Land = land, Record = Store.Map(land) ?? Record, Legend = new WorldLegend(attributes, Map, reality) };
		}
	}

	/// <summary>What a row or a window may still write before it passes the evaluation's output ceiling.</summary>
	private sealed class OutputRoom(ParserState state)
	{
		private long _used;

		/// <summary>Counts <paramref name="characters"/> more; false once they no longer fit.</summary>
		public bool Take(long characters) => !FunctionLimits.ExceedsOutput(state, _used += characters);
	}

	private static string Arg(IMUSHCodeParser parser, int index) =>
		parser.CurrentState.ArgumentList.TryGetValue(index.ToString(), out var arg) ? arg.Message?.ToPlainText().Trim() ?? "" : "";

	/// <summary>
	/// Reads the map argument 0 names: <c>&lt;map&gt;</c>, its ordinary land, or <c>&lt;map&gt;/&lt;reality&gt;</c>. A reality the
	/// executor neither perceives the map in nor may examine the map for is answered as one there is none of, as each is while reality is off.
	/// </summary>
	private static async ValueTask<CallState> ReadAsync(IMUSHCodeParser parser, Func<Reading, ValueTask<CallState>> read)
	{
		var executor = await WorldMaps.ExecutorAsync(parser);
		var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
		var named = Arg(parser, 0).Split('/', 2, StringSplitOptions.TrimEntries);
		return await locate.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, named[0], LocateFlags.All,
			async map =>
			{
				var store = parser.ServiceProvider.GetRequiredService<WorldStore>();
				if (store.Map(map.Object().DBRef) is not { } record) return new CallState(NotAWorldMap);
				var examine = await parser.ServiceProvider.GetRequiredService<IPermissionService>().CanExamine(executor, map);
				var attributes = parser.ServiceProvider.GetRequiredService<IAttributeService>();
				var reading = new Reading(map, map.Object().DBRef, record, store, new WorldLegend(attributes, map), examine);
				if (named is [_, { Length: > 0 } name])
				{
					var layers = parser.ServiceProvider.GetRequiredService<IRealityLayers>();
					if (!await parser.ServiceProvider.GetRequiredService<IRealityPolicy>().IsEnabledAsync()
						|| await layers.LayerAsync(name) is not string reality
						|| (!examine && !(await layers.PerceivedAsync(executor.Object().DBRef, map.Object().DBRef)).Contains(reality)))
						return new CallState(NoSuchReality);
					reading = reading.In(reality, attributes);
				}
				return await read(reading);
			});
	}

	/// <summary>The place at arguments 1 to 3; z is 0 when argument 3 is empty or missing.</summary>
	private static WorldPosition? Position(IMUSHCodeParser parser) =>
		WorldPosition.Parse(Arg(parser, 3) is { Length: > 0 } z ? $"{Arg(parser, 1)},{Arg(parser, 2)},{z}" : $"{Arg(parser, 1)},{Arg(parser, 2)}");

	/// <summary>
	/// The places from (left, bottom) to (right, top) argument 3 names: on one level, or seen from above on the levels
	/// <c>&lt;low&gt;:&lt;high&gt;</c>. Reads their records only when one of <paramref name="fields"/> needs them.
	/// </summary>
	private static async ValueTask<WorldView> ViewAsync(IMUSHCodeParser parser, Reading reading, WorldLevels levels, WorldFieldList<WorldPlaceField>? fields,
		int left, int bottom, int right, int top) =>
		new(reading.Store, reading.Land, reading.Record, reading.Examine, levels, left, bottom, right, top,
			fields is not null && fields.Fields.Any(WorldPlaceFields.NeedsRecords), await KnownAsync(parser, reading, levels, left, bottom, right, top));

	/// <summary>The places of a window the executor has seen, by level; null when the map shows them everything.</summary>
	private static async ValueTask<IReadOnlyDictionary<int, WorldKnown>?> KnownAsync(IMUSHCodeParser parser, Reading reading, WorldLevels levels,
		int left, int bottom, int right, int top)
	{
		var explored = parser.ServiceProvider.GetRequiredService<WorldExplored>();
		if (reading.Examine || await explored.RadiusAsync(reading.Map, reading.Land.Reality) is null) return null;
		var executor = await WorldMaps.ExecutorAsync(parser);
		var known = new Dictionary<int, WorldKnown>();
		foreach (var level in reading.Record.Levels.Where(level => level >= levels.Low && level <= levels.High))
		{
			if (await explored.KnownAsync(executor, reading.Map, reading.Land.Reality, level, left, bottom, right, top) is { } on) known[level] = on;
		}
		return known;
	}

	/// <summary>What <paramref name="field"/> gives where nothing is painted: nothing, or for the character drawn, a space.</summary>
	private static string Blank(WorldPlaceField field) => field == WorldPlaceField.Char ? " " : "";

	/// <summary>One field of the place at <paramref name="at"/>, as the reader may see it; <see cref="Blank"/> when nothing is painted there.</summary>
	private static async ValueTask<WorldValue> FieldAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition at,
		WorldPlaceField field)
	{
		if (!view.Knows(at)) return Blank(field);
		// A place may be named, or given data and ways, before it is painted.
		if (field == WorldPlaceField.Name) return view.Place(at)?.Name ?? "";
		if (field == WorldPlaceField.Ways) return PlaceWays(reading, at);
		if (field == WorldPlaceField.Panes) return Walls(view.Panes(at));
		if (field == WorldPlaceField.Data)
			return WorldPlaceData.Visible(view.Place(at)?.Data, reading.Examine) is { Length: > 0 } data ? new WorldJson(data) : "";
		if (reading.Record.Type(view.Cell(at).Terrain) is not { } type) return Blank(field);
		return field switch
		{
			WorldPlaceField.Type => type,
			WorldPlaceField.Level => at.Z,
			WorldPlaceField.X => at.X,
			WorldPlaceField.Y => at.Y,
			WorldPlaceField.Id => WorldPlaceId.Of(reading.Map.Object().DBRef, at.X, at.Y, at.Z),
			WorldPlaceField.Label => (await reading.Legend.TerrainAsync(type)).Label,
			WorldPlaceField.Char => (await reading.Legend.TerrainAsync(type)).Glyph,
			WorldPlaceField.Closed => (await reading.Legend.TerrainAsync(type)).Closed is not null,
			WorldPlaceField.Reason => (await reading.Legend.TerrainAsync(type)).Closed ?? "",
			WorldPlaceField.Icon => view.Render(at, "icon") ?? (await reading.Legend.TerrainAsync(type)).Icon ?? "",
			WorldPlaceField.Tone => view.Render(at, "tone")?.ToLowerInvariant() ?? (await reading.Legend.TerrainAsync(type)).Tone ?? "",
			WorldPlaceField.Image => view.Render(at, "image") ?? "",
			WorldPlaceField.Walls => Walls(view.Walls(at)),
			WorldPlaceField.Coords => at.ToString(),
			WorldPlaceField.Sight => (await reading.Legend.SightAsync(type)).Sight.ToString().ToLowerInvariant(),
			WorldPlaceField.Height => view.Detail(at).Level ?? (await reading.Legend.SightAsync(type)).Height,
			WorldPlaceField.Tile => view.Detail(at).Shown(MapDetail.Tile) ?? "",
			WorldPlaceField.Ground => view.Detail(at).Shown(MapDetail.Ground) ?? "",
			WorldPlaceField.Decor => view.Detail(at).Decor ?? MapDetail.All,
			WorldPlaceField.Screens => WorldItems.Of([.. view.Screens(at, await reading.Legend.SightRulesAsync())]),
			WorldPlaceField.Permanent => await StandingAsync(parser, reading, view, at) is { } room && reading.Store.Room(room) is { Permanent: true },
			_ => await StandingAsync(parser, reading, view, at) is { } room ? $"#{room.Number}" : "",
		};
	}

	/// <summary>The room standing on a place; none for a hidden one.</summary>
	private static async ValueTask<DBRef?> StandingAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition at) =>
		view.Hidden(at) ? null : await parser.ServiceProvider.GetRequiredService<WorldRooms>().StandingAsync(reading.Map.Object().DBRef, at);

	/// <summary>Sides as <c>&lt;side&gt;:&lt;state&gt;</c>, and as an object of side to state.</summary>
	private static WorldItems Walls(IReadOnlyList<(string Side, string State)> walls) =>
		new([.. walls.Select(wall => $"{wall.Side}:{wall.State}")],
			() => new JsonObject(walls.Select(wall => KeyValuePair.Create(wall.Side, (JsonNode?)wall.State))));

	/// <summary>The ways out of a place worldway() takes: on a graph map its own the reader may learn of, by name.</summary>
	private static WorldItems PlaceWays(Reading reading, WorldPosition at)
	{
		if (reading.Record.Space != MapSpaces.Graph) return WorldItems.Of([.. WorldWays.Directions(reading.Record.Space)]);
		return WorldItems.Of([.. reading.Store.Links(reading.Land, at.X, at.Y, at.Z)
			.Where(link => WorldWays.Visible(reading.Store, reading.Land, reading.Examine, at, link))
			.Select(link => link.Way)]);
	}

	/// <summary>Each of the <paramref name="fields"/> of a place.</summary>
	private static async ValueTask<(WorldPlaceField Field, WorldValue Value)[]> ValuesAsync(IMUSHCodeParser parser, Reading reading,
		WorldView view, WorldPosition at, WorldFieldList<WorldPlaceField> fields)
	{
		var values = new (WorldPlaceField, WorldValue)[fields.Fields.Count];
		for (var index = 0; index < values.Length; index++)
			values[index] = (fields.Fields[index], await FieldAsync(parser, reading, view, at, fields.Fields[index]));
		return values;
	}

	/// <summary>
	/// What was asked of one thing: JSON, or its fields with the separator at argument <paramref name="osep"/> between them,
	/// <c>|</c> when it is missing. That separator goes between the items of a field asked for alone.
	/// </summary>
	private static CallState Result<T>(IMUSHCodeParser parser, WorldFieldList<T> fields, IReadOnlyList<(T Field, WorldValue Value)> values, int osep)
		where T : struct, Enum => fields switch
		{
			{ Json: true } => new CallState(WorldValues.Write(WorldValues.Object(values))),
			{ Fields.Count: 1 } when values[0].Value is WorldItems list && GivenSeparator(parser, osep) is { } given =>
				Joined(parser, given, [.. list.Items.Select(MarkupText.Plain)]),
			{ Fields.Count: 1 } => new CallState(values[0].Value.Text()),
			_ => Joined(parser, Separator(parser, osep, "|"), [.. values.Select(entry => entry.Value.Text())]),
		};

	/// <summary>The parts with <paramref name="separator"/> between them, unless that passes the output ceiling.</summary>
	private static CallState Joined(IMUSHCodeParser parser, MarkupText separator, IReadOnlyList<MarkupText> parts) =>
		FunctionLimits.ExceedsCombinedOutput(parser.CurrentState, parts, separator.Length)
			? FunctionLimits.RejectOutput(parser.CurrentState)
			: new CallState(MarkupText.Join(separator, parts));

	/// <summary>
	/// One place of a row as text: its fields with <paramref name="fieldSeparator"/> between them. With nothing painted, a
	/// field asked for alone is <see cref="Blank"/> and several are nothing. Null when it does not fit in
	/// <paramref name="left"/>.
	/// </summary>
	private static async ValueTask<MarkupText?> ElementAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition? at,
		WorldFieldList<WorldPlaceField> fields, MarkupText fieldSeparator, OutputRoom left)
	{
		if (at is not { } place) return MarkupText.Plain(fields.Fields.Count == 1 ? Blank(fields.Fields[0]) : "");
		var texts = (await ValuesAsync(parser, reading, view, place, fields)).Select(entry => entry.Value.Text()).ToArray();
		return left.Take(texts.Sum(text => (long)text.Length) + (long)fieldSeparator.Length * (texts.Length - 1))
			? MarkupText.Join(fieldSeparator, texts)
			: null;
	}

	/// <summary>
	/// Adds one place to a row of JSON: null with nothing painted, else its fields, and <paramref name="mark"/>, when there
	/// is one, under <c>mark</c>. False when it does not fit in <paramref name="left"/>.
	/// </summary>
	private static async ValueTask<bool> AddNodeAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition? at,
		WorldFieldList<WorldPlaceField> fields, OutputRoom left, JsonArray row, string mark = "")
	{
		JsonObject? node = null;
		if (at is { } place)
		{
			var values = await ValuesAsync(parser, reading, view, place, fields);
			if (!left.Take(values.DistinctBy(entry => entry.Field).Sum(entry => (long)entry.Value.Text().Length))) return false;
			node = WorldValues.Object(values);
		}
		if (mark.Length > 0) (node ??= [])["mark"] = mark;
		row.Add((JsonNode?)node);
		return true;
	}

	/// <summary>What is wrong with an argument 3 that names no levels: a range, or the place's own level.</summary>
	private static string LevelError(IMUSHCodeParser parser) => Arg(parser, 3) is var z && (z.Contains(':') || z.Contains(WorldLevels.LayerMark)) ? BadLevels : BadPlace;

	/// <summary>
	/// What <paramref name="draw"/> gives of the view: once looking down through its levels, or once for each layer, with the
	/// separator at argument <paramref name="lsep"/> between them.
	/// </summary>
	private static async ValueTask<CallState> LayersAsync(IMUSHCodeParser parser, WorldView view, WorldLevels levels, int lsep, string missing,
		Func<WorldView, OutputRoom, ValueTask<MarkupText?>> draw)
	{
		var left = new OutputRoom(parser.CurrentState);
		var layers = new List<MarkupText>();
		foreach (var layer in Views(view, levels))
		{
			if (await draw(layer, left) is not { } drawn) return FunctionLimits.RejectOutput(parser.CurrentState);
			layers.Add(drawn);
		}
		return Joined(parser, Separator(parser, lsep, missing), layers);
	}

	/// <summary><see cref="LayersAsync"/> as JSON: what is read, or for layers an array of one for each.</summary>
	private static async ValueTask<CallState> LayersJsonAsync(IMUSHCodeParser parser, WorldView view, WorldLevels levels,
		Func<WorldView, OutputRoom, ValueTask<JsonArray?>> read)
	{
		var left = new OutputRoom(parser.CurrentState);
		var layers = new JsonArray();
		foreach (var layer in Views(view, levels))
		{
			if (await read(layer, left) is not { } given) return FunctionLimits.RejectOutput(parser.CurrentState);
			if (!levels.Layered) return new CallState(WorldValues.Write(given));
			layers.Add((JsonNode?)given);
		}
		return new CallState(WorldValues.Write(layers));
	}

	private static IEnumerable<WorldView> Views(WorldView view, WorldLevels levels) =>
		levels.Layered ? levels.Layers().Select(view.Layer) : [view];

	/// <summary>Whether <paramref name="places"/> on every layer are too many to read at once.</summary>
	private static bool TooMany(WorldLevels levels, int places) =>
		levels.Layered && places * (levels.High - levels.Low + 1) > MaxLayeredPlaces;

	/// <summary>The separator at argument <paramref name="index"/>, kept as given; null when it is missing.</summary>
	private static MarkupText? GivenSeparator(IMUSHCodeParser parser, int index) =>
		parser.CurrentState.ArgumentList.TryGetValue(index.ToString(), out var arg) ? arg.Message ?? MarkupText.Empty : null;

	/// <summary>The separator at argument <paramref name="index"/>, kept as given; <paramref name="missing"/> when it is missing.</summary>
	private static MarkupText Separator(IMUSHCodeParser parser, int index, string missing) =>
		GivenSeparator(parser, index) ?? MarkupText.Plain(missing);

	/// <summary>
	/// worldcell(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;[, &lt;z&gt;[, &lt;fields&gt;[, &lt;osep&gt;]]]): each
	/// <see cref="WorldPlaceField"/> asked for of the place (its <c>type</c> by default).
	/// </summary>
	[SharpFunction(Name = "worldcell", MinArgs = 3, MaxArgs = 6, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "fields", "osep"])]
	public static ValueTask<CallState> WorldCell(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (Position(parser) is not { } at) return new CallState(BadPlace);
			if (WorldFieldList<WorldPlaceField>.Parse(Arg(parser, 4), WorldPlaceField.Type, WorldPlaceFields.All) is not { } fields)
				return new CallState(BadField);
			var view = await ViewAsync(parser, reading, new WorldLevels(at.Z, at.Z), fields, at.X, at.Y, at.X, at.Y);
			var values = await ValuesAsync(parser, reading, view, at, fields);
			// Nothing painted is not closed, and its room has no place to stay on.
			var told = values.Select(entry => (entry.Field, !fields.Json && entry is { Field: WorldPlaceField.Closed or WorldPlaceField.Permanent, Value: string }
				? false : entry.Value)).ToArray();
			return Result(parser, fields, told, 5);
		});

	/// <summary>
	/// worldrow(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;, &lt;z&gt;, &lt;width&gt;[, &lt;fields&gt;[, &lt;osep&gt;[, &lt;fsep&gt;[, &lt;lsep&gt;]]]]): each
	/// <see cref="WorldPlaceField"/> asked for (<c>type</c> by default) of each of the <c>width</c> places (at most 100) from a
	/// place eastward, <c>osep</c> (<c>|</c> by default) between places and <c>fsep</c> (<c>^</c> by default) between a place's
	/// fields. A place with nothing painted is an empty element (a space for <c>char</c>), so the first element is always the
	/// place asked for; as JSON the row is an array, with null for such a place. Given <c>&lt;low&gt;:&lt;high&gt;</c> for z,
	/// each is the highest place painted on those levels. Given <c>&lt;first&gt;..&lt;last&gt;</c>, there is a row for each
	/// level, <c>lsep</c> (a new line by default) between them.
	/// </summary>
	[SharpFunction(Name = "worldrow", MinArgs = 5, MaxArgs = 9, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "width", "fields", "osep", "fsep", "lsep"])]
	public static ValueTask<CallState> WorldRow(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (WorldLevels.Parse(Arg(parser, 3)) is not { } levels) return new CallState(LevelError(parser));
			if (WorldPosition.Parse($"{Arg(parser, 1)},{Arg(parser, 2)},{levels.Low}") is not { } start) return new CallState(BadPlace);
			if (!int.TryParse(Arg(parser, 4), out var width) || width is < 1 or > MaxWidth) return new CallState(BadWidth);
			if (WorldFieldList<WorldPlaceField>.Parse(Arg(parser, 5), WorldPlaceField.Type, WorldPlaceFields.All) is not { } fields)
				return new CallState(BadField);

			if (TooMany(levels, width)) return new CallState(BadLevels);
			var view = await ViewAsync(parser, reading, levels, fields, start.X, start.Y, start.X + width - 1, start.Y);
			var (y, columns) = (start.Y, Enumerable.Range(start.X, width));
			if (fields.Json)
				return await LayersJsonAsync(parser, view, levels, async (layer, left) =>
				{
					var row = new JsonArray();
					foreach (var x in columns)
						if (!await AddNodeAsync(parser, reading, layer, layer.Top(x, y), fields, left, row)) return null;
					return row;
				});
			var (separator, fieldSeparator) = (Separator(parser, 6, "|"), Separator(parser, 7, FieldSeparator));
			return await LayersAsync(parser, view, levels, 8, "\n", async (layer, left) =>
			{
				var values = new List<MarkupText>(width);
				foreach (var x in columns)
				{
					if (await ElementAsync(parser, reading, layer, layer.Top(x, y), fields, fieldSeparator, left) is not { } element
						|| (values.Count > 0 && !left.Take(separator.Length))) return null;
					values.Add(element);
				}
				return MarkupText.Join(separator, values);
			});
		});

	/// <summary>
	/// worldrows(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;, &lt;z&gt;, &lt;width&gt;, &lt;height&gt;[, &lt;what&gt;]): the terrain of a rectangle of places, or with
	/// a kind of <see cref="MapDetail"/> that detail of each, in the form <c>@world/paint/rows</c> takes (<see cref="LandRows"/>). (x, y) is the northwest
	/// corner. For a reality, only what is painted for that reality. A place the executor has not seen reads as one with nothing painted, as does a detail
	/// of a hidden place.
	/// </summary>
	[SharpFunction(Name = "worldrows", MinArgs = 6, MaxArgs = 7, Flags = FunctionFlags.Regular, ParameterNames = ["map", "x", "y", "z", "width", "height", "what"])]
	public static ValueTask<CallState> WorldRows(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (Position(parser) is not { } from) return new CallState(BadPlace);
			if (!int.TryParse(Arg(parser, 4), out var width) || !int.TryParse(Arg(parser, 5), out var height) || width < 1 || height < 1 || (long)width * height > WorldStore.MaxPaint)
				return new CallState(BadWidth);
			var what = Arg(parser, 6).ToLowerInvariant();
			if (what is not ("" or "type") && !MapDetail.Kinds.Contains(what)) return new CallState(BadField);
			var (bottom, right) = (from.Y - height + 1, from.X + width - 1);
			var painted = what is "" or "type" ? reading.Store.Painted(reading.Land, from.Z, from.X, bottom, right, from.Y) : Details(reading, what, from.Z, from.X, bottom, right, from.Y);
			var known = await KnownAsync(parser, reading, new(from.Z, from.Z), from.X, bottom, right, from.Y);
			bool Knows(int x, int y) => known is null || (known.GetValueOrDefault(from.Z)?.Holds(x, y) ?? false);
			var places = new Dictionary<(int X, int Y), string?>(width * height);
			for (var y = from.Y; y > from.Y - height; y--)
				for (var x = from.X; x < from.X + width; x++) places[(x, y)] = Knows(x, y) ? painted.GetValueOrDefault((x, y)) : null;
			var text = LandRows.Write(places).Text;
			return FunctionLimits.ExceedsOutput(parser.CurrentState, text.Length) ? FunctionLimits.RejectOutput(parser.CurrentState) : new CallState(text);
		});

	/// <summary>What is set of one kind of detail in a rectangle, without the places whose data hides them from the reader.</summary>
	private static Dictionary<(int X, int Y), string> Details(Reading reading, string kind, int level, int left, int bottom, int right, int top)
	{
		var hidden = reading.Examine ? [] : (reading.Store.Window(reading.Land, level, left, bottom, right, top)?.Places ?? new Dictionary<(int X, int Y), WorldPlaceRecord>())
			.Where(place => WorldPlaceData.Hidden(WorldPlaceData.Parse(place.Value.Data))).Select(place => place.Key).ToHashSet();
		return reading.Store.PaintedDetails(reading.Land, level, left, bottom, right, top)
			.Where(place => place.Value[kind] is not null && !hidden.Contains(place.Key)).ToDictionary(place => place.Key, place => place.Value[kind]!);
	}

	/// <summary>
	/// worldmap(&lt;map&gt;[, &lt;fields&gt;[, &lt;osep&gt;]]): a world map's <c>space</c> (the default: <c>square</c>, <c>hex</c>, <c>pointy-hex</c>
	/// or <c>graph</c>), <c>sides</c> (its places' sides, by letter), <c>ways</c> (the directions worldway() takes there; on a
	/// graph map, every way of every place, by name), <c>names</c> (on a graph map, each of those ways' full names,
	/// <c>|</c> between them), <c>levels</c> (the levels painted, lowest first) or <c>box</c> (the painted box as
	/// <c>left bottom right top</c>, empty before anything is painted), <c>realities</c> (those the viewer, the executor when
	/// left out, perceives the map in) or <c>reality</c> (the one of them drawn for the viewer).
	/// </summary>
	[SharpFunction(Name = "worldmap", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["map", "fields", "osep", "viewer"])]
	public static ValueTask<CallState> WorldMap(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (WorldFieldList<MapField>.Parse(Arg(parser, 1), MapField.Space) is not { } fields)
				return new CallState(BadField);
			var choice = MapRealityChoice.Ordinary;
			if (fields.Fields.Contains(MapField.Realities) || fields.Fields.Contains(MapField.Reality))
			{
				switch (await SomeoneAsync(parser, reading, 3))
				{
					case CallState refusal: return refusal;
					case AnySharpObject viewer:
						choice = await MapRealityChoice.OfAsync(parser.ServiceProvider.GetRequiredService<IRealityLayers>(),
							parser.ServiceProvider.GetRequiredService<IAttributeService>(), viewer, reading.Map);
						break;
				}
			}
			return Result(parser, fields, [.. fields.Fields.Select(field => (field, field switch
			{
				MapField.Realities => WorldItems.Of([.. choice.Perceived]),
				MapField.Reality => choice.Shown ?? "",
				_ => MapValue(reading, field),
			}))], 2);
		});

	/// <summary>Someone an argument names, or what the function answers instead.</summary>
	private union Someone(AnySharpObject, CallState);

	/// <summary>
	/// The object argument <paramref name="index"/> names, the executor when it is empty. What another object may see or do
	/// on a map is told to who may examine the map.
	/// </summary>
	private static async ValueTask<Someone> SomeoneAsync(IMUSHCodeParser parser, Reading reading, int index)
	{
		var executor = await WorldMaps.ExecutorAsync(parser);
		if (Arg(parser, index) is not { Length: > 0 } name) return executor;
		switch (await parser.ServiceProvider.GetRequiredService<ILocateService>()
			.LocateAndNotifyIfInvalidWithCallState(parser, executor, executor, name, LocateFlags.All))
		{
			case Error<CallState> error: return error.Value;
			case AnySharpObject found when found.Object().DBRef.Number == executor.Object().DBRef.Number || reading.Examine: return found;
			default: return new CallState(ErrorMessages.Returns.PermissionDenied);
		}
	}

	private static WorldValue MapValue(Reading reading, MapField field)
	{
		var record = reading.Record;
		var graph = record.Space == MapSpaces.Graph;
		return field switch
		{
			MapField.Space => record.Space,
			MapField.Sides => WorldItems.Of([.. WorldGrid.Sides(record.Space).Select(WorldGrid.Letter)]),
			MapField.Ways => WorldItems.Of(graph ? [.. Ways(reading).Select(way => way.Way)] : [.. WorldWays.Directions(record.Space)]),
			MapField.Names => WorldItems.Of(graph ? [.. Ways(reading).Select(way => way.Names)] : [], "|"),
			MapField.Levels => new WorldItems([.. record.Levels.Select(level => level.ToString())],
				() => new JsonArray([.. record.Levels.Select(level => (JsonNode?)level)])),
			_ when !record.Painted => "",
			_ => new WorldItems([$"{record.Left}", $"{record.Bottom}", $"{record.Right}", $"{record.Top}"],
				() => new JsonObject { ["left"] = record.Left, ["bottom"] = record.Bottom, ["right"] = record.Right, ["top"] = record.Top }),
		};
	}

	/// <summary>
	/// A graph map's ways the reader may learn of, one for each way name, in order: the names every way by that name goes
	/// by, the first way's first, so one exit by them walks any of those ways.
	/// </summary>
	private static IEnumerable<(string Way, string Names)> Ways(Reading reading)
	{
		return reading.Store.AllLinks(reading.Land)
			.Where(entry => WorldWays.Visible(reading.Store, reading.Land, reading.Examine, entry.From, entry.Link))
			.GroupBy(entry => entry.Link.Way)
			.OrderBy(group => group.Key, StringComparer.Ordinal)
			.Select(group => (group.Key, string.Join(";", group
				.SelectMany(entry => entry.Link.NameList)
				.Distinct(StringComparer.OrdinalIgnoreCase))));
	}

	/// <summary>
	/// worldway(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;, &lt;z&gt;, &lt;direction&gt;[, &lt;fields&gt;[, &lt;mover&gt;[, &lt;osep&gt;]]]): the way out of a
	/// place toward one of its sides, or on a square map a diagonal: its <c>state</c> (the default: open, oneway, lock, closed, wall or none),
	/// <c>reason</c>, or <c>to</c>, the place it leads to. Given a mover, each lock on the way is evaluated for them, as an
	/// exit's lock is, with the map as the locked object: a lock they pass is open. They walk in the realities of the map they
	/// are present in, receiving and transmitting its layer, unless the map is given with one: the way is the best of those.
	/// Naming a mover other than yourself needs examine of the map.
	/// </summary>
	[SharpFunction(Name = "worldway", MinArgs = 5, MaxArgs = 8, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "direction", "fields", "mover", "osep"])]
	public static ValueTask<CallState> WorldWay(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (Position(parser) is not { } at) return new CallState(BadPlace);
			var graph = reading.Record.Space == MapSpaces.Graph;
			IReadOnlyList<WorldSide>? direction = null;
			if (!graph)
			{
				if (WorldWays.ParseDirection(Arg(parser, 4), reading.Record.Space) is not { } parsed) return new CallState(BadDirection);
				direction = parsed;
			}
			if (WorldFieldList<WayField>.Parse(Arg(parser, 5), WayField.State) is not { } fields) return new CallState(BadField);

			Func<string, ValueTask<bool>>? unlock = null;
			IReadOnlyList<Reading> lands = [reading];
			if (Arg(parser, 6).Length > 0)
			{
				switch (await SomeoneAsync(parser, reading, 6))
				{
					case CallState refusal: return refusal;
					case AnySharpObject mover:
						unlock = Unlock(parser, reading.Map, mover);
						if (reading.Land.Reality is null) lands = await WalkedAsync(parser, reading, mover);
						break;
				}
			}

			WorldWay? found = null;
			foreach (var land in lands)
			{
				var each = await WayAsync(land);
				if (found is null || each.State < found.State) found = each;
				if (found.State == WorldWayState.Open) break;
			}
			// With reality on, someone in none of the map's realities has no way through any of them.
			var way = found ?? await WayAsync(reading) with { State = WorldWayState.None, Reason = null };
			return Result(parser, fields, [.. fields.Fields.Select(field => (field, field switch
			{
				WayField.State => (WorldValue)way.StateWord,
				WayField.Reason => way.Reason ?? "",
				// A graph map's way that leads nowhere the reader may know of has no place to name.
				_ when graph && way.State == WorldWayState.None => "",
				_ => way.To.ToString(),
			}))], 7);

			async ValueTask<WorldWay> WayAsync(Reading land)
			{
				var way = direction is not null
					? await WorldWays.WayAsync(land.Store, land.Record, land.Legend, land.Land, land.Examine, at, direction, unlock)
					: await WorldWays.LinkAsync(land.Store, land.Record, land.Legend, land.Land, land.Examine, at, Arg(parser, 4), unlock);
				// Leave out the ways from a place the reader has never seen, and on a graph map the ways to one.
				return await KnowsAsync(land, at) && (!graph || await KnowsAsync(land, way.To)) ? way : way with { State = WorldWayState.None, Reason = null };
			}

			async ValueTask<bool> KnowsAsync(Reading land, WorldPosition place) =>
				await KnownAsync(parser, land, new WorldLevels(place.Z, place.Z), place.X, place.Y, place.X, place.Y) is not { } known
				|| (known.GetValueOrDefault(place.Z)?.Holds(place.X, place.Y) ?? false);
		});

	/// <summary>
	/// The map as each reality <paramref name="mover"/> walks in has it: those of the map they are present in, or its
	/// ordinary land while reality is disabled.
	/// </summary>
	private static async ValueTask<IReadOnlyList<Reading>> WalkedAsync(IMUSHCodeParser parser, Reading reading, AnySharpObject mover)
	{
		if (!await parser.ServiceProvider.GetRequiredService<IRealityPolicy>().IsEnabledAsync()) return [reading];
		var present = await parser.ServiceProvider.GetRequiredService<IRealityLayers>()
			.PresentAsync(mover.Object().DBRef, reading.Map.Object().DBRef);
		var attributes = parser.ServiceProvider.GetRequiredService<IAttributeService>();
		return [.. present.Select(reality => reading.In(reality, attributes))];
	}

	/// <summary>
	/// Whether <paramref name="mover"/> passes a lock key, with <paramref name="map"/> as the locked object. A side's key
	/// was bound when it was set; a legend's key is typed into an attribute, so its names are found as the map finds them.
	/// An empty key or one that names nothing lets nobody through.
	/// </summary>
	private static Func<string, ValueTask<bool>> Unlock(IMUSHCodeParser parser, AnySharpObject map, AnySharpObject mover)
	{
		var keys = parser.ServiceProvider.GetRequiredService<IBooleanExpressionParser>();
		var locks = parser.ServiceProvider.GetRequiredService<ILockService>();
		return async key =>
		{
			if (string.IsNullOrWhiteSpace(key)) return false;
			if (keys.IsBound(key)) return await locks.Evaluate(key, map, mover);
			return await keys.BindAsync(key, map) is string bound && await locks.Evaluate(bound, map, mover);
		};
	}

	/// <summary>
	/// worlddraw(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;[, &lt;z&gt;[, &lt;radius&gt;[, &lt;mark&gt;[, &lt;fields&gt;[, &lt;osep&gt;[, &lt;rsep&gt;[, &lt;fsep&gt;[, &lt;lsep&gt;]]]]]]]]): the
	/// places within &lt;radius&gt; (3 by default, at most 20) of a place, one character each and north up, a row a line. A
	/// place with nothing painted is a space; &lt;mark&gt;, when given, stands in the centre. A hex map draws each column two
	/// characters apart and each column half a row above the one to its west, so a place's row takes two lines. Given
	/// &lt;low&gt;:&lt;high&gt; for z, each place is the highest painted on those levels. Given fields, a line is a row of
	/// places on any map, as worldrow() gives one, a hex place out of the radius being an empty element, and &lt;rsep&gt;
	/// (a new line by default) goes between rows. Given &lt;first&gt;..&lt;last&gt; for z, there is a drawing for each level,
	/// &lt;lsep&gt; (a blank line by default) between them.
	/// </summary>
	[SharpFunction(Name = "worlddraw", MinArgs = 3, MaxArgs = 11, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "radius", "mark", "fields", "osep", "rsep", "fsep", "lsep"])]
	public static ValueTask<CallState> WorldDraw(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (WorldLevels.Parse(Arg(parser, 3)) is not { } levels) return new CallState(LevelError(parser));
			if (WorldPosition.Parse($"{Arg(parser, 1)},{Arg(parser, 2)},{levels.Low}") is not { } at) return new CallState(BadPlace);
			var radius = 3;
			if (Arg(parser, 4) is { Length: > 0 } given && (!int.TryParse(given, out radius) || radius is < 0 or > MaxRadius))
				return new CallState(BadRadius);
			var mark = parser.CurrentState.ArgumentList.TryGet(5, out var markArg) ? markArg.Message?.ToPlainText() ?? "" : "";
			WorldFieldList<WorldPlaceField>? fields = null;
			if (Arg(parser, 6) is { Length: > 0 } names)
			{
				fields = WorldFieldList<WorldPlaceField>.Parse(names, WorldPlaceField.Type, WorldPlaceFields.All);
				if (fields is null) return new CallState(BadField);
			}

			if (TooMany(levels, (2 * radius + 1) * (2 * radius + 1))) return new CallState(BadLevels);
			var view = await ViewAsync(parser, reading, levels, fields, at.X - radius, at.Y - radius, at.X + radius, at.Y + radius);
			if (fields is { Json: true })
				return await LayersJsonAsync(parser, view, levels, async (layer, left) =>
					left.Take(mark.Length) ? await RowsJsonAsync(parser, reading, layer, at, radius, mark, fields, left) : null);
			return await LayersAsync(parser, view, levels, 10, "\n\n", async (layer, left) => !left.Take(mark.Length) ? null : fields is not null
				? await RowsAsync(parser, reading, layer, at, radius, mark, fields, left)
				: MarkupText.Plain(reading.Record.Space switch
				{
					MapSpaces.Hex => await HexDrawingAsync(reading, layer, at, radius, mark),
					MapSpaces.PointyHex => await PointyHexDrawingAsync(reading, layer, at, radius, mark),
					_ => await SquareDrawingAsync(reading, layer, at, radius, mark),
				}));
		});

	/// <summary>
	/// The fields of each place in the square of side 2·radius + 1 around <paramref name="at"/>, row by row, north first; null when they do not fit in <paramref name="left"/>.
	/// On a hex map a place more than <paramref name="radius"/> steps away is empty, so an element's position always names
	/// its place.
	/// </summary>
	private static async ValueTask<MarkupText?> RowsAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition at,
		int radius, string mark, WorldFieldList<WorldPlaceField> fields, OutputRoom left)
	{
		var separator = Separator(parser, 7, "|");
		var fieldSeparator = Separator(parser, 9, FieldSeparator);
		var rows = new List<MarkupText>(2 * radius + 1);
		for (var dy = radius; dy >= -radius; dy--)
		{
			var row = new List<MarkupText>(2 * radius + 1);
			for (var dx = -radius; dx <= radius; dx++)
			{
				var element = dx == 0 && dy == 0 && mark.Length > 0
					? MarkupText.Plain(mark)
					: await ElementAsync(parser, reading, view, Drawn(reading, view, at, dx, dy, radius), fields, fieldSeparator, left);
				if (element is null || (dx > -radius && !left.Take(separator.Length))) return null;
				row.Add(element);
			}
			rows.Add(MarkupText.Join(separator, row));
		}
		var rowSeparator = Separator(parser, 8, "\n");
		return left.Take((long)rowSeparator.Length * (rows.Count - 1)) ? MarkupText.Join(rowSeparator, rows) : null;
	}

	/// <summary>
	/// <see cref="RowsAsync"/> as JSON: an array of rows, each an array of places. The centre keeps its fields and has
	/// <paramref name="mark"/>, when given, under <c>mark</c>.
	/// </summary>
	private static async ValueTask<JsonArray?> RowsJsonAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition at,
		int radius, string mark, WorldFieldList<WorldPlaceField> fields, OutputRoom left)
	{
		var rows = new JsonArray();
		for (var dy = radius; dy >= -radius; dy--)
		{
			var row = new JsonArray();
			for (var dx = -radius; dx <= radius; dx++)
			{
				if (!await AddNodeAsync(parser, reading, view, Drawn(reading, view, at, dx, dy, radius), fields, left, row, dx == 0 && dy == 0 ? mark : ""))
					return null;
			}
			rows.Add((JsonNode?)row);
		}
		return rows;
	}

	/// <summary>The place drawn (dx, dy) from the centre: none with nothing painted, or on a hex map out of the radius.</summary>
	private static WorldPosition? Drawn(Reading reading, WorldView view, WorldPosition at, int dx, int dy, int radius) =>
		reading.Record.Space is MapSpaces.Hex or MapSpaces.PointyHex && Math.Abs(dx + dy) > radius ? null : view.Top(at.X + dx, at.Y + dy);

	/// <summary>The places of the square of side 2·radius + 1 around <paramref name="at"/>, north up.</summary>
	private static async ValueTask<string> SquareDrawingAsync(Reading reading, WorldView view, WorldPosition at, int radius, string mark)
	{
		var drawing = new StringBuilder();
		for (var y = at.Y + radius; y >= at.Y - radius; y--)
		{
			if (y != at.Y + radius) drawing.Append('\n');
			for (var x = at.X - radius; x <= at.X + radius; x++)
				drawing.Append(x == at.X && y == at.Y && mark.Length > 0 ? mark : await GlyphAsync(reading, view, x, y));
		}
		return drawing.ToString();
	}

	/// <summary>
	/// The hex places within <paramref name="radius"/> steps of <paramref name="at"/>: column x on character 2·(x − at.X + radius),
	/// and place (x, y) on line 2·radius − (2·(y − at.Y) + x − at.X), so north is up and each column sits half a row
	/// above the one to its left.
	/// </summary>
	private static async ValueTask<string> HexDrawingAsync(Reading reading, WorldView view, WorldPosition at, int radius, string mark)
	{
		// A slot per character position, so a glyph of several UTF-16 units never shifts or splits another.
		var lines = Enumerable.Range(0, 4 * radius + 1).Select(_ => Enumerable.Repeat(" ", 4 * radius + 1).ToArray()).ToArray();
		for (var dx = -radius; dx <= radius; dx++)
		{
			for (var dy = Math.Max(-radius, -dx - radius); dy <= Math.Min(radius, -dx + radius); dy++)
			{
				var (line, column) = (2 * radius - (2 * dy + dx), 2 * (dx + radius));
				lines[line][column] = dx == 0 && dy == 0 && mark.Length > 0 ? mark : await GlyphAsync(reading, view, at.X + dx, at.Y + dy);
			}
		}
		return string.Join("\n", lines.Select(line => string.Concat(line)));
	}

	/// <summary>
	/// The pointy hex places within <paramref name="radius"/> steps of <paramref name="at"/>: row y on line
	/// radius − (y − at.Y), and place (x, y) on character 2·(x − at.X) + (y − at.Y) + 2·radius, so north is up and each
	/// row sits a place's half-width to the right of the one below it.
	/// </summary>
	private static async ValueTask<string> PointyHexDrawingAsync(Reading reading, WorldView view, WorldPosition at, int radius, string mark)
	{
		// A slot per character position, so a glyph of several UTF-16 units never shifts or splits another.
		var lines = Enumerable.Range(0, 2 * radius + 1).Select(_ => Enumerable.Repeat(" ", 4 * radius + 1).ToArray()).ToArray();
		for (var dy = -radius; dy <= radius; dy++)
		{
			for (var dx = Math.Max(-radius, -dy - radius); dx <= Math.Min(radius, -dy + radius); dx++)
			{
				var (line, column) = (radius - dy, 2 * dx + dy + 2 * radius);
				lines[line][column] = dx == 0 && dy == 0 && mark.Length > 0 ? mark : await GlyphAsync(reading, view, at.X + dx, at.Y + dy);
			}
		}
		return string.Join("\n", lines.Select(line => string.Concat(line)));
	}

	private static async ValueTask<string> GlyphAsync(Reading reading, WorldView view, int x, int y) =>
		view.Top(x, y) is { } at && reading.Record.Type(view.Cell(at).Terrain) is { } type
			? (await reading.Legend.TerrainAsync(type)).Glyph
			: " ";

	/// <summary>
	/// worldsight(&lt;map&gt;, &lt;place&gt;[, &lt;radius&gt;[, &lt;fields&gt;[, &lt;osep&gt;[, &lt;fsep&gt;[, &lt;viewer&gt;]]]]]): the painted places
	/// within &lt;radius&gt; (3 by default, at most 20) that can be seen from a place, itself among them, by row from the
	/// north: each <see cref="WorldPlaceField"/> asked for, <c>coords</c> by default. Given a viewer, a place counts when it can be seen in any reality
	/// they perceive the map in, and is told as the first of those has it.
	/// </summary>
	[SharpFunction(Name = "worldsight", MinArgs = 2, MaxArgs = 7, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "place", "radius", "fields", "osep", "fsep", "viewer"])]
	public static ValueTask<CallState> WorldSightFrom(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (GivenPlace(parser, 1) is not { } at) return new CallState(BadPlace);
			var radius = 3;
			if (Arg(parser, 2) is { Length: > 0 } given && (!int.TryParse(given, out radius) || radius is < 0 or > MaxRadius))
				return new CallState(BadRadius);
			if (WorldFieldList<WorldPlaceField>.Parse(Arg(parser, 3), WorldPlaceField.Coords, WorldPlaceFields.All) is not { } fields)
				return new CallState(BadField);
			switch (await SeenAsync(parser, reading, 6))
			{
				case CallState refusal: return refusal;
				case IReadOnlyList<Reading> lands: return await InSightAsync(parser, lands, at, radius, fields);
				default: return new CallState("");
			}
		});

	private static async ValueTask<CallState> InSightAsync(IMUSHCodeParser parser, IReadOnlyList<Reading> lands, WorldPosition at, int radius,
		WorldFieldList<WorldPlaceField> fields)
	{
		var seen = new Dictionary<(int X, int Y), (Reading Land, WorldView View)>();
		foreach (var land in lands)
		{
			var view = await SightViewAsync(parser, land, at.Z, at.X - radius, at.Y - radius, at.X + radius, at.Y + radius);
			if (!view.Knows(at)) continue;
			var sight = await view.SightAsync(land.Legend, at.Z);
			foreach (var place in sight.From(at.X, at.Y, radius).Where(place => view.Knows(new(place.X, place.Y, at.Z)) && land.Record.Type(view.Cell(new WorldPosition(place.X, place.Y, at.Z)).Terrain) is not null))
				seen.TryAdd(place, (land, view));
		}

		var left = new OutputRoom(parser.CurrentState);
		var places = seen.OrderByDescending(entry => entry.Key.Y).ThenBy(entry => entry.Key.X)
			.Select(entry => (At: new WorldPosition(entry.Key.X, entry.Key.Y, at.Z), entry.Value.Land, entry.Value.View));
		if (fields.Json)
		{
			var row = new JsonArray();
			foreach (var place in places)
				if (!await AddNodeAsync(parser, place.Land, place.View, place.At, fields, left, row)) return FunctionLimits.RejectOutput(parser.CurrentState);
			return new CallState(WorldValues.Write(row));
		}
		var (separator, fieldSeparator) = (Separator(parser, 4, "|"), Separator(parser, 5, FieldSeparator));
		var elements = new List<MarkupText>(seen.Count);
		foreach (var place in places)
		{
			if (await ElementAsync(parser, place.Land, place.View, place.At, fields, fieldSeparator, left) is not { } element)
				return FunctionLimits.RejectOutput(parser.CurrentState);
			elements.Add(element);
		}
		return Joined(parser, separator, elements);
	}

	/// <summary>
	/// worldline(&lt;map&gt;, &lt;from&gt;, &lt;to&gt;[, &lt;fields&gt;[, &lt;osep&gt;[, &lt;viewer&gt;]]]): the line of sight between two places: whether
	/// it is <c>clear</c> (the default), the <c>places</c> it crosses after the first, up to and with the last, the first of
	/// them that ends it (<c>stop</c>), and how many steps apart the two are (<c>distance</c>). Given a viewer, it is the line in the first reality they
	/// perceive the map in where it is clear. Places on two levels never see each other.
	/// </summary>
	[SharpFunction(Name = "worldline", MinArgs = 3, MaxArgs = 6, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "from", "to", "fields", "osep", "viewer"])]
	public static ValueTask<CallState> WorldLine(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (GivenPlace(parser, 1) is not { } from || GivenPlace(parser, 2) is not { } to) return new CallState(BadPlace);
			if (WorldFieldList<LineField>.Parse(Arg(parser, 3), LineField.Clear) is not { } fields) return new CallState(BadField);
			var distance = MapSight.Distance(reading.Record.Space, to.X - from.X, to.Y - from.Y);
			if (distance > MapSight.MostDistance) return new CallState(TooFar);
			IReadOnlyList<Reading> lands = [];
			switch (await SeenAsync(parser, reading, 5))
			{
				case CallState refusal: return refusal;
				case IReadOnlyList<Reading> given: lands = given; break;
			}

			MapSightLine? found = null;
			foreach (var land in from.Z == to.Z ? lands : [])
			{
				var view = await SightViewAsync(parser, land, from.Z, Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Max(from.X, to.X), Math.Max(from.Y, to.Y));
				if (!view.Knows(from) || !view.Knows(to)) continue;
				var line = (await view.SightAsync(land.Legend, from.Z)).Line(from.X, from.Y, to.X, to.Y);
				if (line.Clear || found is null) found = line;
				if (line.Clear) break;
			}
			return Result(parser, fields, [.. fields.Fields.Select(field => (field, field switch
			{
				LineField.Clear => (WorldValue)(found is { Clear: true }),
				LineField.Places => WorldItems.Of([.. (found?.Places ?? []).Select(place => new WorldPosition(place.X, place.Y, from.Z).ToString())]),
				LineField.Stop => found?.Stop is var (x, y) ? new WorldPosition(x, y, from.Z).ToString() : "",
				_ => distance,
			}))], 4);
		});

	/// <summary>The places a line or a look needs, with their records, and one more all round: the front of a wood may be just outside.</summary>
	private static async ValueTask<WorldView> SightViewAsync(IMUSHCodeParser parser, Reading land, int level, int left, int bottom, int right, int top)
	{
		var levels = new WorldLevels(level, level);
		return new(land.Store, land.Land, land.Record, land.Examine, levels, left - 1, bottom - 1, right + 1, top + 1, records: true,
			await KnownAsync(parser, land, levels, left, bottom, right, top));
	}

	/// <summary>A place in one argument: <c>x y</c> or <c>x y z</c>, or with commas as <c>worldplace()</c> gives it.</summary>
	private static WorldPosition? GivenPlace(IMUSHCodeParser parser, int index) =>
		WorldPosition.Parse(string.Join(',', Arg(parser, index).Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)));

	/// <summary>The map as each reality someone sees in has it, or what the function answers instead.</summary>
	private union Seen(IReadOnlyList<Reading>, CallState);

	/// <summary>
	/// The land the viewer argument <paramref name="index"/> names sees: that of each reality they perceive the map in. It
	/// is the land the function was given when that is one reality's, when no one is named, and while reality is disabled.
	/// </summary>
	private static async ValueTask<Seen> SeenAsync(IMUSHCodeParser parser, Reading reading, int index)
	{
		IReadOnlyList<Reading> given = [reading];
		if (Arg(parser, index).Length == 0) return new Seen(given);
		switch (await SomeoneAsync(parser, reading, index))
		{
			case CallState refusal: return refusal;
			case AnySharpObject viewer when reading.Land.Reality is null
				&& await parser.ServiceProvider.GetRequiredService<IRealityPolicy>().IsEnabledAsync():
				var attributes = parser.ServiceProvider.GetRequiredService<IAttributeService>();
				var perceived = await parser.ServiceProvider.GetRequiredService<IRealityLayers>()
					.PerceivedAsync(viewer.Object().DBRef, reading.Map.Object().DBRef);
				given = [.. perceived.Select(reality => reading.In(reality, attributes))];
				return new Seen(given);
			default: return new Seen(given);
		}
	}

	/// <summary>The fields of <c>worldexplored()</c>.</summary>
	private enum ExploredField { Count, Total, Percent }

	/// <summary>
	/// worldexplored(&lt;map&gt;[, &lt;character&gt;[, &lt;place or fields&gt;[, &lt;osep&gt;]]]): 1 when the character (the
	/// executor when left out) has seen the place or sees it now, in any reality they perceive the map in, else 0. Without a place, how many of its painted places they have
	/// explored (<c>count</c>, the default), how many there are (<c>total</c>) or how much that is, in whole percent (<c>percent</c>), in the reality given with the map
	/// or the one drawn for them. On a map that shows everyone all its land, every place counts as seen.
	/// </summary>
	[SharpFunction(Name = "worldexplored", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "character", "place|fields", "osep"])]
	public static ValueTask<CallState> WorldExploredBy(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			var someone = await SomeoneAsync(parser, reading, 1);
			if (someone is CallState refusal) return refusal;
			if (someone is not AnySharpObject character) return new CallState(ErrorMessages.Returns.PermissionDenied);
			var explored = parser.ServiceProvider.GetRequiredService<WorldExplored>();
			if (GivenPlace(parser, 2) is { } at)
			{
				var realities = reading.Land.Reality is { } one ? [one] : await explored.SeenInAsync(character.Object().DBRef, reading.Map.Object().DBRef);
				foreach (var reality in realities)
				{
					if (await explored.KnownAsync(character, reading.Map, reality, at.Z, at.X, at.Y, at.X, at.Y) is not { } known || known.Holds(at.X, at.Y))
						return new CallState("1");
				}
				return new CallState("0");
			}
			if (WorldFieldList<ExploredField>.Parse(Arg(parser, 2), ExploredField.Count) is not { } fields) return new CallState(BadField);
			var land = reading.Land.Reality is not null ? reading.Land : reading.Land with
			{
				Reality = (await MapRealityChoice.OfAsync(parser.ServiceProvider.GetRequiredService<IRealityLayers>(),
					parser.ServiceProvider.GetRequiredService<IAttributeService>(), character, reading.Map)).Shown,
			};
			var total = reading.Store.CountPainted(land);
			var count = await explored.RadiusAsync(reading.Map, land.Reality) is null ? total : await explored.CountAsync(character, land);
			return Result(parser, fields, [.. fields.Fields.Select(field => (field, (WorldValue)(int)(field switch
			{
				ExploredField.Count => count,
				ExploredField.Total => total,
				_ => total == 0 ? 0 : count * 100L / total,
			})))], 3);
		});

	/// <summary>
	/// worldroom(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;[, &lt;z&gt;]), or worldroom(&lt;map&gt;, &lt;x&gt;,&lt;y&gt;,&lt;z&gt;) with the
	/// place in one argument as <c>worldway()</c>'s <c>to</c> gives it: the room standing on a place, lending it one
	/// when none does. Needs control of the map.
	/// </summary>
	[SharpFunction(Name = "worldroom", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX,
		ParameterNames = ["map", "x", "y", "z"])]
	public static ValueTask<CallState> WorldRoom(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			var executor = await WorldMaps.ExecutorAsync(parser);
			if (!await parser.ServiceProvider.GetRequiredService<IPermissionService>().Controls(executor, reading.Map))
				return new CallState(ErrorMessages.Returns.PermissionDenied);
			var at = parser.CurrentState.ArgumentList.Count == 2 ? WorldPosition.Parse(Arg(parser, 1)) : Position(parser);
			if (at is not { } place) return new CallState(BadPlace);
			return await parser.ServiceProvider.GetRequiredService<WorldRooms>().RoomAsync(reading.Map, reading.Record, place) switch
			{
				DBRef room => new CallState($"#{room.Number}"),
				Error<string> error => new CallState(error.Value),
			};
		});

	/// <summary>
	/// worldplace(&lt;room&gt;[, &lt;fields&gt;[, &lt;osep&gt;]]): where a room stands: <c>coords</c> (the default, as <c>x,y,z</c>),
	/// <c>x</c>, <c>y</c>, <c>z</c>, <c>map</c>, <c>id</c> or <c>permanent</c> (1 when it was placed there to stay). Empty
	/// (null as JSON) for a room on no world map. Needs to examine the room, or be in it.
	/// </summary>
	[SharpFunction(Name = "worldplace", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular,
		ParameterNames = ["room", "fields", "osep"])]
	public static async ValueTask<CallState> WorldPlace(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await WorldMaps.ExecutorAsync(parser);
		var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
		return await locate.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, Arg(parser, 0), LocateFlags.All,
			async room =>
			{
				if (!room.IsRoom) return new CallState(NotARoom);
				if (WorldFieldList<StandField>.Parse(Arg(parser, 1), StandField.Coords) is not { } fields) return new CallState(BadField);
				var dbref = room.Object().DBRef;
				var inside = (await executor.Where()).Object().DBRef.Number == dbref.Number;
				if (!inside && !await parser.ServiceProvider.GetRequiredService<IPermissionService>().CanExamine(executor, room))
					return new CallState(ErrorMessages.Returns.PermissionDenied);
				if (parser.ServiceProvider.GetRequiredService<WorldStore>().Room(dbref) is not { } stands)
					return new CallState(fields.Json ? "null" : "");
				var map = new DBRef((int)stands.Map, stands.MapCreated);
				var at = new WorldPosition(stands.X, stands.Y, stands.Z);
				return Result(parser, fields, [.. fields.Fields.Select(field => (field, field switch
				{
					StandField.X => (WorldValue)at.X,
					StandField.Y => at.Y,
					StandField.Z => at.Z,
					StandField.Map => new DBRef(map.Number).ToString(),
					StandField.Id => WorldPlaceId.Of(map, at.X, at.Y, at.Z),
					StandField.Permanent => stands.Permanent,
					_ => at.ToString(),
				}))], 2);
			});
	}
}
