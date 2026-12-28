using System.Globalization;
using System.Text.Json;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;
using SharpMUSH.Plugins.Tabletop.Rules;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>
/// What softcode reads of the tabletops. Each function takes addresses in numbers and answers with them, so that the answer of one can go into the
/// next. It shows what its executor may see. A wizard's code reads for the enactor, whose command led to it, or for the person named as the last
/// argument.
/// </summary>
public static class TabletopFunctions
{
	private const string BadKey = "#-1 BAD KEY", Denied = "#-1 PERMISSION DENIED";

	private sealed record Asked(IMUSHCodeParser Parser, TabletopService Service, AnySharpObject Executor, TabletopReader Reader)
	{
		public T Get<T>() where T : notnull => Parser.ServiceProvider.GetRequiredService<T>();

		public string Arg(int index) => TabletopFunctions.Arg(Parser, index);

		public ValueTask<AnySharpObject?> PersonAsync(string name) => TabletopFunctions.PersonAsync(Parser, Executor, name);

		public ValueTask<TabletopNamed> FindAsync(int index) => SeenAsync(Reader, TabletopParts.Find(Service, Arg(index)));

		public ValueTask<TabletopBoard?> AroundAsync(TabletopStage stage, TabletopToken token) => Get<TabletopGrounds>().AroundAsync(stage, token.X, token.Y);
	}

	private static string Arg(IMUSHCodeParser parser, int index) =>
		parser.CurrentState.ArgumentList.TryGetValue(index.ToString(CultureInfo.InvariantCulture), out var given) ? given.Message?.ToPlainText().Trim() ?? "" : "";

	private static async ValueTask<AnySharpObject?> PersonAsync(IMUSHCodeParser parser, AnySharpObject executor, string name) =>
		await parser.ServiceProvider.GetRequiredService<ILocateService>().LocateConnectionTarget(parser, executor, executor, name) is AnySharpObject found ? found : null;

	/// <summary>What an address named, but for what the reader may not look at: that is not there.</summary>
	private static async ValueTask<TabletopNamed> SeenAsync(TabletopReader reader, TabletopNamed named)
	{
		if (named.Game is not { } game || !await reader.MayLookAsync(game)) return new TabletopNamed(null, Why: TabletopParts.NoTabletop);
		if (named.Stage is not { } stage) return named;
		if (!await reader.MayLookAsync(stage)) return new TabletopNamed(game, Why: TabletopParts.NoStage);
		return named.Token is not { } token || (await reader.SeenAsync(stage)).Tokens.Contains(token.Id) ? named : new TabletopNamed(game, stage, Why: TabletopParts.NoToken);
	}

	/// <summary>Answers a function whose argument at <paramref name="reader"/> is the person a wizard's code reads for; <paramref name="off"/> while the game has no tabletop.</summary>
	private static async ValueTask<CallState> AnswerAsync(IMUSHCodeParser parser, int reader, Func<Asked, ValueTask<string>> read, string off = TabletopParts.NoTabletop)
	{
		var services = parser.ServiceProvider;
		var service = services.GetRequiredService<TabletopService>();
		if (!await service.IsOnAsync()) return new CallState(off);
		var mediator = services.GetRequiredService<IMediator>();
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		var wizard = await executor.IsWizard();
		TabletopReader shown;
		if (Arg(parser, reader) is { Length: > 0 } name)
		{
			if (!wizard) return new CallState(Denied);
			if (await PersonAsync(parser, executor, name) is not { } person) return new CallState(TabletopParts.NoPerson);
			shown = TabletopReader.Of(services, person);
		}
		else shown = TabletopReader.OfCode(services, executor, wizard ? await parser.CurrentState.KnownEnactorObject(mediator) : executor);
		return new CallState(await read(new Asked(parser, service, executor, shown)));
	}

	private static ValueTask<CallState> OfGameAsync(IMUSHCodeParser parser, int reader, Func<Asked, TabletopGame, ValueTask<string>> read) => AnswerAsync(parser, reader, async asked =>
		await asked.FindAsync(0) is { Game: { } game } ? await read(asked, game) : TabletopParts.NoTabletop);

	private static ValueTask<CallState> OfStageAsync(IMUSHCodeParser parser, int reader, Func<Asked, TabletopStage, TabletopSeen, ValueTask<string>> read) => AnswerAsync(parser, reader, async asked =>
		await asked.FindAsync(0) is var named && named.Stage is { } stage ? await read(asked, stage, await asked.Reader.SeenAsync(stage)) : named.Why ?? TabletopParts.NoStage);

	private static ValueTask<CallState> OfTokenAsync(IMUSHCodeParser parser, int reader, Func<Asked, TabletopStage, TabletopToken, ValueTask<string>> read) => AnswerAsync(parser, reader, async asked =>
		await asked.FindAsync(0) is var named && named is { Stage: { } stage, Token: { } token } ? await read(asked, stage, token) : named.Why ?? TabletopParts.NoToken);

	private static string Spaced(IEnumerable<string> each) => string.Join(' ', each);

	private static string Seen(TabletopStage stage, TabletopSeen seen, IEnumerable<TabletopToken> tokens) => Spaced(tokens.Where(token => seen.Tokens.Contains(token.Id)).Select(stage.AddressOf));

	private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

	private static string Flag(bool on) => on ? "1" : "0";

	/// <summary>tabletops([&lt;person&gt;[, &lt;reader&gt;]]): the tabletops you may look at, or those of them someone belongs to.</summary>
	[SharpFunction(Name = "tabletops", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["person", "reader"])]
	public static ValueTask<CallState> Tabletops(IMUSHCodeParser parser, SharpFunctionAttribute _2) => AnswerAsync(parser, 1, async asked =>
	{
		var name = asked.Arg(0);
		var about = await asked.PersonAsync(name);
		if (about is null && name.Length > 0) return TabletopParts.NoPerson;
		var ids = new List<string>();
		foreach (var game in asked.Service.List())
		{
			if ((name.Length == 0 || game.Part(about!.Object().DBRef.ToString()) is not null) && await asked.Reader.MayLookAsync(game)) ids.Add(game.Id);
		}
		return Spaced(ids);
	}, off: "");

	/// <summary>tabletop(&lt;address&gt;[, &lt;key&gt;[, &lt;reader&gt;]]): one value of a tabletop, a stage or a token; its name without a key.</summary>
	[SharpFunction(Name = "tabletop", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["address", "key", "reader"])]
	public static ValueTask<CallState> Tabletop(IMUSHCodeParser parser, SharpFunctionAttribute _2) => AnswerAsync(parser, 2, async asked =>
		await asked.FindAsync(0) is var named && named.Why is { } why ? why : await ReadAsync(parser.ServiceProvider, asked.Reader, named, asked.Arg(1) is { Length: > 0 } key ? key : "name"));

	/// <summary>The keys of a tabletop, of a stage and of a token, as <c>@tabletop/get</c> lists them.</summary>
	public static readonly IReadOnlyList<string>
		GameKeys = ["name", "address", "storytellers", "system", "rules", "open", "runs"],
		StageKeys = ["name", "address", "tabletop", "map", "level", "reality", "storyteller", "people", "scene", "round", "turn", "order", "sight", "range", "open", "undo", "bars", "conditions", "runs"],
		TokenKeys = ["name", "address", "stage", "character", "yours", "place", "land", "size", "speed", "moved", "left", "range", "order", "targets", "bars", "conditions", "tone", "picture", "cutout", "scale", "hidden", "json"];

	/// <summary>One value of what an address names, as <paramref name="reader"/> may see it.</summary>
	public static async ValueTask<string> ReadAsync(IServiceProvider services, TabletopReader reader, TabletopNamed named, string key)
	{
		key = key.ToLowerInvariant();
		return named switch
		{
			{ Stage: { } stage, Token: { } token } => await OfTokenAsync(services, reader, stage, token, key),
			{ Stage: { } stage } => await OfStageAsync(services, reader, stage, key),
			{ Game: { } game } => await OfGameAsync(services, reader, game, key),
			_ => TabletopParts.NoTabletop,
		};
	}

	private static async ValueTask<string> OfGameAsync(IServiceProvider services, TabletopReader reader, TabletopGame game, string key) => key switch
	{
		"name" => game.Name,
		"address" => game.Id,
		"storytellers" => Spaced(game.Storytellers),
		"system" => await services.GetRequiredService<TabletopRuleBook>().SystemAsync(game) ?? "",
		"rules" => game.Rules ?? "",
		"open" => Flag(game.Open),
		"runs" => Flag(await reader.RunsAsync(game)),
		_ => BadKey,
	};

	private static async ValueTask<string> OfStageAsync(IServiceProvider services, TabletopReader reader, TabletopStage stage, string key) => key switch
	{
		"name" => stage.Name,
		"address" => stage.Address,
		"tabletop" => stage.Tabletop,
		"map" => stage.Map,
		"level" => Number(stage.Level),
		"reality" => stage.Reality ?? "",
		"storyteller" => stage.Storyteller,
		"people" => Spaced(await services.GetRequiredService<TabletopService>().OnAsync(stage)),
		"scene" => stage.Scene ?? "",
		"round" => Number(stage.Round),
		"turn" => stage.Token(stage.Turn) is { } turn ? Seen(stage, await reader.SeenAsync(stage), [turn]) : "",
		"order" => Seen(stage, await reader.SeenAsync(stage), stage.Order()),
		"sight" => Flag(stage.Sight),
		"range" => Number(stage.Range),
		// What the reader did there that they can take back.
		"undo" => Flag(reader.Who is { } who && services.GetRequiredService<TabletopService>().Undoes(who, stage)),
		"conditions" => string.Join('|', (await services.GetRequiredService<TabletopRuleBook>().OfferedAsync(stage)).Select(condition => condition.Name)),
		"bars" => string.Join('|', (await services.GetRequiredService<TabletopRuleBook>().OfferedBarsAsync(stage)).Select(offered => offered.Bar.Name)),
		"open" => Flag(stage.Open),
		"runs" => Flag(await reader.RunsAsync(stage)),
		_ => BadKey,
	};

	private static async ValueTask<string> OfTokenAsync(IServiceProvider services, TabletopReader reader, TabletopStage stage, TabletopToken token, string key)
	{
		var service = services.GetRequiredService<TabletopService>();
		var rules = services.GetRequiredService<TabletopRuleBook>();
		return key switch
		{
			"name" => token.Name,
			"address" => stage.AddressOf(token),
			"stage" => stage.Address,
			"character" => token.Character ?? "",
			"yours" => Flag(await reader.PlaysAsync(token)),
			"place" => $"{token.X},{token.Y}",
			"land" => (await services.GetRequiredService<TabletopGrounds>().AroundAsync(stage, token.X, token.Y))?.Ground.Place(token.X, token.Y)?.Type ?? "",
			"size" => Number((await service.SizedAsync(stage, token)).Size ?? 1),
			"speed" => TabletopBoard.Text(await service.SpeedAsync(stage, token)),
			"moved" => TabletopBoard.Text(token.Moved),
			"left" => TabletopBoard.Text(await service.LeftAsync(stage, token)),
			"range" => Number(await services.GetRequiredService<TabletopSight>().RangeAsync(stage, token)),
			"order" => token.Order is { } order ? TabletopBoard.Text(order) : "",
			"targets" => Seen(stage, await reader.SeenAsync(stage), token.Targets.Select(stage.Token).OfType<TabletopToken>()),
			"bars" => string.Join('|', (await rules.BarsAsync(stage, token)).Select(bar => bar.Name)),
			_ when key.StartsWith("bar/", StringComparison.Ordinal) => (await rules.BarsAsync(stage, token)).FirstOrDefault(bar => bar.Name.Equals(key[4..], StringComparison.OrdinalIgnoreCase)) is { } bar
				? $"{TabletopBoard.Text(bar.Value)}/{TabletopBoard.Text(bar.Max)}" : "",
			"conditions" => string.Join('|', (await rules.ConditionsAsync(stage, token)).Select(condition => condition.Name)),
			"tone" => token.Tone ?? "",
			"picture" => token.Picture ?? (await rules.SheetAsync(stage, token)).Picture ?? "",
			"cutout" => Flag(token.Cutout ?? (await rules.SheetAsync(stage, token)).Cutout ?? false),
			"scale" => Number(token.Scale ?? (await rules.SheetAsync(stage, token)).Scale ?? 100),
			"hidden" => Flag(token.Hidden),
			"json" => (await services.GetRequiredService<TabletopViews>().StageAsync(stage, reader)).Tokens.FirstOrDefault(each => each.Id == token.Id) is { } view ? JsonSerializer.Serialize(view, Json) : "",
			_ => BadKey,
		};
	}

	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

	/// <summary>tabletopfind(&lt;within&gt;, &lt;name&gt;[, &lt;reader&gt;]): the address of the token on a stage, the stage of a tabletop, or with an empty first argument the tabletop, that has a name or a number.</summary>
	[SharpFunction(Name = "tabletopfind", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["within", "name", "reader"])]
	public static ValueTask<CallState> Find(IMUSHCodeParser parser, SharpFunctionAttribute _2) => AnswerAsync(parser, 2, async asked =>
	{
		var name = asked.Arg(1);
		if (asked.Arg(0).Length == 0)
		{
			var games = new List<(string, string, string)>();
			foreach (var game in asked.Service.List())
			{
				if (await asked.Reader.MayLookAsync(game)) games.Add((game.Id, game.Name, game.Id));
			}
			return Named(games) ?? TabletopParts.NoTabletop;
		}
		var within = await asked.FindAsync(0);
		if (within.Why is { } why) return why;
		if (within.Stage is not { } stage) return Named((await asked.Reader.StagesAsync(within.Game!)).Select(each => (each.Id, each.Name, each.Address))) ?? TabletopParts.NoStage;
		var seen = await asked.Reader.SeenAsync(stage);
		var shown = stage.Tokens.Where(token => seen.Tokens.Contains(token.Id)).ToList();
		if (name.Equals("me", StringComparison.OrdinalIgnoreCase))
			return asked.Reader.Who?.Object().DBRef.ToString() is { } me && shown.FirstOrDefault(token => token.Character == me) is { } own ? stage.AddressOf(own) : TabletopParts.NoToken;
		return Named(shown.Select(token => (token.Id, token.Name, stage.AddressOf(token)))) ?? TabletopParts.NoToken;

		// Its number, its name, or how the name of only one of them begins.
		string? Named(IEnumerable<(string Id, string Name, string Address)> among)
		{
			var all = among.ToList();
			if (name.Length == 0) return null;
			if (all.Where(each => each.Id == name || each.Address == name).Concat(all.Where(each => each.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).FirstOrDefault().Address is { } exact) return exact;
			var begin = all.Where(each => each.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
			return begin.Count == 1 ? begin[0].Address : null;
		}
	});

	/// <summary>tabletopmembers(&lt;tabletop or stage&gt;[, &lt;part&gt;[, &lt;reader&gt;]]): the people of a tabletop, or the members of a stage; those with one part when it is named.</summary>
	[SharpFunction(Name = "tabletopmembers", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["address", "part", "reader"])]
	public static ValueTask<CallState> Members(IMUSHCodeParser parser, SharpFunctionAttribute _2) => AnswerAsync(parser, 2, async asked =>
	{
		var named = await asked.FindAsync(0);
		if (named.Why is { } why) return why;
		if (named.Token is not null) return TabletopParts.NoStage;
		var seats = named.Game!.Seats.Where(seat => named.Stage?.Members.Contains(seat.Character) != false);
		var part = asked.Arg(1);
		if (part.Length == 0) return Spaced(seats.Select(seat => seat.Character));
		return TabletopParts.Part(part) is { } wanted ? Spaced(seats.Where(seat => seat.Part == wanted).Select(seat => seat.Character)) : "#-1 BAD PART";
	});

	/// <summary>tabletopstages(&lt;tabletop&gt;[, &lt;reader&gt;]): the stages you may look at.</summary>
	[SharpFunction(Name = "tabletopstages", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["tabletop", "reader"])]
	public static ValueTask<CallState> Stages(IMUSHCodeParser parser, SharpFunctionAttribute _2) => OfGameAsync(parser, 1, async (asked, game) =>
		Spaced((await asked.Reader.StagesAsync(game)).Select(stage => stage.Address)));

	/// <summary>tabletoptokens(&lt;stage&gt;[, &lt;character&gt;[, &lt;reader&gt;]]): the tokens you see on a stage, or those of one character.</summary>
	[SharpFunction(Name = "tabletoptokens", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["stage", "character", "reader"])]
	public static ValueTask<CallState> Tokens(IMUSHCodeParser parser, SharpFunctionAttribute _2) => OfStageAsync(parser, 2, async (asked, stage, seen) =>
	{
		if (asked.Arg(1).Length == 0) return Seen(stage, seen, stage.Tokens);
		return await asked.PersonAsync(asked.Arg(1)) is { } character ? Seen(stage, seen, stage.Tokens.Where(token => token.Character == character.Object().DBRef.ToString())) : TabletopParts.NoPerson;
	});

	/// <summary>tabletopdraw(&lt;stage&gt;[, &lt;token&gt;[, &lt;radius&gt;[, &lt;reader&gt;]]]): the stage drawn with letters round a token, as you see it; without one, round your own, or the first you see.</summary>
	[SharpFunction(Name = "tabletopdraw", MinArgs = 1, MaxArgs = 4, Flags = FunctionFlags.Regular, ParameterNames = ["stage", "token", "radius", "reader"])]
	public static ValueTask<CallState> Draw(IMUSHCodeParser parser, SharpFunctionAttribute _2) => OfStageAsync(parser, 3, async (asked, stage, seen) =>
	{
		var radius = 8;
		if (asked.Arg(2) is { Length: > 0 } given && (!int.TryParse(given, out radius) || radius is < 0 or > TabletopDrawing.MostRadius)) return "#-1 BAD RADIUS";
		var token = asked.Arg(1).Length > 0 ? await asked.FindAsync(1) is { Token: { } named, Stage: { } on } && on.Address == stage.Address ? named : null
			: stage.Tokens.Where(each => seen.Tokens.Contains(each.Id)).OrderByDescending(each => each.Character == asked.Reader.Who?.Object().DBRef.ToString()).FirstOrDefault();
		return token is null ? TabletopParts.NoToken : await TabletopScreen.DrawAsync(parser.ServiceProvider, stage, asked.Reader, token.X, token.Y, radius);
	});

	/// <summary>
	/// tabletopdistance(&lt;token or square&gt;, &lt;token or square&gt;[, &lt;reader&gt;]): how many squares apart two tokens or squares are, counted as the
	/// rules count corner steps. A square is its stage and its place: <c>5/2/4,7</c>.
	/// </summary>
	[SharpFunction(Name = "tabletopdistance", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["from", "to", "reader"])]
	public static ValueTask<CallState> Distance(IMUSHCodeParser parser, SharpFunctionAttribute _2) => AnswerAsync(parser, 2, async asked =>
	{
		var (from, to) = (await SpotAsync(0), await SpotAsync(1));
		if (from.Stage is not { } stage || to.Stage is not { } there) return (from.Why ?? to.Why)!;
		if (stage.Address != there.Address) return "#-1 NOT ON ONE STAGE";
		return await asked.AroundAsync(stage, from.At) is { } board
			? TabletopBoard.Text(TabletopBoard.Distance(board.Ground.Space, await asked.Get<TabletopRuleBook>().DiagonalAsync(stage), from.At, to.At))
			: TabletopParts.BadPlace;

		// A token with the squares it stands on, or a square as if a token of one square stood there.
		async ValueTask<(TabletopStage? Stage, TabletopToken At, string? Why)> SpotAsync(int index)
		{
			var nothing = new TabletopToken("", "", 0, 0);
			var named = await asked.FindAsync(index);
			if (named.Why is { } why) return (null, nothing, why);
			if (named is { Stage: { } on, Token: { } token }) return (on, await asked.Service.SizedAsync(on, token), null);
			return named.Stage is { } at && named.Rest.Split(',') is [var across, var up] && TabletopParts.Place(across, up) is var (x, y) ? (at, nothing with { X = x, Y = y }, null) : (null, nothing, TabletopParts.NoToken);
		}
	});

	/// <summary>tabletopsees(&lt;token&gt;, &lt;token&gt;[, &lt;reader&gt;]): whether the first token sees the second: past walls and shut doors, and as far as it sees.</summary>
	[SharpFunction(Name = "tabletopsees", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["token", "token", "reader"])]
	public static ValueTask<CallState> Sees(IMUSHCodeParser parser, SharpFunctionAttribute _2) => BetweenAsync(parser, async (asked, stage, one, other) =>
	{
		var from = await asked.Get<TabletopSight>().FromAsync(stage, one);
		return Flag(other.Squares().Any(from.Contains));
	});

	private static ValueTask<CallState> BetweenAsync(IMUSHCodeParser parser, Func<Asked, TabletopStage, TabletopToken, TabletopToken, ValueTask<string>> read) => OfTokenAsync(parser, 2, async (asked, stage, one) =>
	{
		var named = await asked.FindAsync(1);
		if (named is not { Stage: { } there, Token: { } other }) return named.Why ?? TabletopParts.NoToken;
		return there.Address == stage.Address ? await read(asked, stage, await asked.Service.SizedAsync(stage, one), await asked.Service.SizedAsync(stage, other)) : "#-1 NOT ON ONE STAGE";
	});

	/// <summary>tabletopnear(&lt;token&gt;, &lt;squares&gt;[, &lt;reader&gt;]): the other tokens within that many squares, the nearest first.</summary>
	[SharpFunction(Name = "tabletopnear", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["token", "squares", "reader"])]
	public static ValueTask<CallState> Near(IMUSHCodeParser parser, SharpFunctionAttribute _2) => OfTokenAsync(parser, 2, async (asked, stage, token) =>
	{
		if (!double.TryParse(asked.Arg(1), NumberStyles.Float, CultureInfo.InvariantCulture, out var squares) || squares < 0) return "#-1 ARGUMENT MUST BE NUMBER";
		if (await asked.AroundAsync(stage, token) is not { } board) return TabletopParts.BadPlace;
		var seen = await asked.Reader.SeenAsync(stage);
		var diagonal = await asked.Get<TabletopRuleBook>().DiagonalAsync(stage);
		var from = await asked.Service.SizedAsync(stage, token);
		var near = new List<(TabletopToken Token, double Distance)>();
		foreach (var other in stage.Tokens.Where(each => each.Id != token.Id && seen.Tokens.Contains(each.Id)))
			near.Add((other, TabletopBoard.Distance(board.Ground.Space, diagonal, from, await asked.Service.SizedAsync(stage, other))));
		return Spaced(near.Where(each => each.Distance <= squares).OrderBy(each => each.Distance).Select(each => stage.AddressOf(each.Token)));
	});

	/// <summary>A function that makes something, for wizards, as <c>@tabletop</c> is: <paramref name="make"/> is given who does it.</summary>
	private static ValueTask<CallState> MakeAsync(IMUSHCodeParser parser, int who, Func<Asked, AnySharpObject, ValueTask<string>> make) => AnswerAsync(parser, int.MaxValue, async asked =>
	{
		if (!await asked.Executor.IsWizard()) return Denied;
		return await asked.PersonAsync(asked.Arg(who)) is { } person ? await make(asked, person) : TabletopParts.NoPerson;
	});

	/// <summary>tabletopcreate(&lt;storyteller&gt;, &lt;name&gt;): makes a tabletop, and answers with its number.</summary>
	[SharpFunction(Name = "tabletopcreate", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX, ParameterNames = ["storyteller", "name"])]
	public static ValueTask<CallState> Create(IMUSHCodeParser parser, SharpFunctionAttribute _2) => MakeAsync(parser, 0, async (asked, who) =>
		await asked.Service.CreateAsync(who, asked.Arg(1)) switch { TabletopGame made => made.Id, Error<string> error => $"#-1 {error.Value}" });

	/// <summary>tabletopaddstage(&lt;tabletop&gt;, &lt;storyteller&gt;, &lt;map&gt;, &lt;level&gt;, &lt;name&gt;): sets up a map as a stage, and answers with its address.</summary>
	[SharpFunction(Name = "tabletopaddstage", MinArgs = 5, MaxArgs = 5, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX, ParameterNames = ["tabletop", "storyteller", "map", "level", "name"])]
	public static ValueTask<CallState> AddStage(IMUSHCodeParser parser, SharpFunctionAttribute _2) => MakeAsync(parser, 1, async (asked, who) =>
	{
		if (TabletopParts.Find(asked.Service, asked.Arg(0)) is not { Game: { } game, Stage: null }) return TabletopParts.NoTabletop;
		if (await asked.Get<ILocateService>().Locate(parser, asked.Executor, asked.Executor, asked.Arg(2), LocateFlags.All) is not AnySharpObject map) return TabletopParts.NoPerson;
		if (TabletopParts.Level(asked.Arg(3)) is not { } on) return "#-1 BAD LEVEL";
		return await asked.Service.AddStageAsync(who, game.Id, asked.Arg(4), map, on.Level, on.Reality) switch { TabletopStage made => made.Address, Error<string> error => $"#-1 {error.Value}" };
	});

	/// <summary>tabletopaddtoken(&lt;stage&gt;, &lt;who&gt;, &lt;character&gt;, &lt;x&gt;, &lt;y&gt;, &lt;name&gt;): puts a token down, and answers with its address.</summary>
	[SharpFunction(Name = "tabletopaddtoken", MinArgs = 5, MaxArgs = 6, Flags = FunctionFlags.Regular | FunctionFlags.HasSideFX, ParameterNames = ["stage", "who", "character", "x", "y", "name"])]
	public static ValueTask<CallState> AddToken(IMUSHCodeParser parser, SharpFunctionAttribute _2) => MakeAsync(parser, 1, async (asked, who) =>
	{
		if (TabletopParts.Find(asked.Service, asked.Arg(0)) is not { Stage: { } stage, Token: null }) return TabletopParts.NoStage;
		var character = asked.Arg(2).Length > 0 ? await asked.PersonAsync(asked.Arg(2)) : null;
		if (character is null && asked.Arg(2).Length > 0) return TabletopParts.NoPerson;
		if (TabletopParts.Place(asked.Arg(3), asked.Arg(4)) is not var (x, y)) return TabletopParts.BadPlace;
		return await asked.Service.AddAsync(who, stage, asked.Arg(5), character, x, y) switch { TabletopStage after => after.AddressOf(after.Tokens[^1]), Error<string> error => $"#-1 {error.Value}" };
	});
}
