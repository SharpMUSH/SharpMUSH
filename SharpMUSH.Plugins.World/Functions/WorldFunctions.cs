using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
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
/// stands on.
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

	/// <summary>The furthest <c>worlddraw()</c> reaches from its centre.</summary>
	public const int MaxRadius = 20;

	/// <summary>The most places <c>worldrow()</c> gives.</summary>
	public const int MaxWidth = 100;

	private sealed record Reading(AnySharpObject Map, WorldMapRecord Record, WorldStore Store, WorldLegend Legend, bool Examine);

	private static string Arg(IMUSHCodeParser parser, int index) =>
		parser.CurrentState.ArgumentList.TryGetValue(index.ToString(), out var arg) ? arg.Message?.ToPlainText().Trim() ?? "" : "";

	private static async ValueTask<CallState> ReadAsync(IMUSHCodeParser parser, Func<Reading, ValueTask<CallState>> read)
	{
		var executor = await WorldMaps.ExecutorAsync(parser);
		var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
		return await locate.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, Arg(parser, 0), LocateFlags.All,
			async map =>
			{
				var store = parser.ServiceProvider.GetRequiredService<WorldStore>();
				if (store.Map(map.Object().DBRef) is not { } record) return new CallState(NotAWorldMap);
				var examine = await parser.ServiceProvider.GetRequiredService<IPermissionService>().CanExamine(executor, map);
				var legend = new WorldLegend(parser.ServiceProvider.GetRequiredService<IAttributeService>(), map);
				return await read(new Reading(map, record, store, legend, examine));
			});
	}

	/// <summary>The place at arguments 1 to 3; z is 0 when argument 3 is empty or missing.</summary>
	private static WorldPosition? Position(IMUSHCodeParser parser) =>
		WorldPosition.Parse(Arg(parser, 3) is { Length: > 0 } z ? $"{Arg(parser, 1)},{Arg(parser, 2)},{z}" : $"{Arg(parser, 1)},{Arg(parser, 2)}");

	/// <summary>
	/// The places from (left, bottom) to (right, top) argument 3 names: on one level, or seen from above on the levels
	/// <c>&lt;low&gt;:&lt;high&gt;</c>. Reads their records only when <paramref name="field"/> needs them.
	/// </summary>
	private static WorldView View(Reading reading, WorldLevels levels, WorldPlaceField? field, int left, int bottom, int right, int top) =>
		new(reading.Store, reading.Map.Object().DBRef, reading.Record, reading.Examine, levels, left, bottom, right, top,
			field is { } read && WorldPlaceFields.NeedsRecords(read));

	/// <summary>What <paramref name="field"/> gives where nothing is painted: nothing, or for the character drawn, a space.</summary>
	private static string Blank(WorldPlaceField field) => field == WorldPlaceField.Char ? " " : "";

	/// <summary>One field of the place at <paramref name="at"/>, as the reader may see it; <see cref="Blank"/> when nothing is painted there.</summary>
	private static async ValueTask<string> FieldAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition at,
		WorldPlaceField field)
	{
		// A place may be named before it is painted.
		if (field == WorldPlaceField.Name) return view.Place(at)?.Name ?? "";
		if (reading.Record.Type(view.Cell(at).Terrain) is not { } type) return Blank(field);
		return field switch
		{
			WorldPlaceField.Type => type,
			WorldPlaceField.Level => at.Z.ToString(CultureInfo.InvariantCulture),
			WorldPlaceField.Id => WorldPlaceId.Of(reading.Map.Object().DBRef, at.X, at.Y, at.Z),
			WorldPlaceField.Label => (await reading.Legend.TerrainAsync(type)).Label,
			WorldPlaceField.Char => (await reading.Legend.TerrainAsync(type)).Glyph,
			WorldPlaceField.Closed => (await reading.Legend.TerrainAsync(type)).Closed is null ? "0" : "1",
			WorldPlaceField.Reason => (await reading.Legend.TerrainAsync(type)).Closed ?? "",
			WorldPlaceField.Icon => view.Render(at, "icon") ?? (await reading.Legend.TerrainAsync(type)).Icon ?? "",
			WorldPlaceField.Tone => view.Render(at, "tone")?.ToLowerInvariant() ?? (await reading.Legend.TerrainAsync(type)).Tone ?? "",
			WorldPlaceField.Image => view.Render(at, "image") ?? "",
			WorldPlaceField.Walls => view.Walls(at),
			_ => !view.Hidden(at)
				&& await parser.ServiceProvider.GetRequiredService<WorldRooms>().StandingAsync(reading.Map.Object().DBRef, at) is { } room
					? $"#{room.Number}"
					: "",
		};
	}

	/// <summary>What is wrong with an argument 3 that names no levels: a range, or the place's own level.</summary>
	private static string LevelError(IMUSHCodeParser parser) => Arg(parser, 3).Contains(':') ? BadLevels : BadPlace;

	/// <summary>The separator at argument <paramref name="index"/>, kept as given; <c>|</c> when it is missing.</summary>
	private static MarkupText Separator(IMUSHCodeParser parser, int index) =>
		parser.CurrentState.ArgumentList.TryGetValue(index.ToString(), out var arg) ? arg.Message ?? MarkupText.Empty : MarkupText.Plain("|");

	/// <summary>
	/// worldcell(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;[, &lt;z&gt;[, &lt;field&gt;]]): one <see cref="WorldPlaceField"/> of the
	/// place (its <c>type</c> by default), or <c>data</c>, <c>permanent</c> (1 when the room standing there was placed
	/// there to stay) or <c>ways</c> (the ways out of it worldway() takes: on a graph map its own, by name).
	/// </summary>
	[SharpFunction(Name = "worldcell", MinArgs = 3, MaxArgs = 5, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "field"])]
	public static ValueTask<CallState> WorldCell(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (Position(parser) is not { } at) return new CallState(BadPlace);
			var name = Arg(parser, 4) is { Length: > 0 } given ? given : "type";
			var dbref = reading.Map.Object().DBRef;
			if (WorldPlaceFields.Parse(name) is { } field)
			{
				var view = View(reading, new WorldLevels(at.Z, at.Z), field, at.X, at.Y, at.X, at.Y);
				var value = await FieldAsync(parser, reading, view, at, field);
				return new CallState(field == WorldPlaceField.Closed && value.Length == 0 ? "0" : value);
			}
			var place = reading.Store.Place(dbref, at.X, at.Y, at.Z);
			// A hidden place reads as bare terrain: no name, data or room of its own.
			var hidden = !reading.Examine && WorldPlaceData.Hidden(WorldPlaceData.Parse(place?.Data));
			return name.ToLowerInvariant() switch
			{
				"data" => new CallState(hidden ? "" : WorldPlaceData.Visible(place?.Data, reading.Examine) ?? ""),
				"permanent" => new CallState(!hidden && reading.Record.Type(reading.Store.Cell(dbref, at.X, at.Y, at.Z).Terrain) is not null
					&& await parser.ServiceProvider.GetRequiredService<WorldRooms>().StandingAsync(dbref, at) is { } room
					&& reading.Store.Room(room) is { Permanent: true }),
				"ways" => new CallState(reading.Record.Space != MapSpaces.Graph
					? string.Join(" ", WorldWays.Directions(reading.Record.Space))
					: string.Join(" ", reading.Store.Links(dbref, at.X, at.Y, at.Z)
						.Where(link => WorldWays.Visible(reading.Store, dbref, reading.Examine, at, link))
						.Select(link => link.Way))),
				_ => new CallState(BadField),
			};
		});

	/// <summary>
	/// worldrow(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;, &lt;z&gt;, &lt;width&gt;[, &lt;field&gt;[, &lt;osep&gt;]]): one
	/// <see cref="WorldPlaceField"/> (<c>type</c> by default) of each of the <c>width</c> places (at most 100) from a place
	/// eastward, <c>osep</c> (<c>|</c> by default) between them. A place with nothing painted is an empty element (a space for <c>char</c>), so the
	/// first element is always the place asked for. Given <c>&lt;low&gt;:&lt;high&gt;</c> for z, each is the highest place painted on
	/// those levels.
	/// </summary>
	[SharpFunction(Name = "worldrow", MinArgs = 5, MaxArgs = 7, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "width", "field", "osep"])]
	public static ValueTask<CallState> WorldRow(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (WorldLevels.Parse(Arg(parser, 3)) is not { } levels) return new CallState(LevelError(parser));
			if (WorldPosition.Parse($"{Arg(parser, 1)},{Arg(parser, 2)},{levels.Low}") is not { } start) return new CallState(BadPlace);
			if (!int.TryParse(Arg(parser, 4), out var width) || width is < 1 or > MaxWidth) return new CallState(BadWidth);
			if (WorldPlaceFields.Parse(Arg(parser, 5) is { Length: > 0 } given ? given : "type") is not { } field) return new CallState(BadField);

			var view = View(reading, levels, field, start.X, start.Y, start.X + width - 1, start.Y);
			var values = new List<MarkupText>(width);
			for (var x = start.X; x < start.X + width; x++)
				values.Add(MarkupText.Plain(view.Top(x, start.Y) is { } at ? await FieldAsync(parser, reading, view, at, field) : Blank(field)));
			return new CallState(MarkupText.Join(Separator(parser, 6), values));
		});

	/// <summary>
	/// worldmap(&lt;map&gt;[, &lt;field&gt;]): a world map's <c>space</c> (the default: <c>square</c>, <c>hex</c>, <c>pointy-hex</c>
	/// or <c>graph</c>), <c>sides</c> (its places' sides, by letter), <c>ways</c> (the directions worldway() takes there; on a
	/// graph map, every way of every place, by name), <c>names</c> (on a graph map, each of those ways' full names,
	/// <c>|</c> between them), <c>levels</c> (the levels painted, lowest first) or <c>box</c> (the painted box as
	/// <c>left bottom right top</c>, empty before anything is painted).
	/// </summary>
	[SharpFunction(Name = "worldmap", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["map", "field"])]
	public static ValueTask<CallState> WorldMap(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, reading =>
		{
			var record = reading.Record;
			return ValueTask.FromResult((Arg(parser, 1) is { Length: > 0 } given ? given.ToLowerInvariant() : "space") switch
			{
				"space" => new CallState(record.Space),
				"sides" => new CallState(string.Join(" ", WorldGrid.Sides(record.Space).Select(WorldGrid.Letter))),
				"ways" => new CallState(record.Space == MapSpaces.Graph
					? string.Join(" ", Ways(reading).Select(way => way.Way))
					: string.Join(" ", WorldWays.Directions(record.Space))),
				"names" => new CallState(record.Space == MapSpaces.Graph ? string.Join("|", Ways(reading).Select(way => way.Names)) : ""),
				"levels" => new CallState(string.Join(" ", record.Levels)),
				"box" => new CallState(record.Painted ? $"{record.Left} {record.Bottom} {record.Right} {record.Top}" : ""),
				_ => new CallState(BadField),
			});
		});

	/// <summary>
	/// A graph map's ways the reader may learn of, one for each way name, in order: the names every way by that name goes
	/// by, the first way's first, so one exit by them walks any of those ways.
	/// </summary>
	private static IEnumerable<(string Way, string Names)> Ways(Reading reading)
	{
		var dbref = reading.Map.Object().DBRef;
		return reading.Store.AllLinks(dbref)
			.Where(entry => WorldWays.Visible(reading.Store, dbref, reading.Examine, entry.From, entry.Link))
			.GroupBy(entry => entry.Link.Way)
			.OrderBy(group => group.Key, StringComparer.Ordinal)
			.Select(group => (group.Key, string.Join(";", group
				.SelectMany(entry => entry.Link.NameList)
				.Distinct(StringComparer.OrdinalIgnoreCase))));
	}

	/// <summary>
	/// worldway(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;, &lt;z&gt;, &lt;direction&gt;[, &lt;field&gt;[, &lt;mover&gt;]]): the way out of a
	/// place toward one of its sides, or on a square map a diagonal: its <c>state</c> (the default: open, oneway, lock, closed, wall or none),
	/// <c>reason</c>, or <c>to</c>, the place it leads to. Given a mover, each lock on the way is evaluated for them, as an
	/// exit's lock is, with the map as the locked object: a lock they pass is open. Naming a mover other than yourself
	/// needs examine of the map.
	/// </summary>
	[SharpFunction(Name = "worldway", MinArgs = 5, MaxArgs = 7, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "direction", "field", "mover"])]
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
			var field = Arg(parser, 5) is { Length: > 0 } given ? given.ToLowerInvariant() : "state";
			if (field is not ("state" or "reason" or "to")) return new CallState(BadField);

			Func<string, ValueTask<bool>>? unlock = null;
			if (Arg(parser, 6) is { Length: > 0 } moverName)
			{
				var executor = await WorldMaps.ExecutorAsync(parser);
				var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
				if (await locate.Locate(parser, executor, executor, moverName, LocateFlags.All) is not AnySharpObject mover)
					return new CallState(ErrorMessages.Returns.NoMatch);
				if (mover.Object().DBRef.Number != executor.Object().DBRef.Number && !reading.Examine)
					return new CallState(ErrorMessages.Returns.PermissionDenied);
				unlock = Unlock(parser, reading.Map, mover);
			}

			var dbref = reading.Map.Object().DBRef;
			var way = direction is not null
				? await WorldWays.WayAsync(reading.Store, reading.Record, reading.Legend, dbref, reading.Examine, at, direction, unlock)
				: await WorldWays.LinkAsync(reading.Store, reading.Record, reading.Legend, dbref, reading.Examine, at, Arg(parser, 4), unlock);
			return field switch
			{
				"state" => new CallState(way.StateWord),
				"reason" => new CallState(way.Reason ?? ""),
				// A graph map's way that leads nowhere the reader may know of has no place to name.
				_ when graph && way.State == WorldWayState.None => new CallState(""),
				_ => new CallState(way.To.ToString()),
			};
		});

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
	/// worlddraw(&lt;map&gt;, &lt;x&gt;, &lt;y&gt;[, &lt;z&gt;[, &lt;radius&gt;[, &lt;mark&gt;[, &lt;field&gt;[, &lt;osep&gt;]]]]]): the
	/// places within &lt;radius&gt; (3 by default, at most 20) of a place, one character each and north up, a row a line. A
	/// place with nothing painted is a space; &lt;mark&gt;, when given, stands in the centre. A hex map draws each column two
	/// characters apart and each column half a row above the one to its west, so a place's row takes two lines. Given
	/// &lt;low&gt;:&lt;high&gt; for z, each place is the highest painted on those levels. Given a field, a line is a row of
	/// places on any map, as worldrow() gives one, a hex place out of the radius being an empty element.
	/// </summary>
	[SharpFunction(Name = "worlddraw", MinArgs = 3, MaxArgs = 8, Flags = FunctionFlags.Regular,
		ParameterNames = ["map", "x", "y", "z", "radius", "mark", "field", "osep"])]
	public static ValueTask<CallState> WorldDraw(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ReadAsync(parser, async reading =>
		{
			if (WorldLevels.Parse(Arg(parser, 3)) is not { } levels) return new CallState(LevelError(parser));
			if (WorldPosition.Parse($"{Arg(parser, 1)},{Arg(parser, 2)},{levels.Low}") is not { } at) return new CallState(BadPlace);
			var radius = 3;
			if (Arg(parser, 4) is { Length: > 0 } given && (!int.TryParse(given, out radius) || radius is < 0 or > MaxRadius))
				return new CallState(BadRadius);
			var mark = parser.CurrentState.ArgumentList.TryGet(5, out var markArg) ? markArg.Message?.ToPlainText() ?? "" : "";
			WorldPlaceField? field = null;
			if (Arg(parser, 6) is { Length: > 0 } name)
			{
				field = WorldPlaceFields.Parse(name);
				if (field is null) return new CallState(BadField);
			}

			var view = View(reading, levels, field, at.X - radius, at.Y - radius, at.X + radius, at.Y + radius);
			if (field is { } read) return new CallState(await RowsAsync(parser, reading, view, at, radius, mark, read));
			if (reading.Record.Space == MapSpaces.Hex) return new CallState(await HexDrawingAsync(reading, view, at, radius, mark));
			if (reading.Record.Space == MapSpaces.PointyHex) return new CallState(await PointyHexDrawingAsync(reading, view, at, radius, mark));
			var drawing = new StringBuilder();
			for (var y = at.Y + radius; y >= at.Y - radius; y--)
			{
				if (y != at.Y + radius) drawing.Append('\n');
				for (var x = at.X - radius; x <= at.X + radius; x++)
				{
					if (x == at.X && y == at.Y && mark.Length > 0)
					{
						drawing.Append(mark);
						continue;
					}
					drawing.Append(await GlyphAsync(reading, view, x, y));
				}
			}
			return new CallState(drawing.ToString());
		});

	/// <summary>
	/// One field of each place in the square of side 2·radius + 1 around <paramref name="at"/>, a line a row, north first.
	/// On a hex map a place more than <paramref name="radius"/> steps away is empty, so an element's position always names
	/// its place.
	/// </summary>
	private static async ValueTask<MarkupText> RowsAsync(IMUSHCodeParser parser, Reading reading, WorldView view, WorldPosition at,
		int radius, string mark, WorldPlaceField field)
	{
		var separator = Separator(parser, 7);
		var hex = reading.Record.Space is MapSpaces.Hex or MapSpaces.PointyHex;
		var rows = new List<MarkupText>(2 * radius + 1);
		for (var dy = radius; dy >= -radius; dy--)
		{
			var row = new List<MarkupText>(2 * radius + 1);
			for (var dx = -radius; dx <= radius; dx++)
			{
				row.Add(MarkupText.Plain((dx, dy) switch
				{
					(0, 0) when mark.Length > 0 => mark,
					_ when hex && Math.Abs(dx + dy) > radius => Blank(field),
					_ when view.Top(at.X + dx, at.Y + dy) is { } place => await FieldAsync(parser, reading, view, place, field),
					_ => Blank(field),
				}));
			}
			rows.Add(MarkupText.Join(separator, row));
		}
		return MarkupText.Join(MarkupText.Plain("\n"), rows);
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
	/// worldplace(&lt;room&gt;[, &lt;field&gt;]): where a room stands: <c>coords</c> (the default, as <c>x,y,z</c>),
	/// <c>x</c>, <c>y</c>, <c>z</c>, <c>map</c>, <c>id</c> or <c>permanent</c> (1 when it was placed there to stay). Empty
	/// for a room on no world map. Needs to examine the room, or be in it.
	/// </summary>
	[SharpFunction(Name = "worldplace", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular,
		ParameterNames = ["room", "field"])]
	public static async ValueTask<CallState> WorldPlace(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await WorldMaps.ExecutorAsync(parser);
		var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
		return await locate.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, Arg(parser, 0), LocateFlags.All,
			async room =>
			{
				if (!room.IsRoom) return new CallState(NotARoom);
				var field = Arg(parser, 1) is { Length: > 0 } given ? given.ToLowerInvariant() : "coords";
				if (field is not ("coords" or "x" or "y" or "z" or "map" or "id" or "permanent")) return new CallState(BadField);
				var dbref = room.Object().DBRef;
				var inside = (await executor.Where()).Object().DBRef.Number == dbref.Number;
				if (!inside && !await parser.ServiceProvider.GetRequiredService<IPermissionService>().CanExamine(executor, room))
					return new CallState(ErrorMessages.Returns.PermissionDenied);
				if (parser.ServiceProvider.GetRequiredService<WorldStore>().Room(dbref) is not { } stands) return new CallState("");
				var map = new DBRef((int)stands.Map, stands.MapCreated);
				var at = new WorldPosition(stands.X, stands.Y, stands.Z);
				return field switch
				{
					"x" => new CallState(at.X.ToString()),
					"y" => new CallState(at.Y.ToString()),
					"z" => new CallState(at.Z.ToString()),
					"map" => new CallState(new DBRef(map.Number).ToString()),
					"id" => new CallState(WorldPlaceId.Of(map, at.X, at.Y, at.Z)),
					"permanent" => new CallState(stands.Permanent),
					_ => new CallState(at.ToString()),
				};
			});
	}
}
