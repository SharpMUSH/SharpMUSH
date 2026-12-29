using SharpMUSH.Library.Maps;
using System.Text;
using System.Text.RegularExpressions;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Common;
using SharpMUSH.Plugins.World.Storage;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Plugins.World.Commands;

/// <summary>
/// <c>@world[/&lt;switch&gt;] &lt;map&gt;[/&lt;reality&gt;][/&lt;x&gt;,&lt;y&gt;[,&lt;z&gt;][:&lt;x2&gt;,&lt;y2&gt;][/&lt;side&gt;]][=&lt;value&gt;]</c>: makes an object a stored
/// map and paints, walls, names and fills in its places, and places rooms on them. A graph map's places have no sides:
/// <c>/link</c> makes named ways between them, which <c>/wall</c> and <c>/lock</c> take in place of a side. Every change needs control of the
/// map; reading it, examine. A locked side opens for whoever passes its key, as an exit's <c>@lock</c> does.
/// With a reality, a change is for that reality alone, and what it does not set stays as it ordinarily is.
/// The left side is evaluated, and the right side too except for <c>/data</c>, whose JSON is taken as typed.
/// </summary>
public static partial class WorldCommand
{
	/// <summary>The most boxes of explored places shared at once.</summary>
	private const int MaxShared = 100_000;

	/// <summary>The most characters a terrain type has.</summary>
	public const int MaxTypeLength = 32;

	[GeneratedRegex("^[a-z0-9_-]+$")]
	private static partial Regex TypePattern();

	private static bool IsType(string text) => text.Length <= MaxTypeLength && TypePattern().IsMatch(text);

	[SharpCommand(Name = "@WORLD", Switches = ["CREATE", "PAINT", "HEIGHT", "TILE", "GROUND", "DECOR", "WALL", "LOCK", "SIGHT", "MAKE", "DUNGEON", "LINK", "MOVE", "PLACE", "DATA", "MERGE", "CLEAR", "ROOM", "SWEEP", "ROWS", "REVEAL", "FORGET", "SHARE"],
		Behavior = CB.Default | CB.EqSplit | CB.NoParse, MinArgs = 0, MaxArgs = 2, ParameterNames = ["target", "value"])]
	public static async ValueTask<Option<CallState>> World(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var notify = parser.ServiceProvider.GetRequiredService<INotifyService>();
		var executor = await WorldMaps.ExecutorAsync(parser);
		var switches = parser.CurrentState.Switches.ToArray();
		var args = parser.CurrentState.ArgumentList;
		var left = args.TryGetValue("0", out var a0) ? (await a0.ParsedMessage())?.ToPlainText().Trim() ?? "" : "";
		var hasValue = args.TryGetValue("1", out var a1);
		var raw = hasValue ? a1!.Message?.ToPlainText() ?? "" : null;
		var value = hasValue && !switches.Contains("DATA") ? (await a1!.ParsedMessage())?.ToPlainText() ?? "" : raw;

		async ValueTask<Option<CallState>> Say(string text, string result)
		{
			await notify.Notify(executor, text);
			return new CallState(result);
		}

		if (switches.Contains("SWEEP"))
		{
			if (!await executor.IsWizard())
				return await notify.PermissionDeniedNeeds(executor, PortalPermission.GameWizard);
			var (returned, destroyed) = await parser.ServiceProvider.GetRequiredService<WorldRooms>().SweepAsync(parser, TimeSpan.Zero);
			return await Say($"Took back {Rooms(returned)}, and destroyed {destroyed} spare{(destroyed == 1 ? "" : "s")}.", returned.ToString());
		}

		// <map>[/<reality>][/<place>[/<side or way>]]: a place has a comma, and a reality's layer never does.
		var parts = left.Split('/', 3, StringSplitOptions.TrimEntries);
		var layer = parts.Length > 1 && parts[1].Length > 0 && !parts[1].Contains(',') ? parts[1] : null;
		if (layer is not null) parts = [parts[0], .. parts.Length > 2 ? parts[2].Split('/', 2, StringSplitOptions.TrimEntries) : []];
		if (parts[0].Length == 0) return await Say("World what?", ErrorMessages.Returns.NoMatch);
		if (await WorldMaps.LocateAsync(parser, executor, parts[0]) is not { } map)
		{
			// A map is usually a room no one stands in, so it is out of reach by name.
			if (!parts[0].StartsWith('#')) await notify.Notify(executor, "Name a map you are not near by its dbref, such as #40.");
			return new CallState(ErrorMessages.Returns.NoMatch);
		}

		var permissions = parser.ServiceProvider.GetRequiredService<IPermissionService>();
		var reading = switches.Length == 0;
		if (reading && !await permissions.CanExamine(executor, map))
			return await notify.PermissionDenied(executor, PermissionRefusal.Examine(map));
		if (!reading && !await permissions.Controls(executor, map))
			return await notify.PermissionDeniedNotControlled(executor, map);

		var store = parser.ServiceProvider.GetRequiredService<WorldStore>();
		var attributes = parser.ServiceProvider.GetRequiredService<IAttributeService>();
		var dbref = map.Object().DBRef;
		var name = map.Object().Name;

		if (switches.Contains("CREATE")) return await CreateAsync();
		var realities = parser.ServiceProvider.GetRequiredService<IRealityLayers>();
		var reality = layer is not null && await realities.LayerAsync(layer) is string known ? known : null;
		if (layer is not null && reality is null)
			return await Say($"There is no reality named {layer}: @reality/list names them. A place is <x>,<y> or <x>,<y>,<z>.", "#-1 NO SUCH REALITY");
		var land = new WorldLand(dbref, reality);
		// What a line says of a place: which reality it is for, when it is for one.
		var only = reality is null ? "" : $" in {reality}";
		if (store.Map(land) is not { } record) return await Say($"{name} is not a world map.", "#-1 NOT A WORLD MAP");

		if (switches.Contains("PAINT") && MapDetail.Kinds.Where(each => switches.Contains(each.ToUpperInvariant())).ToList() is { Count: > 0 } kinds)
			return kinds.Count == 1 ? await PaintDetailAsync(kinds[0]) : await Say("Paint one kind of detail at a time: /height, /tile, /ground or /decor.", "#-1 BAD SWITCH");
		if (switches.Contains("PAINT")) return switches.Contains("ROWS") ? await PaintRowsAsync() : await PaintAsync();
		if (switches.Contains("REVEAL")) return await ExploredAsync(IdSetChange.Add);
		if (switches.Contains("FORGET")) return await ExploredAsync(IdSetChange.Remove);
		if (switches.Contains("SHARE")) return await ShareAsync();
		if (switches.Contains("MAKE")) return switches.Contains("DUNGEON") ? await DungeonAsync() : await Say("Make what? @world/make/dungeon makes a dungeon.", "#-1 BAD SWITCH");
		if (switches.Contains("DUNGEON")) return await Say("Use @world/make/dungeon to make a dungeon.", "#-1 BAD SWITCH");
		if (parts.Length < 2)
		{
			return reading
				? await Say(await DescribeAsync(record), "")
				: await Say("Which place? Give it as <map>/<x>,<y>[,<z>].", "#-1 NO PLACE");
		}
		var graph = record.Space == MapSpaces.Graph;
		if (switches.Contains("MOVE")) return await MoveAsync();
		// A side may be set for a box of places at once: the wall of a whole row.
		if (!graph && parts[1].Contains(':') && (switches.Contains("WALL") || switches.Contains("LOCK") || switches.Contains("SIGHT")))
			return await BoxAsync() switch
			{
				WorldBox { Count: > WorldStore.MaxSides } many =>
					await Say($"That is {many.Count} places, more than {WorldStore.MaxSides} at once; set their sides in parts.", "#-1 TOO MANY PLACES"),
				WorldBox box when switches.Contains("WALL") => await WallAsync(box),
				WorldBox box when switches.Contains("LOCK") => await LockAsync(box),
				WorldBox box => await SightAsync(box),
				null => new CallState("#-1 BAD PLACE"),
			};
		if (WorldPosition.Parse(parts[1]) is not { } at)
			return await Say($"{parts[1]} is not a place: give it as <x>,<y> or <x>,<y>,<z>.", "#-1 BAD PLACE");

		if (switches.Contains("LINK")) return graph ? await LinkAsync(at) : await Say("Only a graph map's places are linked; give a side to /wall instead.", "#-1 NOT A GRAPH MAP");
		if (switches.Contains("WALL")) return graph ? await WallWayAsync(at) : await WallAsync(at);
		if (switches.Contains("LOCK")) return graph ? await LockWayAsync(at) : await LockAsync(at);
		if (switches.Contains("SIGHT")) return graph ? await Say("A graph map has no sides to see through.", "#-1 NO SIDE") : await SightAsync(at);
		if (switches.Contains("PLACE")) return await NameAsync(at);
		if (switches.Contains("DATA")) return await DataAsync(at);
		if (switches.Contains("ROOM")) return reality is null ? await RoomAsync(at) : await Say("A room stands on a place in every reality; leave the reality out.", "#-1 BAD SWITCH");
		return reading ? await Say(await DescribePlaceAsync(at), "") : await Say("Use /data with /merge or /clear.", "#-1 BAD SWITCH");

		async ValueTask<Option<CallState>> CreateAsync()
		{
			var space = string.IsNullOrWhiteSpace(value) ? MapSpaces.Square : value.Trim().ToLowerInvariant();
			if (space is not (MapSpaces.Square or MapSpaces.Hex or MapSpaces.PointyHex or MapSpaces.Graph))
				return await Say($"{space} maps are not stored; a world map is square, hex, pointy-hex or graph.", "#-1 BAD SPACE");
			if (!await store.CreateAsync(dbref, space)) return await Say($"{name} is already a world map.", "#-1 ALREADY A WORLD MAP");

			// The World map lists an object that names its kind; a stored map is drawn on a grid.
			if (await attributes.GetAttributeAsync(map, map, WorldLegend.KindAttribute, IAttributeService.AttributeMode.Read, parent: false)
				is not SharpAttribute[] { Length: > 0 })
			{
				await attributes.SetAttributeAsync(executor, map, WorldLegend.KindAttribute, MarkupText.Plain(MapKinds.Coordinates));
			}
			return await Say($"{name} is now a world map.", dbref.ToString());
		}

		// The places parts[1] names, <x>,<y>[,<z>][:<x2>,<y2>]; null once told that it names none.
		async ValueTask<WorldBox?> BoxAsync()
		{
			var range = parts[1].Split(':', 2, StringSplitOptions.TrimEntries);
			if (WorldPosition.Parse(range[0]) is not { } from)
			{
				await notify.Notify(executor, "Which places? Give them as <map>/<x>,<y>[,<z>][:<x2>,<y2>].");
				return null;
			}
			if (range.Length < 2) return from;
			if (range[1].Count(letter => letter == ',') == 1 && WorldPosition.Parse($"{range[1]},{from.Z}") is { } corner) return new WorldBox(from, corner);
			await notify.Notify(executor, $"{range[1]} is not a corner: give it as <x2>,<y2>.");
			return null;
		}

		// "The north side of 3,4,0 is", or for a box of places "The north sides of 7 places are".
		string SideOf(WorldBox box, WorldSide side, bool capital = true) =>
			$"{(capital ? "The" : "the")} {WorldGrid.Word(side)} {(box.Count == 1 ? $"side of {box.From}" : $"sides of {box.Count} places")}{only}";
		static string Are(WorldBox box) => box.Count == 1 ? "is" : "are";
		static string Ordinarily(WorldBox box) => box.Count == 1 ? "is as it ordinarily is" : "are as they ordinarily are";

		async ValueTask<Option<CallState>> PaintAsync()
		{
			if (parts.Length < 2) return await Say("Which places? Give them as <map>/<x>,<y>[,<z>][:<x2>,<y2>].", "#-1 NO PLACE");
			if (await BoxAsync() is not { } box) return new CallState("#-1 BAD PLACE");
			if (box.Count > WorldStore.MaxPaint)
				return await Say($"That is {box.Count} places, more than {WorldStore.MaxPaint} at once; paint it in parts.", "#-1 TOO MANY PLACES");
			var (from, to) = box;

			var type = string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();
			if (type is not null && !IsType(type))
				return await Say($"A terrain type is letters, digits, _ and -, at most {MaxTypeLength} of them.", "#-1 BAD TYPE");

			if (await store.PaintAsync(land, from.Z, from.X, from.Y, to.X, to.Y, type) is not { } painted)
				return await Say($"{name} has as many terrain types as it can hold.", "#-1 TOO MANY TYPES");
			return await Say((type, reality) switch
			{
				(null, null) => $"Erased {Places(painted)}.",
				(null, _) => $"Erased {Places(painted)}{only}. The ordinary land shows there again.",
				_ => await NotedAsync($"Painted {Places(painted)} as {type}{only}."),
			}, painted.ToString());
		}

		// Paints many places in one step. The first row starts at the given place, and each further row is one place south.
		async ValueTask<Option<CallState>> PaintRowsAsync()
		{
			if (parts.Length < 2 || WorldPosition.Parse(parts[1]) is not { } from)
				return await Say("Give the place where the first row starts: @world/paint/rows <map>/<x>,<y>[,<z>]=<rows>", "#-1 NO PLACE");
			var given = LandRows.Read(value ?? "", WorldStore.MaxPaint, IsType);
			return given is LandRows rows
				? await PaintEachAsync(from.Z, [.. rows.Places.Select(place => (from.X + place.Right, from.Y - place.Down, place.Type))])
				: await Say(given is Error<string> error ? error.Value : "", "#-1 BAD ROWS");
		}

		async ValueTask<Option<CallState>> PaintEachAsync(int level, IReadOnlyList<(int X, int Y, string? Type)> places)
		{
			if (places.Any(place => !WorldGrid.InReach(place.X, place.Y, level))) return await Say("Some of these places are too far out. Start the rows closer to 0,0.", "#-1 BAD PLACE");
			return await store.PaintAsync(land, level, places) is { } painted
				? await Say(await NotedAsync($"Painted {Places(painted)}{only}."), painted.ToString())
				: await Say($"{name} has as many terrain types as it can hold.", "#-1 TOO MANY TYPES");
		}

		// Makes a dungeon on the squares from parts[1], its southwest corner, in place of what is there.
		async ValueTask<Option<CallState>> DungeonAsync()
		{
			if (record.Space != MapSpaces.Square) return await Say("A dungeon needs a map of squares.", "#-1 NOT A SQUARE MAP");
			if (parts.Length < 2 && record.Painted)
				return await Say($"{name} is painted already. Say where the southwest corner of the dungeon goes: @world/make/dungeon <map>/<x>,<y>[,<z>]=<settings>", "#-1 NO PLACE");
			if (parts.Length > 2 || (parts.Length < 2 ? new WorldPosition(0, 0, 0) : WorldPosition.Parse(parts[1])) is not { } from)
				return await Say($"{string.Join('/', parts.Skip(1))} is not a place: give it as <x>,<y> or <x>,<y>,<z>.", "#-1 BAD PLACE");
			var read = DungeonRecipe.Read(value ?? "", Random.Shared.Next(1, 100_000));
			if (read is not DungeonRecipe recipe) return await Say(read is Error<string> error ? error.Value : "", "#-1 BAD SETTINGS");
			var to = new WorldPosition(from.X + recipe.Width - 1, from.Y + recipe.Height - 1, from.Z);
			if (!WorldGrid.InReach(from.X, from.Y, from.Z) || !WorldGrid.InReach(to.X, to.Y, to.Z)) return await Say("That is too far out. Start closer to 0,0.", "#-1 BAD PLACE");
			var types = new DungeonTypes(recipe, null);
			if (!types.HasFloor) return await Say("A dungeon needs a terrain type for its floor.", "#-1 BAD SETTINGS");
			var made = DungeonMaker.Make(recipe, types, from.X, from.Y);
			var sides = made.Sides.Select(side => new WorldBuiltSide(new(side.X, side.Y, from.Z), side.Side == "n" ? WorldSide.North : WorldSide.East,
				side.Kind == DungeonSideKind.Door ? WorldEdge.Lock : WorldEdge.Wall, side.Kind == DungeonSideKind.Door ? WorldGround.AnyoneKey : null, side.Kind == DungeonSideKind.Secret)).ToList();
			if (!await store.BuildAsync(land, new WorldBox(from, to), made.Places, sides)) return await Say($"{name} has as many terrain types as it can hold.", "#-1 TOO MANY TYPES");
			var (doors, secrets) = (made.Count(DungeonSideKind.Door), made.Count(DungeonSideKind.Secret));
			return await Say(await NotedAsync($"Made a {recipe.Kind} from {from} to {to}{only}: {Many(made.Rooms, "room")}, {Many(doors, "door")} and {Many(secrets, "secret door")}. The way in is at {made.Entrance.X},{made.Entrance.Y},{from.Z}. Seed {recipe.Seed} makes the same one again."),
				$"{made.Entrance.X},{made.Entrance.Y},{from.Z}");

			static string Many(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";
		}

		// Paints heights, pictures, grounds or decoration, on a box of places or in rows.
		async ValueTask<Option<CallState>> PaintDetailAsync(string kind)
		{
			List<(int X, int Y, string? Value)> places;
			int level;
			if (switches.Contains("ROWS"))
			{
				if (parts.Length < 2 || WorldPosition.Parse(parts[1]) is not { } start)
					return await Say($"Give the place where the first row starts: @world/paint/{kind}/rows <map>/<x>,<y>[,<z>]=<rows>", "#-1 NO PLACE");
				var given = LandRows.Read(value ?? "", WorldStore.MaxPaint, text => MapDetail.Read(kind, text));
				if (given is not LandRows rows) return await Say(given is Error<string> error ? error.Value : "", "#-1 BAD ROWS");
				(level, places) = (start.Z, [.. rows.Places.Select(place => (start.X + place.Right, start.Y - place.Down, place.Type))]);
				if (places.Any(place => !WorldGrid.InReach(place.X, place.Y, level))) return await Say("Some of these places are too far out. Start the rows closer to 0,0.", "#-1 BAD PLACE");
			}
			else
			{
				if (parts.Length < 2) return await Say("Which places? Give them as <map>/<x>,<y>[,<z>][:<x2>,<y2>].", "#-1 NO PLACE");
				if (await BoxAsync() is not { } box) return new CallState("#-1 BAD PLACE");
				if (box.Count > WorldStore.MaxPaint)
					return await Say($"That is {box.Count} places, more than {WorldStore.MaxPaint} at once; paint it in parts.", "#-1 TOO MANY PLACES");
				string? painted = null;
				if (!string.IsNullOrWhiteSpace(value))
				{
					var read = MapDetail.Read(kind, value);
					if (read is not string text) return await Say(read is Error<string> error ? error.Value : "", $"#-1 BAD {kind.ToUpperInvariant()}");
					painted = text;
				}
				(level, places) = (box.From.Z, [.. box.Places.Select(place => (place.X, place.Y, painted))]);
			}

			if (await store.PaintDetailAsync(land, level, kind, places) is not { } count)
				return await Say($"{name} has as many different values of {kind} as it can hold.", "#-1 TOO MANY VALUES");
			var word = DetailWord(kind);
			return await Say(places.All(place => place.Value is null)
				? $"Removed the {word} setting of {Places(count)}{only}.{(reality is null ? "" : " The ordinary setting applies there again.")}"
				: await NotedAsync($"Set the {word} of {Places(count)}{only}."), count.ToString());
		}

		async ValueTask<Option<CallState>> WallAsync(WorldBox places)
		{
			if (parts.Length < 3 || WorldGrid.ParseSide(parts[2], record.Space) is not { } side)
				return await NoSideAsync();
			var setting = (value ?? "").Split(',', 2, StringSplitOptions.TrimEntries);
			WorldEdge? edge = setting[0].ToLowerInvariant() switch
			{
				"" or "open" => WorldEdge.Open,
				"wall" or MapWallKinds.Secret => WorldEdge.Wall,
				"oneway" => WorldEdge.OneWayOut,
				"lock" or MapWallKinds.Door => WorldEdge.Lock,
				_ => null,
			};
			if (edge is not { } set) return await Say("A side is open, wall, door, secret, oneway or lock.", "#-1 BAD EDGE");
			if (reality is not null && setting[0].Length == 0)
			{
				await store.SetEdgeAsync(land, places, side, null, null);
				return await Say($"{SideOf(places, side)} {Ordinarily(places)}.", "");
			}
			var reason = setting.Length > 1 && setting[1].Length > 0 ? setting[1] : null;
			var secret = setting[0].Equals(MapWallKinds.Secret, StringComparison.OrdinalIgnoreCase);
			var door = setting[0].Equals(MapWallKinds.Door, StringComparison.OrdinalIgnoreCase);
			await store.SetEdgeAsync(land, places, side, set, reason, secret);
			if (door) await store.SetLockAsync(land, places, side, WorldGround.AnyoneKey);
			var what = set switch
			{
				WorldEdge.Lock when door => places.Count == 1 ? "a door" : "doors",
				WorldEdge.Wall when secret => places.Count == 1 ? "a secret door" : "secret doors",
				WorldEdge.Open => "open",
				WorldEdge.Wall => places.Count == 1 ? "a wall" : "walls",
				WorldEdge.OneWayOut => "one way, out",
				_ => "locked",
			};
			return await Say(await NotedAsync($"{SideOf(places, side)} {Are(places)} now {what}."), "");
		}

		async ValueTask<Option<CallState>> SightAsync(WorldBox places)
		{
			if (parts.Length < 3 || WorldGrid.ParseSide(parts[2], record.Space) is not { } side) return await NoSideAsync();
			if (side is WorldSide.Up or WorldSide.Down) return await Say("People only see places on their own level, so up and down have no view to set.", "#-1 NO SIDE");
			var given = (value ?? "").Trim().ToLowerInvariant();
			if (given is not ("" or MapSight.Clear or MapSight.Blocked))
				return await Say("Give clear or blocked after =, or nothing there to use the map's own setting.", "#-1 BAD SIGHT");
			await store.SetSightAsync(land, places, side, given.Length > 0 ? given : null);
			var where = SideOf(places, side, capital: false);
			return await Say(given switch
			{
				MapSight.Clear => await NotedAsync($"People can now see through {where}."),
				MapSight.Blocked => await NotedAsync($"People can no longer see through {where}."),
				_ when reality is null => $"The map's own setting now decides whether people can see through {where}.",
				_ => $"Removed the view setting of {where}. The setting for every reality applies there.",
			}, "");
		}

		// The realities whose marks the command changes: the one named, or every reality the map is in.
		async ValueTask<IReadOnlyList<WorldLand>> ExploredLandsAsync()
		{
			if (reality is not null || !await parser.ServiceProvider.GetRequiredService<IRealityPolicy>().IsEnabledAsync()) return [land];
			return [.. (await realities.TransmittedAsync(dbref)).Select(each => new WorldLand(dbref, each))];
		}

		// The characters in a list separated by commas; null after an error when a name matches no character.
		async ValueTask<IReadOnlyList<AnySharpObject>?> CharactersAsync(string names)
		{
			var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
			var found = new List<AnySharpObject>();
			foreach (var each in names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
			{
				if (await locate.LocatePlayerAndNotifyIfInvalidWithCallState(parser, executor, executor, each) is not AnySharpObject character) return null;
				if (found.All(already => already.Object().DBRef != character.Object().DBRef)) found.Add(character);
			}
			return found;
		}

		// Added to the answer when the map shows everyone the whole map, so the marks have no effect yet.
		async ValueTask<string> ExploringAsync(string said)
		{
			var explored = parser.ServiceProvider.GetRequiredService<WorldExplored>();
			foreach (var each in await ExploredLandsAsync())
				if (await explored.RadiusAsync(map, each.Reality) is not null) return said;
			return $"{said} {name} still shows everyone every place. To show characters only the places they have seen, set {MapSight.ExploreAttribute} on it to the number of places a character can see in each direction, from 1 to {MapSight.MostExplore}.";
		}

		static string Named(IReadOnlyList<AnySharpObject> characters) => string.Join(", ", characters.Select(character => character.Object().Name));

		async ValueTask<Option<CallState>> ExploredAsync(IdSetChange change)
		{
			WorldBox? box = null;
			if (parts.Length > 1 && (box = await BoxAsync()) is null) return new CallState("#-1 BAD PLACE");
			if (await CharactersAsync(value ?? "") is not { } characters) return new CallState(ErrorMessages.Returns.NoMatch);
			if (!string.IsNullOrWhiteSpace(value) && characters.Count == 0) return await Say("Which characters?", ErrorMessages.Returns.NoMatch);

			var explored = parser.ServiceProvider.GetRequiredService<WorldExplored>();
			// With no character named, the marks go on the map itself and count for everyone.
			IReadOnlyList<DBRef> holders = characters.Count == 0 ? [dbref] : [.. characters.Select(character => character.Object().DBRef)];
			var changed = 0L;
			foreach (var each in await ExploredLandsAsync())
			{
				if (Chosen(each) is not { } places) continue;
				foreach (var holder in holders)
				{
					switch (await explored.ChangeAsync(holder, each, places, change))
					{
						case Error<string> error: return await TooMuchAsync(error.Value);
						case IdSetChanged done: changed += done.Added + done.Removed; break;
					}
				}
			}
			var where = box switch
			{
				null => $"all of {name}{only}",
				{ Count: 1 } one => $"{one.From} on {name}{only}",
				{ } several => $"{several.Count} places on {name}{only}",
			};
			return await Say((change, characters.Count) switch
			{
				(IdSetChange.Add, 0) => await ExploringAsync($"Marked {where} as seen by everyone."),
				(IdSetChange.Add, _) => await ExploringAsync($"Marked {where} as seen by {Named(characters)}."),
				(_, 0) => $"Stopped showing {where} to everyone. Characters still see the places they have seen themselves.",
				_ => $"Marked {where} as not seen by {Named(characters)}.",
			}, changed.ToString());

			// Without places, reveal marks every painted place, and forget removes every mark.
			IdSelection? Chosen(WorldLand each) => (box, change, store.Map(each)) switch
			{
				({ } within, _, _) => IdSelection.Of(Of(within)),
				(_, IdSetChange.Remove, _) => IdSelection.All,
				(_, _, { Painted: true } painted) => IdSelection.Of([.. painted.Levels.Select(level =>
					new IdBox(new(painted.Left, painted.Right), new(painted.Bottom, painted.Top), new(level, level)))]),
				_ => null,
			};
		}

		static IdBox Of(WorldBox box) => new(new(Math.Min(box.From.X, box.To.X), Math.Max(box.From.X, box.To.X)),
			new(Math.Min(box.From.Y, box.To.Y), Math.Max(box.From.Y, box.To.Y)), new(box.From.Z, box.From.Z));

		async ValueTask<Option<CallState>> TooMuchAsync(string error) => error == IIdSetStore.TooManyIds
			? await Say("That is too many places at once. Give a part of the map as <map>/<x>,<y>[,<z>]:<x2>,<y2>.", "#-1 TOO MANY PLACES")
			: await Say(error, error);

		async ValueTask<Option<CallState>> ShareAsync()
		{
			WorldBox? box = null;
			if (parts.Length > 1 && (box = await BoxAsync()) is null) return new CallState("#-1 BAD PLACE");
			if (await CharactersAsync(value ?? "") is not { } characters) return new CallState(ErrorMessages.Returns.NoMatch);
			if (characters is not [var from, _, ..])
				return await Say("Name the character to copy from, then those to copy to: <from>,<to>[,<to> ...].", ErrorMessages.Returns.NoMatch);

			IReadOnlyList<AnySharpObject> others = [.. characters.Skip(1)];
			var explored = parser.ServiceProvider.GetRequiredService<WorldExplored>();
			var shared = 0L;
			foreach (var each in await ExploredLandsAsync())
			{
				var marks = await explored.MarksAsync(from.Object().DBRef, each, box is { } within ? IdSelection.Of(Of(within)) : IdSelection.All, MaxShared);
				if (marks.Truncated) return await TooMuchAsync(IIdSetStore.TooManyIds);
				if (marks.Boxes.Count == 0) continue;
				foreach (var other in others)
				{
					switch (await explored.ChangeAsync(other.Object().DBRef, each, IdSelection.Of(marks.Boxes), IdSetChange.Add))
					{
						case Error<string> error: return await TooMuchAsync(error.Value);
						case IdSetChanged done: shared += done.Added; break;
					}
				}
			}
			return await Say(await ExploringAsync($"Marked the places {from.Object().Name} has seen on {name}{only} as seen by {Named(others)}."), shared.ToString());
		}

		async ValueTask<Option<CallState>> LinkAsync(WorldPosition place)
		{
			if (parts.Length > 2)
			{
				if (!string.IsNullOrWhiteSpace(value))
					return await Say("Give the way to remove as <map>/<x>,<y>[,<z>]/<way>, with nothing after =.", "#-1 BAD WAY");
				var removed = Shown(place);
				return await store.UnlinkAsync(land, place.X, place.Y, place.Z, parts[2]) switch
				{
					WorldUnlinking.Removed => await Say($"Removed the way {removed} out of {place}{only}.", ""),
					WorldUnlinking.Ordinary => await Say($"The way {removed} out of {place} is an ordinary one: give it a wall{only} to close it there.", "#-1 NO WAY"),
					WorldUnlinking.TooMany => await Say(
						$"Without {removed}, the ordinary ways it hides would give {place} more than {WorldLinks.MaxWays} ways out{only}. Remove another first.", "#-1 TOO MANY WAYS"),
					_ => await NoWayAsync(place, parts[2]),
				};
			}

			// <x>,<y>[,<z>],<names>[,<back names>]: a third number is the level.
			var fields = (value ?? "").Split(',', StringSplitOptions.TrimEntries);
			var levelGiven = fields.Length > 2 && int.TryParse(fields[2], System.Globalization.NumberStyles.AllowLeadingSign,
				System.Globalization.CultureInfo.InvariantCulture, out _);
			var count = levelGiven ? 3 : 2;
			if (fields.Length < count + 1 || WorldPosition.Parse(string.Join(",", fields.Take(count))) is not { } to)
				return await Say("Link it as <map>/<x>,<y>[,<z>]=<x>,<y>[,<z>],<name>[;<alias>...][,<name back>[;<alias>...]].", "#-1 BAD WAY");
			if (fields.Length > count + 2 || WorldLinks.Normalize(fields[count]) is not { } names
				|| (fields.Length == count + 2 && WorldLinks.Normalize(fields[count + 1]) is null))
				return await Say($"A way's names are separated by ;, each at most {WorldLinks.MaxNameLength} characters with no , = / or |.", "#-1 BAD NAME");
			var back = fields.Length == count + 2 ? WorldLinks.Normalize(fields[count + 1]) : null;
			switch (await store.LinkAsync(land, (place.X, place.Y, place.Z), (to.X, to.Y, to.Z), names, back))
			{
				case WorldLinking.TooMany:
					return await Say($"A place has at most {WorldLinks.MaxWays} ways out.", "#-1 TOO MANY WAYS");
				case WorldLinking.NameTaken:
					return await Say("Another way out of that place already goes by one of those names.", "#-1 NAME TAKEN");
			}
			var shown = WorldLinks.Split(names)[0];
			return await Say(await NotedAsync(back is null
				? $"{shown} leads from {place} to {to}{only}."
				: $"{shown} leads from {place} to {to}, and {WorldLinks.Split(back)[0]} from {to} back{only}."), "");
		}

		// Moves the places parts[1] lists, spaces between them: the first to where the value says, the others by the same step.
		async ValueTask<Option<CallState>> MoveAsync()
		{
			if (!graph) return await Say("Only a graph map's places move; elsewhere, paint the new places and erase the old.", "#-1 NOT A GRAPH MAP");
			if (reality is not null) return await Say("A place moves in every reality at once; leave the reality out.", "#-1 BAD SWITCH");
			var places = new List<WorldPosition>();
			foreach (var given in parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
			{
				if (WorldPosition.Parse(given) is not { } place) return await Say($"{given} is not a place: give it as <x>,<y> or <x>,<y>,<z>.", "#-1 BAD PLACE");
				places.Add(place);
			}
			if (places.Distinct().Count() > WorldStore.MaxMoved)
				return await Say($"That is more than {WorldStore.MaxMoved} places at once; move them in parts.", "#-1 TOO MANY PLACES");
			if (places.Count == 0 || parts.Length > 2 || WorldPosition.Parse((value ?? "").Trim()) is not { } to)
				return await Say("Move places as <map>/<x>,<y>[,<z>][ <x>,<y>[,<z>] ...]=<x>,<y>[,<z>], where the first of them goes.", "#-1 BAD PLACE");

			var first = places[0];
			var moved = await store.MoveAsync(dbref, places, (to.X - first.X, to.Y - first.Y, to.Z - first.Z));
			if (moved.Result != WorldMoving.Moved)
			{
				return moved.Result switch
				{
					WorldMoving.Nothing => await Say($"There is no place at {moved.At}.", "#-1 NOTHING THERE"),
					WorldMoving.Taken => await Say($"There is a place at {moved.At} already, so nothing moved.", "#-1 TAKEN"),
					WorldMoving.Kept => await Say($"Nothing is painted at {moved.At}, but a name, data or a way is still kept there, so nothing moved.", "#-1 TAKEN"),
					WorldMoving.TooFar => await Say($"{moved.At} is too far out, so nothing moved.", "#-1 BAD PLACE"),
					_ => await Say($"{name} is not a world map.", "#-1 NOT A WORLD MAP"),
				};
			}
			await parser.ServiceProvider.GetRequiredService<WorldRooms>().MovedAsync(map, moved.Rooms);
			var count = places.Distinct().Count();
			return await Say(count == 1 ? $"Moved {first} to {to}." : $"Moved {count} places, {first} to {to} and the others with it.", count.ToString());
		}

		// A way is told by its first name, whichever of its names it was given by.
		string Shown(WorldPosition place) =>
			store.Link(land, place.X, place.Y, place.Z, parts[2]) is { } link ? link.NameList[0] : parts[2];

		ValueTask<Option<CallState>> NoWayAsync(WorldPosition place, string way) =>
			Say($"{place} has no way out named {way}.", "#-1 NO WAY");

		async ValueTask<Option<CallState>> WallWayAsync(WorldPosition place)
		{
			if (parts.Length < 3) return await Say("Which way? Give it as <map>/<x>,<y>[,<z>]/<way>.", "#-1 NO WAY");
			if (reality is not null && string.IsNullOrWhiteSpace(value)) return await OrdinaryWayAsync(place);
			var setting = (value ?? "").Split(',', 2, StringSplitOptions.TrimEntries);
			WorldEdge? edge = setting[0].ToLowerInvariant() switch
			{
				"" or "open" => WorldEdge.Open,
				"wall" => WorldEdge.Wall,
				"lock" => WorldEdge.Lock,
				_ => null,
			};
			if (edge is not { } set)
			{
				return await Say(setting[0].Equals("oneway", StringComparison.OrdinalIgnoreCase)
					? "A graph map's way leads one way already; link one back to go both ways."
					: "A way is open, wall or lock.", "#-1 BAD EDGE");
			}
			var reason = set == WorldEdge.Open || setting.Length < 2 || setting[1].Length == 0 ? null : setting[1];
			if (!await store.ChangeLinkAsync(land, place.X, place.Y, place.Z, parts[2],
				link => link with { Edge = set, Reason = reason, Key = set == WorldEdge.Lock ? link.Key : null }))
				return await NoWayAsync(place, parts[2]);
			var what = set switch
			{
				WorldEdge.Open => "open",
				WorldEdge.Wall => "a wall",
				_ => "locked",
			};
			return await Say(await NotedAsync($"The way {Shown(place)} out of {place}{only} is now {what}."), "");
		}

		// In one reality, a way with nothing after the = is open, a wall or locked as it is in every other.
		async ValueTask<Option<CallState>> OrdinaryWayAsync(WorldPosition place) =>
			await store.ResetWayAsync(land, place.X, place.Y, place.Z, parts[2])
				? await Say($"The way {Shown(place)} out of {place}{only} is as it ordinarily is.", "")
				: await NoWayAsync(place, parts[2]);

		async ValueTask<Option<CallState>> LockWayAsync(WorldPosition place)
		{
			if (parts.Length < 3) return await Say("Which way? Give it as <map>/<x>,<y>[,<z>]/<way>.", "#-1 NO WAY");
			if (reality is not null && string.IsNullOrWhiteSpace(value)) return await OrdinaryWayAsync(place);
			string? key = null;
			if (!string.IsNullOrWhiteSpace(value))
			{
				var keys = parser.ServiceProvider.GetRequiredService<IBooleanExpressionParser>();
				var bound = await keys.BindAsync(value.Trim(), executor);
				if (bound is not string given)
					return await Say($"I don't understand that key: {(bound is Error<string> error ? error.Value : "")}", ErrorMessages.Returns.InvalidLock);
				key = await StampAsync(given);
			}
			if (!await store.ChangeLinkAsync(land, place.X, place.Y, place.Z, parts[2], link => key is null
				? link with { Edge = WorldEdge.Open, Reason = null, Key = null }
				: link with { Edge = WorldEdge.Lock, Key = key }))
				return await NoWayAsync(place, parts[2]);
			return await Say($"The way {Shown(place)} out of {place}{only} is now {(key is null ? "open" : "locked")}.", "");
		}

		// A side that names nothing, or one a place in this space does not have, is refused with the sides it has.
		ValueTask<Option<CallState>> NoSideAsync() =>
			Say($"Which side? A {record.Space} place's sides are {WorldGrid.SideLetters(record.Space)}: give one as <map>/<x>,<y>[,<z>]/<side>.",
				"#-1 NO SIDE");

		async ValueTask<Option<CallState>> LockAsync(WorldBox places)
		{
			if (parts.Length < 3 || WorldGrid.ParseSide(parts[2], record.Space) is not { } side)
				return await NoSideAsync();
			if (string.IsNullOrWhiteSpace(value))
			{
				await store.SetLockAsync(land, places, side, null);
				return await Say($"{SideOf(places, side)} {(reality is null ? $"{Are(places)} now open" : Ordinarily(places))}.", "");
			}
			var keys = parser.ServiceProvider.GetRequiredService<IBooleanExpressionParser>();
			var bound = await keys.BindAsync(value.Trim(), executor);
			if (bound is not string key)
				return await Say($"I don't understand that key: {(bound is Error<string> error ? error.Value : "")}", ErrorMessages.Returns.InvalidLock);
			await store.SetLockAsync(land, places, side, await StampAsync(key));
			return await Say(await NotedAsync($"{SideOf(places, side)} {Are(places)} now locked."), "");
		}

		// Each object the key names is kept as its objid, as @lock keeps it, so the key fails once the object is
		// destroyed rather than passing to whatever takes its number next.
		async ValueTask<string> StampAsync(string key)
		{
			var numbers = new List<int>();
			LockKeyReferences.Rewrite(key, number =>
			{
				numbers.Add(number);
				return null;
			});
			var mediator = parser.ServiceProvider.GetRequiredService<IMediator>();
			var objids = new Dictionary<int, string>();
			foreach (var number in numbers.Distinct())
			{
				if (await mediator.Send(new GetObjectNodeQuery(new DBRef(number))) is AnySharpObject found)
					objids[number] = found.Object().DBRef.ToString();
			}
			return LockKeyReferences.Rewrite(key, number => objids.GetValueOrDefault(number));
		}

		async ValueTask<Option<CallState>> NameAsync(WorldPosition place)
		{
			var placeName = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
			await store.ChangePlaceAsync(land, place.X, place.Y, place.Z, current => current with { Name = placeName });
			return await Say(placeName is null || (reality is not null && MapRealities.IsNone(placeName)) ? $"Took the name off {place}{only}." : await NotedAsync($"Named {place} {placeName}{only}."), "");
		}

		async ValueTask<Option<CallState>> DataAsync(WorldPosition place)
		{
			if (switches.Contains("CLEAR"))
			{
				await store.ChangePlaceAsync(land, place.X, place.Y, place.Z, current => current with { Data = null });
				return await Say($"Cleared the data of {place}{only}.", "");
			}
			if (WorldPlaceData.Parse(raw) is not { } given)
				return await Say("The data must be a JSON object.", "#-1 NOT A JSON OBJECT");

			var limit = (int)parser.ServiceProvider.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>().CurrentValue.Limit.MaxAttributeValueLength;
			var merge = switches.Contains("MERGE");
			var tooLong = false;
			await store.ChangePlaceAsync(land, place.X, place.Y, place.Z, current =>
			{
				var data = (merge ? WorldPlaceData.Merge(WorldPlaceData.Parse(current.Data), given) : given).ToJsonString();
				tooLong = Encoding.UTF8.GetByteCount(data) > limit;
				return tooLong ? current : current with { Data = data == "{}" ? null : data };
			});
			return tooLong
				? await Say($"That data is longer than {limit} bytes.", "#-1 TOO LONG")
				: await Say(await NotedAsync($"Set the data of {place}{only}."), "");
		}

		async ValueTask<Option<CallState>> RoomAsync(WorldPosition place)
		{
			var rooms = parser.ServiceProvider.GetRequiredService<WorldRooms>();
			var mediator = parser.ServiceProvider.GetRequiredService<IMediator>();
			if (string.IsNullOrWhiteSpace(value))
			{
				if (await rooms.StandingAsync(dbref, place) is not { } standing)
					return await Say($"No room stands on {place}.", "#-1 NO ROOM");
				if (store.Room(standing) is not { Permanent: true })
					return await Say($"#{standing.Number} is lent to {place}, and goes back by itself once empty.", "#-1 LENT");
				await store.UnstandAsync(standing, release: false);
				await rooms.UnmarkAsync(standing);
				return await Say($"Took #{standing.Number} off {place}.", "");
			}

			if (await WorldMaps.LocateAsync(parser, executor, value.Trim()) is not { } found) return new CallState(ErrorMessages.Returns.NoMatch);
			if (!found.IsRoom) return await Say($"{found.Object().Name} is not a room.", "#-1 NOT A ROOM");
			if (!await permissions.Controls(executor, found))
				return await notify.PermissionDeniedNotControlled(executor, found);
			var room = found.Object().DBRef;
			if (await rooms.StandingAsync(dbref, place) is { } lent && lent.Number != room.Number
				&& store.Room(lent) is { Permanent: false } && await rooms.HoldsAnythingAsync(lent))
				return await Say($"#{lent.Number} is lent to {place} and holds something; place a room there once it is empty.", "#-1 OCCUPIED");

			var placing = await store.PlaceRoomAsync(dbref, place.X, place.Y, place.Z, room);
			if (placing == WorldPlacing.Taken)
				return await Say($"Another room stands on {place} to stay.", "#-1 TAKEN");
			if (placing == WorldPlacing.AlreadyThere)
				return await Say($"{found.Object().Name} already stands on {place}.", $"#{room.Number}");
			await mediator.Send(new SetObjectZoneCommand(found, map));
			await rooms.MarkAsync(found, await found.Object().Owner.WithCancellation(CancellationToken.None), map, place);
			return await Say(placing == WorldPlacing.Kept
				? $"{found.Object().Name} stays on {place} now."
				: $"{found.Object().Name} now stands on {place} to stay.", $"#{room.Number}");
		}

		static string DetailWord(string kind, bool capital = false) => (kind, capital) switch
		{
			(MapDetail.Height, false) => "height",
			(MapDetail.Height, _) => "Height",
			(MapDetail.Tile, false) => "picture",
			(MapDetail.Tile, _) => "Picture",
			(MapDetail.Ground, false) => "ground",
			(MapDetail.Ground, _) => "Ground",
			(_, false) => "decoration",
			_ => "Decoration",
		};

		async ValueTask<string> DescribePlaceAsync(WorldPosition place)
		{
			var legend = new WorldLegend(attributes, map, reality);
			var cell = store.Cell(land, place.X, place.Y, place.Z);
			var held = store.Place(land, place.X, place.Y, place.Z);
			var lines = new List<string>();
			var type = record.Type(cell.Terrain);
			var terrain = type is null ? null : await legend.TerrainAsync(type);
			lines.Add($"{place} on {name}{only}: {(terrain is null ? "nothing painted" : $"{terrain.Label} ({terrain.Type})")}"
				+ (held?.Name is { } placeName ? $", named {placeName}" : "") + ".");
			if (terrain?.Closed is { } closed) lines.Add($"Closed: {closed}");
			foreach (var side in WorldGrid.Sides(record.Space))
			{
				var (edge, reason, key) = store.Edge(land, place.X, place.Y, place.Z, side);
				if (edge == WorldEdge.Open) continue;
				var (ownerX, ownerY, ownerZ, owned, _) = WorldGrid.Owner(place.X, place.Y, place.Z, side);
				var what = edge switch
				{
					WorldEdge.Wall when store.Place(land, ownerX, ownerY, ownerZ)?.Secrets?.Contains(WorldGrid.Letter(owned)) == true => "secret door",
					WorldEdge.Wall => "wall",
					WorldEdge.OneWayOut => "one way, out",
					WorldEdge.OneWayIn => "one way, in",
					_ when key == WorldGround.AnyoneKey => "door",
					_ => "lock",
				};
				var shown = edge != WorldEdge.Lock || key == WorldGround.AnyoneKey ? ""
					: key is null ? ", no key"
					: $", key {await parser.ServiceProvider.GetRequiredService<IBooleanExpressionParser>().ReadbackAsync(key, executor)}";
				lines.Add($"{char.ToUpperInvariant(WorldGrid.Word(side)[0])}{WorldGrid.Word(side)[1..]}: {what}{shown}{(reason is null ? "" : $" ({reason})")}");
			}
			foreach (var side in WorldGrid.Sides(record.Space))
			{
				var (x, y, z, owned, _) = WorldGrid.Owner(place.X, place.Y, place.Z, side);
				if (store.Place(land, x, y, z)?.Sight?.GetValueOrDefault(WorldGrid.Letter(owned)) is { } sight)
					lines.Add($"Sight {WorldGrid.Word(side)}: {sight}");
			}
			foreach (var link in store.Links(land, place.X, place.Y, place.Z))
			{
				var what = link.Edge switch
				{
					WorldEdge.Wall => ", wall",
					WorldEdge.Lock when link.Key is null => ", lock, no key",
					WorldEdge.Lock => $", lock, key {await parser.ServiceProvider.GetRequiredService<IBooleanExpressionParser>().ReadbackAsync(link.Key, executor)}",
					_ => "",
				};
				lines.Add($"Way {link.Names}: to {link.X},{link.Y},{link.Z}{what}{(link.Reason is null ? "" : $" ({link.Reason})")}");
			}
			var detail = store.Window(land, place.Z, place.X, place.Y, place.X, place.Y)?.Details.GetValueOrDefault((place.X, place.Y)) ?? default;
			foreach (var kind in MapDetail.Kinds)
				if (detail[kind] is { } set) lines.Add($"{DetailWord(kind, capital: true)}: {set}");
			if (held?.Data is { } data) lines.Add($"Data: {data}");
			if (await parser.ServiceProvider.GetRequiredService<WorldRooms>().StandingAsync(dbref, place) is { } standing)
				lines.Add($"Room: #{standing.Number}{(store.Room(standing) is { Permanent: true } ? ", to stay" : ", lent")}");
			return string.Join("\n", lines);
		}

		// A change for a reality the map is not in shows to nobody until it is.
		async ValueTask<string> NotedAsync(string said) =>
			reality is null || (await realities.TransmittedAsync(dbref)).Contains(reality)
				? said
				: $"{said} {name} is not in {reality} yet: @reality/tx #{dbref.Number}={string.Join(' ', [.. await realities.TransmittedAsync(dbref), reality])} puts it there.";

		async ValueTask<string> DescribeAsync(WorldMapRecord stored)
		{
			var said = $"{name}{only} is a {stored.Space} world map with {stored.Palette.Count} terrain type{(stored.Palette.Count == 1 ? "" : "s")}{Reach(stored.Painted, stored.Left, stored.Bottom, stored.Right, stored.Top, stored.Levels)}.";
			if (reality is not null) return said;
			var transmitted = await realities.TransmittedAsync(dbref);
			return string.Join('\n', [said, .. (stored.Realities ?? []).Select(own =>
				$"Only in {own.Layer}{Reach(own.Painted, own.Left, own.Bottom, own.Right, own.Top, own.Levels)}{(transmitted.Contains(own.Layer) ? "" : "; the map is not in it")}.")]);
		}

		static string Reach(bool painted, int west, int south, int east, int north, List<int> levels) => painted
			? $", painted from {west},{south} to {east},{north} on level{(levels.Count == 1 ? "" : "s")} {string.Join(", ", levels)}"
			: ", nothing painted yet";
	}

	private static string Places(long count) => count == 1 ? "1 place" : $"{count} places";

	private static string Rooms(int count) => count == 1 ? "1 empty room" : $"{count} empty rooms";
}
