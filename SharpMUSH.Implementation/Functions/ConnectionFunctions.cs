using SharpMUSH.Library.Authorization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Definitions;
using SharpMUSH.Library;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Time;
using SharpMUSH.Library.Utilities;
using TerminalFeatures = MarkupString.Ansi.TerminalFeatures;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	/// <summary>Who may read another player's connections: PennMUSH's Priv_Who.</summary>
	private static readonly string[] SeeAllScopes =
		[PortalPermission.GameWizard, PortalPermission.GameRoyalty, PortalPermission.GamePower("See_All")];

	[SharpFunction(Name = "addrlog", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, ParameterNames = ["object"])]
	public async ValueTask<CallState> AddressLog(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		if (!await executor.IsWizard() &&
				!await executor.IsRoyalty() &&
				!await executor.IsSee_All())
		{
			return PermissionRefusal.Needs(SeeAllScopes).Return;
		}

		if (!Configuration.CurrentValue.Log.UseConnLog)
		{
			return new CallState(ErrorMessages.Returns.ConnectionLogDisabled);
		}

		var args = parser.CurrentState.ArgumentList;
		var argCount = args.Count;
		var isCount = false;
		var startArg = 0;

		if (argCount >= 3)
		{
			var firstArg = args["0"].Message.ToPlainText().ToLower();
			if (firstArg == "count")
			{
				isCount = true;
				startArg = 1;
			}
		}

		var searchType = args[startArg.ToString()].Message.ToPlainText().ToLower();
		var pattern = args[(startArg + 1).ToString()].Message.ToPlainText();
		var osep = argCount > startArg + 2 ? args[(startArg + 2).ToString()].Message.ToPlainText() : "|";

		if (searchType != "ip" && searchType != "hostname")
		{
			return new CallState(ErrorMessages.Returns.InvalidSearchType);
		}

		var logs = Mediator.CreateStream(new GetConnectionLogsQuery("Connection", 0, 1000));

		var results = new List<string>();
		var uniqueAddresses = new HashSet<string>();

		try
		{
			await foreach (var log in logs)
			{
				var addressValue = searchType switch
				{
					"ip" when log.Properties.TryGetValue("InternetProtocolAddress", out var ip) => ip,
					"hostname" when log.Properties.TryGetValue("HostName", out var host) => host,
					_ => null
				};

				if (addressValue != null
						&& MushText.IsWildcardMatch(MarkupText.Plain(addressValue), pattern)
						&& uniqueAddresses.Add(addressValue)
						&& !isCount)
				{
					results.Add(
						$"{log.Properties.GetValueOrDefault("InternetProtocolAddress", "UNKNOWN")} {log.Properties.GetValueOrDefault("HostName", "UNKNOWN")}");
				}
			}
		}
		catch (Exception ex) when (IsGlobCutShort(ex))
		{
			// The scan ends with what it gathered before the pattern gave out.
		}

		return new CallState(isCount ? uniqueAddresses.Count.ToString() : string.Join(osep, results));
	}

	/// <summary>
	/// PennMUSH <c>fun_cmds</c> (src/bsd.c): the command count off the target's descriptor, and "-1"
	/// for every failure — no descriptor, or one the caller may not read. It carries no restriction of
	/// its own, because a player asking about their own connection is allowed and the See_All check
	/// inside covers everyone else; declaring it admin-only refused that reading outright.
	/// <para>
	/// The count lives under "CommandCount", which is the key
	/// <see cref="SharpMUSHParserVisitor"/> increments and <c>WHO</c> reports. Reading a "CMDS" key
	/// nothing writes — through an indexer, so a miss threw rather than returned — meant this
	/// function could not answer at all.
	/// </para>
	/// </summary>
	[SharpFunction(Name = "cmds", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi,
		ParameterNames = ["object"])]
	public async ValueTask<CallState> Commands(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		return descriptor is not null && await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref)
			? new CallState(descriptor.CommandCount.ToString(CultureInfo.InvariantCulture))
			: new CallState("-1");
	}

	[SharpFunction(Name = "conn", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> ConnectedSeconds(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// fun_conn answers every failure with "-1": a name that matches nothing, a player who is not
		// connected, and a descriptor the caller may not see are one outcome, not three.
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		// fun_conn (bsd.c:7061) answers whole seconds.
		return new CallState(descriptor?.Connected is { } connected
			? ((long)connected.TotalSeconds).ToString(CultureInfo.InvariantCulture)
			: "-1");
	}

	/// <remarks>With one or two arguments it is TinyMUX's <c>connlog(&lt;player&gt;[, &lt;limit&gt;])</c>
	/// (<see cref="PlayerConnectionLogAsync"/>).</remarks>
	[SharpFunction(Name = "connlog", MinArgs = 1, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, Restrict = [PortalPermission.PlayersModerate], ParameterNames = ["object"])]
	public async ValueTask<CallState> ConnectionLog(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!Configuration.CurrentValue.Log.UseConnLog)
		{
			return new CallState(ErrorMessages.Returns.ConnectionLogDisabled);
		}

		var args = parser.CurrentState.ArgumentList;
		if (parser.CurrentState.ArgumentsOrdered.Count < 3)
		{
			return await PlayerConnectionLogAsync(parser);
		}

		var filter = args["0"].Message.ToPlainText().ToLower();

		if (filter != "all" && filter != "logged in" && filter != "not logged in" && !filter.StartsWith("#"))
		{
			return new CallState(ErrorMessages.Returns.InvalidFilter);
		}

		var osep = "|";
		var lastArgIndex = args.Count - 1;

		if (args.Count % 2 == 0)
		{
			osep = args[lastArgIndex.ToString()].Message.ToPlainText();
			lastArgIndex--;
		}

		var specs = new List<(string type, string value)>();
		for (int i = 1; i <= lastArgIndex; i += 2)
		{
			if (i + 1 > lastArgIndex)
			{
				return new CallState(ErrorMessages.Returns.InvalidSpecPair);
			}

			var specType = args[i.ToString()].Message.ToPlainText().ToLower();
			var specValue = args[(i + 1).ToString()].Message.ToPlainText();

			if (specType != "after" && specType != "before" && specType != "ip" &&
					specType != "hostname" && specType != "count")
			{
				return new CallState(ErrorMessages.Returns.InvalidSpecType);
			}

			// fun_connlog takes a before/after time only as a strict integer (src/connlog.c:635, :656).
			if (specType is "after" or "before" && !ArgHelpers.TryStrictInteger(specValue, out int _))
			{
				return new CallState(ErrorMessages.Returns.Integer);
			}

			specs.Add((specType, specValue));
		}

		var isCount = specs.Any(s => s.type == "count");

		var logs = Mediator.CreateStream(new GetConnectionLogsQuery("Connection", 0, 1000));

		var results = new List<string>();

		try
		{
			await foreach (var log in logs.Where(log => ConnectionLogMatches(log, filter, specs)))
			{
				results.Add(isCount ? log.Key : $"{log.Properties.GetValueOrDefault("DBRef", "null")} {log.Key}");
			}
		}
		catch (Exception ex) when (IsGlobCutShort(ex))
		{
			// The scan ends with what it gathered before the pattern gave out.
		}

		return new CallState(isCount ? results.Count.ToString() : string.Join(osep, results));
	}

	/// <summary>
	/// TinyMUX's <c>connlog(&lt;player&gt;[, &lt;limit&gt;])</c>: the player's last logins, newest first, 10 unless a
	/// limit from 1 to 100 says otherwise, one a line as <c>id|#dbref|connected|disconnected|host|address|reason</c>.
	/// </summary>
	private async ValueTask<CallState> PlayerConnectionLogAsync(IMUSHCodeParser parser)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await LocateService.LocatePlayer(parser, executor, executor, args["0"].Message.ToPlainText())
				is not (AnySharpObject and SharpPlayer player))
		{
			return new CallState(ErrorMessages.Returns.PlayerNotFound);
		}

		var limit = args.Count > 1 ? Math.Clamp(SearchSpecEngine.LeadingInteger(args["1"].Message.ToPlainText()), 1, 100) : 10;
		var dbref = $"#{player.Object.DBRef.Number}";
		var rows = await Mediator.CreateStream(new GetConnectionLogsQuery("Connection", 0, 1000))
			.Where(log => log.Properties.GetValueOrDefault("NewState") == "LoggedIn"
				&& log.Properties.GetValueOrDefault("DBRef")?.Split(':')[0] == dbref)
			.OrderByDescending(log => log.Timestamp)
			.Take(limit)
			.Select(log => string.Join('|',
				log.Key,
				dbref,
				log.Timestamp.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
				log.Properties.GetValueOrDefault("DisconnectTime", "0"),
				log.Properties.GetValueOrDefault("HostName", string.Empty),
				log.Properties.GetValueOrDefault("InternetProtocolAddress", string.Empty),
				log.Properties.GetValueOrDefault("DisconnectReason", string.Empty)))
			.ToArrayAsync();

		return new CallState(string.Join("\r\n", rows));
	}

	[SharpFunction(Name = "connrecord", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, Restrict = [PortalPermission.PlayersModerate], ParameterNames = ["object"])]
	public async ValueTask<CallState> ConnectionRecord(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!Configuration.CurrentValue.Log.UseConnLog)
		{
			return new CallState(ErrorMessages.Returns.ConnectionLogDisabled);
		}

		var args = parser.CurrentState.ArgumentList;
		var connectionId = args["0"].Message.ToPlainText();
		var osep = ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 1, " ").ToPlainText();
		if (string.IsNullOrWhiteSpace(connectionId))
		{
			return new CallState(ErrorMessages.Returns.InvalidConnectionId);
		}

		// GetConnectionLogsQuery's handler already ends the stream quietly when the provider faults.
		var record = await Mediator.CreateStream(new GetConnectionLogsQuery("Connection", 0, 1000))
			.FirstOrDefaultAsync(log => log.Key == connectionId);

		return record is null
			? new CallState(ErrorMessages.Returns.ConnectionNotFound)
			: new CallState(string.Join(osep, ConnectionRecordFields(record)));
	}

	private static IEnumerable<string> ConnectionRecordFields(LogEventEntity log) =>
	[
		log.Properties.GetValueOrDefault("DBRef", "#-1"),
		"Unknown",
		log.Properties.GetValueOrDefault("InternetProtocolAddress", "UNKNOWN"),
		log.Properties.GetValueOrDefault("HostName", "UNKNOWN"),
		log.Timestamp.ToUnixTimeSeconds().ToString(),
		log.Properties.GetValueOrDefault("DisconnectTime", "0"),
		log.Properties.GetValueOrDefault("DisconnectReason", ""),
		log.Properties.GetValueOrDefault("SSL", "0"),
		log.Properties.GetValueOrDefault("WebSocket", "0")
	];

	/// <summary>
	/// Whether a connection-log scan stopped because a glob gave out: it ran past the regex match
	/// timeout, or the evaluation ran out of its execution budget while one was being built.
	/// </summary>
	private static bool IsGlobCutShort(Exception ex)
		=> ex is RegexMatchTimeoutException or OperationCanceledException;

	/// <summary>Whether a connection-log entry passes connlog()'s filter and every one of its specs.</summary>
	private static bool ConnectionLogMatches(LogEventEntity log, string filter, List<(string type, string value)> specs)
		// & rather than All(): every spec is tested, as a glob that times out does so whatever came before it.
		=> specs.Where(spec => spec.type != "count")
			.Aggregate(ConnectionLogFilterMatches(log, filter), (matches, spec) => ConnectionLogSpecMatches(log, spec) & matches);

	private static bool ConnectionLogFilterMatches(LogEventEntity log, string filter)
		=> filter switch
		{
			"logged in" => log.Properties.GetValueOrDefault("NewState") == "LoggedIn",
			"not logged in" => log.Properties.GetValueOrDefault("NewState") != "LoggedIn",
			_ => !filter.StartsWith("#") || log.Properties.GetValueOrDefault("DBRef") == filter
		};

	private static bool ConnectionLogSpecMatches(LogEventEntity log, (string type, string value) spec)
		=> spec switch
		{
			("after", var value) when ArgHelpers.TryStrictInteger(value, out int afterTime)
				=> log.Timestamp > DateTimeOffset.FromUnixTimeSeconds(afterTime).DateTime,
			("before", var value) when ArgHelpers.TryStrictInteger(value, out int beforeTime)
				=> log.Timestamp < DateTimeOffset.FromUnixTimeSeconds(beforeTime).DateTime,
			("ip", var value)
				=> MushText.IsWildcardMatch(MarkupText.Plain(log.Properties.GetValueOrDefault("InternetProtocolAddress", "")), value),
			("hostname", var value)
				=> MushText.IsWildcardMatch(MarkupText.Plain(log.Properties.GetValueOrDefault("HostName", "")), value),
			_ => true
		};

	[SharpFunction(Name = "doing", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Doing(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		if (descriptor?.Ref is not { } playerRef
				|| await Mediator.Send(new GetObjectNodeQuery(playerRef)) is not AnySharpObject player)
		{
			return new CallState(string.Empty);
		}

		// get_doing (bsd.c:6237-6255): fetch_ufun_attrib with UFUN_IGNORE_PERMS, so @doing is inherited
		// (parents and ANCESTOR_PLAYER) and evaluated, whoever asks.
		return new CallState(await AttributeHelpers.EvaluateFormatAttribute(
			AttributeService, parser, executor, player, "DOING",
			new Dictionary<string, CallState>(), MarkupText.Empty));
	}

	[SharpFunction(Name = "host", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public ValueTask<CallState> HostName(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> DescriptorAddressAsync(parser, descriptor => descriptor.HostName);

	/// <summary>
	/// PennMUSH's <c>fun_hostname</c> and <c>fun_ipaddr</c> (<c>src/bsd.c</c>), which differ only in the
	/// field they read. Both find the descriptor with <c>lookup_desc</c> and then let only the player on
	/// it, or See_All, read it. PennMUSH answers every failure with a bare <c>#-1</c>; these say which
	/// failure it was where that gives nothing away (see "A failing function says why" in
	/// <c>help pennmush compatibility</c>).
	/// </summary>
	private async ValueTask<CallState> DescriptorAddressAsync(IMUSHCodeParser parser,
		Func<IConnectionService.ConnectionData, string> field)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var arg0 = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		// lookup_desc takes a descriptor only from a strict integer (src/bsd.c:6634); anything else,
		// a number past an int included, is a player name.
		if (ArgHelpers.TryStrictInteger(arg0, out int _))
		{
			// "No descriptor" and "not yours to see" are one answer: whether the descriptor exists is
			// itself the thing a caller without See_All must not learn.
			var descriptor = await LookupDescriptorAsync(parser, executor);
			return descriptor is not null && await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref)
				? new CallState(field(descriptor))
				: new CallState(ErrorMessages.Returns.NoSuchDescriptorOrPermissionDenied);
		}

		var maybeLocate = await LocateService.LocateConnectionTarget(parser, executor, executor, arg0);
		if (maybeLocate is not (AnySharpObject and SharpPlayer located))
		{
			return new CallState(maybeLocate is Error<string> error ? error.Value : ErrorMessages.Returns.NoSuchPlayer);
		}

		// Asked by name, the refusal comes before anything about the connection, so it does not say
		// whether the player is connected.
		if (!await ArgHelpers.CanReadDescriptorAsync(executor, located.Object.DBRef))
		{
			return PermissionRefusal.Needs(SeeAllScopes).Return;
		}

		var connection = await ArgHelpers.VisibleConnectionAsync(ConnectionService, executor, located.Object.DBRef);
		return connection is null
			? new CallState(ErrorMessages.Returns.NotConnected)
			: new CallState(field(connection));
	}

	/// <summary>
	/// Renders an idle duration. A player who is not connected, or whom the executor cannot see, is
	/// -1 — PennMUSH's sentinel, and not a duration, so precision does not apply to it.
	/// </summary>
	private static string FormatIdle(TimeSpan? idle, TimePrecision precision)
		=> idle is null
			? "-1"
			: TimePrecisions.Format((long)idle.Value.TotalMilliseconds, precision);

	/// <remarks>
	/// PennMUSH's idle() is a whole number of seconds, and idlesecs() is an alias for it, so the two
	/// must render the same value.
	/// </remarks>
	[SharpFunction(Name = "idle", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi,
		ParameterNames = ["object", "precision"])]
	public async ValueTask<CallState> IdleSeconds(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!TimePrecisions.TryParse(
					parser.CurrentState.ArgumentList.TryGet(1, out var precisionArg)
						? precisionArg.Message.ToPlainText()
						: null,
					out var precision))
		{
			return new CallState(ErrorMessages.Returns.InvalidPrecision);
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		return new CallState(FormatIdle(descriptor?.Idle, precision));
	}

	[SharpFunction(Name = "ipaddr", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public ValueTask<CallState> IpAddress(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> DescriptorAddressAsync(parser, descriptor => descriptor.InternetProtocolAddress);

	[SharpFunction(Name = "lports", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> ListPorts(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		if (await PermissionService.Check(executor, Requires.Any(SeeAllScopes)) is PermissionRefusal refused)
		{
			return refused.Return;
		}

		var viewer = executor;
		var status = "online";

		if (args.ContainsKey("0"))
		{
			var arg0 = args["0"].Message.ToPlainText();
			if (!string.IsNullOrWhiteSpace(arg0))
			{
				var maybeLocate = await LocateService.LocatePlayerAndNotifyIfInvalid(parser, executor, executor, arg0);
				if (maybeLocate is not (AnySharpObject and SharpPlayer located))
				{
					return new CallState(maybeLocate is Error<string> error ? error.Value : ErrorMessages.Returns.NoSuchPlayer);
				}

				viewer = located;
			}
		}

		if (args.ContainsKey("1"))
		{
			status = args["1"].Message.ToPlainText().ToLower();
			if (status != "all" && status != "online" && status != "offline")
			{
				return new CallState(ErrorMessages.Returns.InvalidSecondArgument);
			}
		}

		var viewerSeesAll = await viewer.IsSee_All();

		var visibleConnections = ConnectionService.GetAllNewestFirst()
			.Where(x => status == "all" ||
									(status == "online" && x.State == IConnectionService.ConnectionState.LoggedIn) ||
									(status == "offline" && x.State != IConnectionService.ConnectionState.LoggedIn))
			.Where(async (conn, _) => conn.Ref is null
				? viewerSeesAll
				: await Mediator.Send(new GetObjectNodeQuery(conn.Ref.Value)) is AnySharpObject connected
					&& await PermissionService.CanSee(viewer, connected))
			.Select(conn => conn.Handle);

		return new CallState(string.Join(" ", await visibleConnections.ToArrayAsync()));
	}

	/// <remarks>Under <c>mux_arguments</c>, one argument is TinyMUX's: true lists <see cref="MuxPortListAsync"/>.</remarks>
	[SharpFunction(Name = "lwho", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["flag"])]
	public async ValueTask<CallState> ListWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> parser.CurrentState.ArgumentsOrdered is { Count: 1 } args
			&& args["0"].Message.ToPlainText().Length > 0
			&& Compatibility(parser).MuxArguments
				? args["0"].Message.Truthy(parser) ? await MuxPortListAsync(parser) : await ListWhoCore(parser, objectIds: false, viewer: false)
				: await ListWhoCore(parser, objectIds: false);

	/// <summary>
	/// TinyMUX's <c>lwho(1)</c>: each logged-in connection as the player's dbref and its descriptor, <c>#12:5</c>.
	/// It needs the power to see every connection, hidden ones included.
	/// </summary>
	private async ValueTask<CallState> MuxPortListAsync(IMUSHCodeParser parser)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await PermissionService.Check(executor, Requires.Any(SeeAllScopes)) is PermissionRefusal refused)
		{
			return refused.Return;
		}

		var entries = ConnectionService.GetAllNewestFirst()
			.Where(x => x is { State: IConnectionService.ConnectionState.LoggedIn, Ref: not null, IsPresent: true })
			.Select(x => $"#{x.Ref!.Value.Number}:{x.Handle}");

		return new CallState(string.Join(" ", await entries.ToArrayAsync()));
	}

	[SharpFunction(Name = "lwhoid", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["flags"])]
	public async ValueTask<CallState> ListWhoObjectIds(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await ListWhoCore(parser, objectIds: true);

	/// <summary>
	/// lwho() and lwhoid(), which differ only in whether each entry is a bare <c>#N</c> or a full
	/// objid - PennMUSH runs both through one fun_lwho, keyed on <c>strchr(called_as, 'D')</c>
	/// (bsd.c:6528).
	/// </summary>
	/// <param name="viewer">Whether the first argument names the viewer; TinyMUX's <c>lwho(0)</c> names none.</param>
	private async ValueTask<CallState> ListWhoCore(IMUSHCodeParser parser, bool objectIds, bool viewer = true)
	{
		var args = viewer ? parser.CurrentState.ArgumentList : ArgumentList.Empty;
		// Arguments["0"] is always present (DefaultIfEmpty(CallState.Empty)) even for 0-arg calls, so it
		// arrives here as an empty string rather than as an absent key; ResolveWhoLookerAsync treats
		// blank as "no viewer named", which is the same thing.
		var arg0Raw = args.TryGetValue("0", out var arg0) ? arg0.Message.ToPlainText() : null;
		// Same for the status argument: PennMUSH's `if (nargs > 1 && args[1] && *args[1])` (bsd.c:6548)
		// treats an explicitly empty <status> as absent, so lwho(<viewer>,) means the "online" default
		// rather than "#-1 INVALID SECOND ARGUMENT".
		var arg1Raw = args.TryGetValue("1", out var arg1Value) ? arg1Value.Message.ToPlainText() : null;
		var arg1 = string.IsNullOrEmpty(arg1Raw)
			? ["online"]
			: arg1Raw.ToLower().Split(" ");

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var (looker, powered, lookerError) = await ResolveWhoLookerAsync(parser, executor, arg0Raw);
		if (lookerError is not null)
		{
			return lookerError;
		}

		if (arg1.Length > 1)
		{
			return ErrorMessages.Returns.InvalidSecondArgument;
		}

		var status = arg1[0];
		if (status is not ("online" or "offline" or "all"))
		{
			return ErrorMessages.Returns.InvalidSecondArgument;
		}

		// PennMUSH bsd.c:6561: only a powered caller may ask about anything but the online list.
		if (status != "online" && !powered)
		{
			return PermissionRefusal.Needs(SeeAllScopes).Return;
		}

		if (status == "online")
		{
			// The online list is exactly what the rest of the caller-scoped family already computes,
			// @hide gate included - lwho() and lwhoid() were the two members of it that still filtered
			// on the DARK flag alone, so a @hide'd (but undarkened) player stayed listed.
			var online = VisibleWhoPlayers(looker, powered)
				.Select(x => objectIds ? x.Object().DBRef.ToString() : $"#{x.Object().DBRef.Number}");

			return new CallState(string.Join(" ", await online.ToArrayAsync()));
		}

		// "offline"/"all" walk the connection list the way lports() does (bsd.c:6575), one entry per
		// connection and #-1 for one not logged in, so the two lists line up. Both are powered-only
		// (checked above), so no per-connection Hidden gate applies to them.
		var result = ConnectionService.GetAllNewestFirst()
			.Where(x => status == "all" || x.State != IConnectionService.ConnectionState.LoggedIn)
			.Select(async (x, cancellationToken) => x is { State: IConnectionService.ConnectionState.LoggedIn, Ref: { } dbref }
				? await ConnectedEntryAsync(dbref, objectIds, cancellationToken)
				: "#-1");

		return new CallState(string.Join(" ", await result.ToArrayAsync()));
	}

	/// <summary>
	/// A logged-in connection's lwho() entry: the bare <c>#N</c>, or for lwhoid() the player's full
	/// objid, looked up because the bound reference is a bare <c>#N</c> on some login paths.
	/// </summary>
	private async ValueTask<string> ConnectedEntryAsync(DBRef dbref, bool objectIds, CancellationToken cancellationToken)
		=> objectIds && await Mediator.Send(new GetObjectNodeQuery(dbref), cancellationToken) is AnySharpObject found
			? found.Object().DBRef.ToString()
			: $"#{dbref.Number}";

	/// <summary>
	/// PennMUSH's shared victim/privilege resolution for the caller-scoped WHO family (fun_lwho
	/// bsd.c:6532-6546, fun_nwho :6494-6506, fun_xwho :6438-6450): the optional first argument names
	/// the <em>viewer</em> whose visibility the answer is computed for, an unprivileged caller may
	/// only name itself, and the answer is then capped at the lower of the caller's and the viewer's
	/// Priv_Who.
	/// </summary>
	/// <remarks>
	/// The "may only name itself" half is what stops <c>lwho(&lt;wizard&gt;)</c> / <c>nwho(&lt;wizard&gt;)</c>
	/// from handing a mortal the privileged WHO list - @hide'd connections included - simply by naming
	/// someone privileged as the viewer.
	/// </remarks>
	private async ValueTask<(AnySharpObject Looker, bool Powered, CallState? Error)> ResolveWhoLookerAsync(
		IMUSHCodeParser parser, AnySharpObject executor, string? arg0Text)
	{
		var powered = await executor.IsSee_All();

		if (string.IsNullOrWhiteSpace(arg0Text))
		{
			return (executor, powered, null);
		}

		var maybeLocate =
			await LocateService.LocatePlayerAndNotifyIfInvalidWithCallState(parser, executor, executor, arg0Text);

		return maybeLocate switch
		{
			Error<CallState> error => (executor, powered, error.Value),
			AnySharpObject looker => await NamedLooker(looker)
		};

		async ValueTask<(AnySharpObject Looker, bool Powered, CallState? Error)> NamedLooker(AnySharpObject looker)
		{
			if (!powered && looker.Object().DBRef.Number != executor.Object().DBRef.Number)
			{
				return (executor, false, PermissionRefusal.Needs(SeeAllScopes).Return);
			}

			return (looker, powered && await looker.IsSee_All(), null);
		}
	}

	/// <summary>
	/// The mortal (public) WHO list, as <em>players</em>: never DARK, never portal-class, and
	/// independent of the caller.
	/// </summary>
	/// <remarks>
	/// The distinct step is load-bearing. <see cref="IConnectionService.GetAll"/> yields one row per
	/// open socket, so a player connected twice was listed twice — but help mwho defines mwho() as
	/// "exactly the same as lwho() used by a mortal", and lwho() walks the player table, so the
	/// connection-shaped answer disagreed with both its own documentation and its privileged twin.
	/// Everything downstream inherited the duplicate: nmwho() over-counted, and the portal's
	/// "Players online" tile — which reads this through the profile-handler's GET`ONLINE route —
	/// counted sockets while claiming to count people. Deduplicating before the object lookup also
	/// costs one query per player rather than one per connection. The per-connection view is what
	/// ports()/lports() and WHO are for.
	/// <para>
	/// On <see cref="DBRef.Number"/> and not on the whole <see cref="DBRef"/>: the bound reference
	/// is a bare <c>#N</c> on some login paths and a full <c>#N:creation</c> objid on others, and
	/// those two compare unequal, so a player holding one connection of each kind would still have
	/// been listed twice. Two live connections sharing a dbref number are the same player — the
	/// number cannot be reused while an object still holds it.
	/// </para>
	/// </remarks>
	private IAsyncEnumerable<AnySharpObject> MortalWhoPlayers() =>
		ExistingObjects(ConnectionService
				.GetAllNewestFirst()
				.Where(x => x.Ref is not null && x.State == IConnectionService.ConnectionState.LoggedIn
					&& x.IsPresent
					// @hide (per-connection Hidden, distinct from the DARK flag) must exclude a player from
					// this whole WHO family exactly as DARK always did - see WHO's own row filtering in
					// SocketCommands.cs for the same isHiddenRow = isDark || connection.IsHidden pattern.
					&& !x.IsHidden)
				.Select(x => x.Ref!.Value)
				.DistinctBy(x => x.Number))
			.Where(async (x, _) => !await x.HasFlag("DARK"));

	/// <summary>
	/// The caller-visible WHO list, as <em>players</em>: everyone logged in whom
	/// <paramref name="looker"/> can see. The counterpart to <see cref="MortalWhoPlayers"/> for the
	/// nwho()/xwho() family, and distinct for the same reason — help nwho documents it as
	/// <c>words(lwho(&lt;viewer&gt;))</c>, and lwho() lists each player once.
	/// </summary>
	private IAsyncEnumerable<AnySharpObject> VisibleWhoPlayers(AnySharpObject looker, bool powered) =>
		ExistingObjects(ConnectionService
				.GetAllNewestFirst()
				.Where(x => x.Ref is not null && x.State == IConnectionService.ConnectionState.LoggedIn
					// The portal's background session is someone reading the site, not playing, and a held
					// session has no one at the other end: neither is online.
					&& x.IsPresent)
				// @hide (per-connection Hidden, distinct from the DARK flag) must exclude a player from
				// this whole WHO family exactly as DARK always did, unless the caller is privileged -
				// PennMUSH's fun_nwho/fun_xwho: `if (!Hidden(d) || powered)` (bsd.c:6438,6503). `powered`
				// is the *pair's* Priv_Who, not the looker's alone (see ResolveWhoLookerAsync). See WHO's
				// own row filtering in SocketCommands.cs for the same
				// isHiddenRow = isDark || connection.IsHidden pattern.
				.Where(x => !x.IsHidden || powered)
				.Select(x => x.Ref!.Value)
				.DistinctBy(x => x.Number))
			.Where(async (x, _) => await PermissionService.CanSee(looker, x));

	/// <summary>
	/// The objects <paramref name="refs"/> name, skipping any that no longer exist: a connection can
	/// outlive the player behind it for the moment it takes to be dropped.
	/// </summary>
	private async IAsyncEnumerable<AnySharpObject> ExistingObjects(IAsyncEnumerable<DBRef> refs,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		await foreach (var dbref in refs.WithCancellation(cancellationToken))
		{
			if (await Mediator.Send(new GetObjectNodeQuery(dbref), cancellationToken) is AnySharpObject found)
			{
				yield return found;
			}
		}
	}

	[SharpFunction(Name = "mwho", MinArgs = 0, MaxArgs = 0, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = [])]
	public async ValueTask<CallState> MortalWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var nonHiddenPlayers = MortalWhoPlayers().Select(player => $"#{player.Object().DBRef.Number}");

		return new CallState(string.Join(" ", await nonHiddenPlayers.ToArrayAsync()));
	}

	[SharpFunction(Name = "mwhoid", MinArgs = 0, MaxArgs = 0, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = [])]
	public async ValueTask<CallState> MortalWhoObjectIds(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var nonHiddenPlayerObjIds = MortalWhoPlayers().Select(x => x.Object().DBRef);

		return new CallState(string.Join(" ", await nonHiddenPlayerObjIds.ToArrayAsync()));
	}

	[SharpFunction(Name = "nmwho", MinArgs = 0, MaxArgs = 0, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, ParameterNames = [])]
	public async ValueTask<CallState> NumberMortalWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var count = await MortalWhoPlayers().CountAsync();

		return new CallState(count.ToString(CultureInfo.InvariantCulture));
	}

	[SharpFunction(Name = "nwho", MinArgs = 0, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["flags"])]
	public async ValueTask<CallState> NumberWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		var (looker, powered, lookerError) = await ResolveWhoLookerAsync(
			parser, executor, args.TryGetValue("0", out var arg0) ? arg0.Message.ToPlainText() : null);
		if (lookerError is not null)
		{
			return lookerError;
		}

		var count = await VisibleWhoPlayers(looker, powered).CountAsync();

		return new CallState(count.ToString(CultureInfo.InvariantCulture));
	}

	[SharpFunction(Name = "pueblo", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Pueblo(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		return descriptor is null
			? new CallState(ErrorMessages.Returns.NotConnected)
			: new CallState(descriptor.Metadata.GetValueOrDefault("PUEBLO", "0"));
	}

	[SharpFunction(Name = "recv", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Received(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// fun_recv counts as an integer and fails as one: "-1" for a player who is not connected and for a
		// descriptor the caller may not read, with no "#-1" anywhere in it.
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		return descriptor is not null && await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref)
			? new CallState(descriptor.Metadata.GetValueOrDefault("RECV", "0"))
			: new CallState("-1");
	}

	[SharpFunction(Name = "sent", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Sent(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// fun_sent counts as an integer and fails as one: "-1" for a player who is not connected and for a
		// descriptor the caller may not read, with no "#-1" anywhere in it.
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		return descriptor is not null && await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref)
			? new CallState(descriptor.Metadata.GetValueOrDefault("SENT", "0"))
			: new CallState("-1");
	}

	/// <summary>
	/// The time zone the connection's client reported (NEW-ENVIRON <c>TZ</c>, or the web portal's browser zone), empty
	/// when it reported none. A SharpMUSH function, failing as <c>ssl()</c> does: no descriptor is
	/// <c>#-1 NOT CONNECTED</c>, one the caller may not read a permission error.
	/// </summary>
	[SharpFunction(Name = "clientzone", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> ClientZone(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		if (descriptor is null)
		{
			return new CallState(ErrorMessages.Returns.NotConnected);
		}

		return await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref)
			? new CallState(descriptor.Metadata.GetValueOrDefault(ConnectionTimeZone.Key, string.Empty))
			: PermissionRefusal.Needs(SeeAllScopes).Return;
	}

	[SharpFunction(Name = "ssl", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> SecureSocketLayer(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// fun_ssl separates the two failures where fun_hostname folds them: no descriptor is
		// "#-1 NOT CONNECTED", and a descriptor you may not read is a permission error. The boolean 0
		// means "connected, and not over TLS", which is a different fact.
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);

		if (descriptor is null)
		{
			return new CallState(ErrorMessages.Returns.NotConnected);
		}

		return await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref)
			? new CallState(descriptor.Metadata.GetValueOrDefault("SSL", "0"))
			: PermissionRefusal.Needs(SeeAllScopes).Return;
	}

	/// <remarks>TinyMUX reads everything between the parentheses as the one argument, commas included, so a call with
	/// several looks up their text joined by commas.</remarks>
	[SharpFunction(Name = "terminfo", MinArgs = 1, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["player"])]
	public async ValueTask<CallState> TerminalInformation(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var target = string.Join(',', parser.CurrentState.ArgumentsOrdered.Values.Select(argument => argument.Message.ToPlainText()));

		// fun_terminfo checks the argument before it looks anything up, and says so rather than
		// answering "unknown" — which would claim the descriptor exists and has no terminal type.
		if (string.IsNullOrEmpty(target))
		{
			return new CallState(ErrorMessages.Returns.FunctionRequiresOneArgument);
		}

		var descriptor = await ArgHelpers.LookupDescriptorAsync(parser, LocateService, ConnectionService, executor, target);

		// "unknown" is default_ttype — what a connected client with no terminal type is called. A
		// target that is not connected at all is a different answer.
		return descriptor is null
			? new CallState(ErrorMessages.Returns.NotConnected)
			: new CallState(BuildTermInfo(descriptor.Metadata,
				await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref),
				await ArgHelpers.ColorFlagsOfAsync(Mediator, descriptor.Ref)));
	}

	/// <summary>
	/// TinyMUX's <c>colordepth()</c>: the colour depth a connection is sent, by the scale TinyMUX uses. 0 for none
	/// (a plain or highlight-only connection), 4 for sixteen colours, 8 for 256 and 24 for full colour. It reads
	/// the connection the way <c>terminfo()</c> does, and only the player on it and See_All may ask.
	/// </summary>
	[SharpFunction(Name = "colordepth", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi,
		ParameterNames = ["player|port"])]
	public async ValueTask<CallState> ColorDepth(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var target = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var descriptor = await ArgHelpers.LookupDescriptorAsync(parser, LocateService, ConnectionService, executor, target);
		if (descriptor is null)
		{
			return new CallState(ErrorMessages.Returns.NotConnected);
		}

		if (!await ArgHelpers.CanReadDescriptorAsync(executor, descriptor.Ref))
		{
			return PermissionRefusal.Needs(SeeAllScopes).Return;
		}

		var style = TerminalCapabilityReader.ColorStyleFor(descriptor.Metadata,
			await ArgHelpers.ColorFlagsOfAsync(Mediator, descriptor.Ref));
		return new CallState(style switch
		{
			ColorStyles.Truecolor => "24",
			ColorStyles.Xterm256 => "8",
			ColorStyles.SixteenColor => "4",
			_ => "0"
		});
	}

	[SharpFunction(Name = "width", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Width(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await DescriptorDimensionAsync(parser, "WIDTH",
			ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 1, "78"));

	/// <summary>
	/// <c>fun_xwho</c>'s window (<c>src/bsd.c:6455-6466</c>): both numbers strict integers, or
	/// <c>#-1 ARGUMENT MUST BE INTEGER</c>; a start or a count below 1 is then out of range.
	/// </summary>
	private static bool TryWhoWindow(string startText, string countText, out int start, out int count)
	{
		count = 0;
		return ArgHelpers.TryStrictInteger(startText, out start) && ArgHelpers.TryStrictInteger(countText, out count);
	}

	[SharpFunction(Name = "xmwho", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["start", "count"])]
	public async ValueTask<CallState> NumberRangeMortalWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var arg0 = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var arg1 = parser.CurrentState.ArgumentList[1].Message.ToPlainText();

		if (!TryWhoWindow(arg0, arg1, out var start, out var count))
		{
			return new CallState(ErrorMessages.Returns.Integer);
		}

		if (start < 1 || count < 1)
		{
			return new CallState(ErrorMessages.Returns.ArgRange);
		}

		var allDbrefs = MortalWhoPlayers().Select(x => $"#{x.Object().DBRef.Number}");

		var result = allDbrefs.Skip(start - 1).Take(count);
		return new CallState(string.Join(" ", await result.ToArrayAsync()));
	}

	[SharpFunction(Name = "xmwhoid", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["flags"])]
	public async ValueTask<CallState> NumberRangeMortalWhoObjectId(IMUSHCodeParser parser,
		SharpFunctionAttribute _2)
	{
		var arg0 = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var arg1 = parser.CurrentState.ArgumentList[1].Message.ToPlainText();

		if (!TryWhoWindow(arg0, arg1, out var start, out var count))
		{
			return new CallState(ErrorMessages.Returns.Integer);
		}

		if (start < 1 || count < 1)
		{
			return new CallState(ErrorMessages.Returns.ArgRange);
		}

		var allObjIds = MortalWhoPlayers().Select(x => x.Object().DBRef);

		var result = allObjIds.Skip(start - 1).Take(count);
		return new CallState(string.Join(" ", await result.ToArrayAsync()));
	}

	[SharpFunction(Name = "xwho", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["flags"])]
	public async ValueTask<CallState> NumberRangeWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var looker = executor;
		var powered = await executor.IsSee_All();

		int start, count;

		if (args.Count == 3)
		{
			var (resolved, resolvedPowered, lookerError) =
				await ResolveWhoLookerAsync(parser, executor, args["0"].Message.ToPlainText());
			if (lookerError is not null)
			{
				return lookerError;
			}

			(looker, powered) = (resolved, resolvedPowered);

			if (!TryWhoWindow(args["1"].Message.ToPlainText(), args["2"].Message.ToPlainText(), out start, out count))
			{
				return new CallState(ErrorMessages.Returns.Integer);
			}
		}
		else
		{
			if (!TryWhoWindow(args["0"].Message.ToPlainText(), args["1"].Message.ToPlainText(), out start, out count))
			{
				return new CallState(ErrorMessages.Returns.Integer);
			}
		}

		if (start < 1 || count < 1)
		{
			return new CallState(ErrorMessages.Returns.ArgRange);
		}

		var allDbrefs = VisibleWhoPlayers(looker, powered).Select(x => $"#{x.Object().DBRef.Number}");

		var result = allDbrefs.Skip(start - 1).Take(count);
		return new CallState(string.Join(" ", await result.ToArrayAsync()));
	}

	[SharpFunction(Name = "xwhoid", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["flags"])]
	public async ValueTask<CallState> NumberRangeWhoObjectId(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var looker = executor;
		var powered = await executor.IsSee_All();

		int start, count;

		if (args.Count == 3)
		{
			var (resolved, resolvedPowered, lookerError) =
				await ResolveWhoLookerAsync(parser, executor, args["0"].Message.ToPlainText());
			if (lookerError is not null)
			{
				return lookerError;
			}

			(looker, powered) = (resolved, resolvedPowered);

			if (!TryWhoWindow(args["1"].Message.ToPlainText(), args["2"].Message.ToPlainText(), out start, out count))
			{
				return new CallState(ErrorMessages.Returns.Integer);
			}
		}
		else
		{
			if (!TryWhoWindow(args["0"].Message.ToPlainText(), args["1"].Message.ToPlainText(), out start, out count))
			{
				return new CallState(ErrorMessages.Returns.Integer);
			}
		}

		if (start < 1 || count < 1)
		{
			return new CallState(ErrorMessages.Returns.ArgRange);
		}

		var allObjIds = VisibleWhoPlayers(looker, powered).Select(x => x.Object().DBRef);

		var result = allObjIds.Skip(start - 1).Take(count);
		return new CallState(string.Join(" ", await result.ToArrayAsync()));
	}

	[SharpFunction(Name = "zmwho", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["zone"])]
	public async ValueTask<CallState> ZoneMortalWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await ZoneWhoCore(parser, mortal: true);

	[SharpFunction(Name = "zwho", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["zone", "viewer"])]
	public async ValueTask<CallState> ZoneWho(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> await ZoneWhoCore(parser, mortal: false);

	/// <summary>
	/// zwho() and zmwho(), which PennMUSH runs through one fun_zwho (bsd.c:6810) keyed on
	/// <c>called_as</c>: the connected players in locations @chzone'd to the named zone, gated by the
	/// viewer's visibility. zmwho() is the mortal-audience twin and is never powered, so it always
	/// drops @hide'd connections; zwho() drops them too unless the pair is privileged.
	/// </summary>
	/// <remarks>
	/// Both used to walk the whole player table and answer for players who were not connected at all -
	/// zmwho() gated only on the DARK flag and zwho() on nothing whatsoever, so an @hide'd player was
	/// listed by both. Routing them through <see cref="VisibleWhoPlayers"/> makes the connection list
	/// the source of truth, exactly as it already was for the mwho()/nwho()/xwho() families, and gives
	/// zwho() the <c>&lt;viewer&gt;</c> second argument that <c>help zwho</c> has always documented -
	/// it was being read as an output separator instead.
	/// </remarks>
	private async ValueTask<CallState> ZoneWhoCore(IMUSHCodeParser parser, bool mortal)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var arg0 = args["0"].Message.ToPlainText();

		var maybeZone = await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor, arg0, LocateFlags.All);
		if (maybeZone is not AnySharpObject zone)
		{
			return new CallState(maybeZone is Error<string> error ? error.Value : ErrorMessages.Returns.NoMatch);
		}

		var executorHasSeeAll = await executor.IsSee_All();
		// PennMUSH bsd.c:6815 - `powered = (strcmp(called_as, "ZMWHO") && Priv_Who(executor))`.
		var powered = !mortal && executorHasSeeAll;
		var viewer = executor;

		if (args.TryGetValue("1", out var arg1) && !string.IsNullOrWhiteSpace(arg1.Message.ToPlainText()))
		{
			// Only a powered caller may compute the answer for someone else (bsd.c:6822-6830), and the
			// answer is then capped at that viewer's own privilege (:6847).
			if (!powered)
			{
				return PermissionRefusal.Needs(SeeAllScopes).Return;
			}

			var maybeViewer = await LocateService.LocatePlayerAndNotifyIfInvalidWithCallState(
				parser, executor, executor, arg1.Message.ToPlainText());
			switch (maybeViewer)
			{
				case Error<CallState> error:
					return error.Value;
				case AnySharpObject named:
					viewer = named;
					break;
			}

			powered = await viewer.IsSee_All();
		}

		// The zone lock is waived for a privileged caller and otherwise evaluated as the viewer, not as
		// the caller (bsd.c:6832-6839).
		if (!executorHasSeeAll && !await LockService.Evaluate(LockType.Zone, zone, viewer))
		{
			return PermissionRefusal.Lock(zone, "Zone").Return;
		}

		var zoneNumber = zone.Object().DBRef.Number;

		var playersInZone = VisibleWhoPlayers(viewer, powered)
			.Where(async (player, _) =>
			{
				var location = await player.Where();
				return (await Mediator.ZonesOfAsync(location.WithExitOption())).Any(locationZone => locationZone.Object().DBRef.Number == zoneNumber);
			})
			.Select(player => $"#{player.Object().DBRef.Number}");

		return new CallState(string.Join(" ", await playersInZone.ToArrayAsync()));
	}

	[SharpFunction(Name = "ports", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Ports(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var arg0 = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		// fun_ports resolves its target exactly as lookup_desc's player half does — lookup_player, then
		// MAT_ABSOLUTE | MAT_PLAYER | MAT_ME | MAT_TYPE — so "me" works here too, and a name that
		// matches nothing is answered with an empty list rather than an error string or a message.
		var maybeLocate = await LocateService.LocateConnectionTarget(parser, executor, executor, arg0);
		if (maybeLocate is not (AnySharpObject and SharpPlayer target))
		{
			return CallState.Empty;
		}

		// The one thing fun_ports does say out loud, and it still returns nothing rather than "#-1":
		// reading someone else's descriptors needs Priv_Who.
		if (target.Object.DBRef != executor.Object().DBRef
			&& await PermissionService.Check(executor,
				Requires.Any(SeeAllScopes)) is PermissionRefusal refused)
		{
			await NotifyService.PermissionDenied(executor, refused);
			return CallState.Empty;
		}

		var handles = ConnectionService
			.Get(target.Object.DBRef)
			.Select(x => x.Handle);

		return new CallState(string.Join(" ", await handles.ToArrayAsync()));
	}

	/// <summary>
	/// PennMUSH's <c>fun_player</c> (<c>src/bsd.c</c>): who is on the connection <c>lookup_desc</c> finds.
	/// A descriptor number answers for See_All, or for the caller's own connection; a name answers when
	/// that player has a connection the caller can see. Every other case, and a connection still at the
	/// login screen, is <c>#-1</c>.
	/// </summary>
	[SharpFunction(Name = "player", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["descriptor"])]
	public async ValueTask<CallState> Player(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var descriptor = await LookupDescriptorAsync(parser, executor);
		return new CallState(descriptor?.Ref is { } who ? $"#{who.Number}" : ErrorMessages.Returns.Nothing);
	}

	[SharpFunction(Name = "height", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Height(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		// 24, not 78: fun_height's fallback is a screen's worth of rows, and only fun_width's is 78.
		=> await DescriptorDimensionAsync(parser, "HEIGHT",
			ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 1, "24"));

	[SharpFunction(Name = "hidden", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["object"])]
	public async ValueTask<CallState> Hidden(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var arg0 = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		var canSeeHidden = await executor.IsWizard() || await executor.IsRoyalty() ||
											 await executor.IsSee_All();

		// The exception in this family: hidden() names each of its three failures. Being told a
		// descriptor could not be found costs nothing, because only a caller who already has See_All gets
		// this far.
		if (!canSeeHidden)
		{
			return PermissionRefusal.Needs(SeeAllScopes).Return;
		}

		// fun_hidden asks for a descriptor only with a strict integer (src/bsd.c:6600).
		if (ArgHelpers.TryStrictInteger(arg0, out int port))
		{
			var data = ConnectionService.Get(port);
			if (data is null || data.Ref is null)
			{
				return new CallState(ErrorMessages.Returns.NoSuchDescriptor);
			}

			var isHidden = data.IsHidden
				|| (await Mediator.Send(new GetObjectNodeQuery(data.Ref.Value)) is AnySharpObject player && await player.HasFlag("DARK"));
			return new CallState(isHidden ? "1" : "0");
		}

		var maybeLocate = await LocateService.LocateConnectionTarget(parser, executor, executor, arg0);
		if (maybeLocate is not (AnySharpObject and SharpPlayer located))
		{
			return new CallState(maybeLocate is Error<string> error ? error.Value : ErrorMessages.Returns.NoSuchPlayer);
		}

		var isHiddenPlayer = await ConnectionService.IsPlayerHiddenAsync(located.Object.DBRef)
			|| await new AnySharpObject(located).HasFlag("DARK");
		return new CallState(isHiddenPlayer ? "1" : "0");
	}

	/// <inheritdoc cref="ArgHelpers.LookupDescriptorAsync"/>
	private ValueTask<IConnectionService.ConnectionData?> LookupDescriptorAsync(IMUSHCodeParser parser,
		AnySharpObject executor)
		=> ArgHelpers.LookupDescriptorAsync(parser, LocateService, ConnectionService, executor,
			parser.CurrentState.ArgumentList[0].Message.ToPlainText());

	/// <summary>
	/// PennMUSH's <c>fun_width</c> / <c>fun_height</c> (src/bsd.c), which are one function apart from
	/// the key they read and the fallback they end on:
	/// <code>
	/// if (!*args[0])                                    "#-1 FUNCTION REQUIRES ONE ARGUMENT"
	/// else if (lookup_desc(...) &amp;&amp; match->width > 0)     the dimension
	/// else if (args[1])                                 the caller's default
	/// else                                              78 / 24
	/// </code>
	/// Every failure after the argument check lands on the default: a name that matches nobody, a
	/// match who is not connected, and a descriptor whose dimension was never negotiated are one
	/// outcome. Answering "#-1 NO MATCH" instead — which is what routing this through the notifying
	/// locate produced — turns a formatting helper into an error string in the middle of a line, and
	/// said "I can't see that here." to the caller on the way.
	/// </summary>
	private async ValueTask<CallState> DescriptorDimensionAsync(
		IMUSHCodeParser parser, string key, MString defaultArg)
	{
		var target = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		if (string.IsNullOrEmpty(target))
		{
			return new CallState(ErrorMessages.Returns.FunctionRequiresOneArgument);
		}

		var connection = await LookupDescriptorAsync(parser,
			await parser.CurrentState.KnownExecutorObject(Mediator));

		// PennMUSH's "&& match->width > 0": a dimension of zero is one nobody has reported, so it takes
		// the default rather than being sent as a width of nothing.
		return connection?.Metadata.GetValueOrDefault(key) is { Length: > 0 } dimension && dimension != "0"
			? new CallState(dimension)
			: new CallState(defaultArg);
	}

	/// <summary>
	/// Builds terminal information string from connection metadata.
	/// </summary>
	/// <summary>
	/// PennMUSH <c>fun_terminfo</c> (src/bsd.c), whose privilege split is finer than "all or nothing":
	/// the client's own name, <c>telnet</c>, <c>gmcp</c>, <c>ssl</c>, <c>websocket</c> and
	/// <c>prompt_newlines</c> are behind <c>has_privs</c>, while <c>pueblo</c>, <c>stripaccents</c> and
	/// the colour style are emitted for anyone. An unprivileged caller gets <c>default_ttype</c> — the
	/// literal "unknown" here — in place of the name and the rest of the unprivileged tokens after it,
	/// rather than the bare word on its own.
	/// </summary>
	/// <param name="includeDetails">
	/// PennMUSH's <c>has_privs</c>: the caller is looking at their own descriptor, or has See_All.
	/// </param>
	private string BuildTermInfo(IReadOnlyDictionary<string, string> metadata, bool includeDetails,
		PlayerColorFlags? flags)
	{
		// The RFC 1091 terminal type, which is where PennMUSH gets the client name too — set by TTYPE
		// negotiation, by MSDP's TERMINAL_TYPE, or by hand with "@sockset terminaltype". The same key
		// SocketOptions reads, so SOCKSET and terminfo() cannot disagree about who the client is.
		var terminfo = new List<string>
		{
			includeDetails ? metadata.GetValueOrDefault("TerminalType", "unknown") : "unknown"
		};

		if (metadata.GetValueOrDefault("PUEBLO", "0") == "1")
		{
			terminfo.Add("pueblo");
		}

		// Not a PennMUSH token — PennMUSH has no MXP — but it says the same kind of thing about the
		// markup the connection renders as "pueblo" does, so it keeps that one's visibility.
		if (metadata.GetValueOrDefault("OUTPUT_FORMAT", "ansi") == "mxp")
		{
			terminfo.Add("mxp");
		}

		// Not a PennMUSH token either: the client said a screen reader reads it (MTTS SCREEN_READER, or the
		// portal's Screen reader mode), so softcode can leave out what only draws, such as a logo made of
		// characters. Shown to anyone, as "pueblo" is: it is how the output should be written, and the message
		// a connection is shown before it logs in is softcode that has no privilege over it.
		if (TerminalCapabilityReader.Read(metadata).ScreenReader)
		{
			terminfo.Add("screenreader");
		}

		if (includeDetails)
		{
			// Set once the client genuinely answers a telnet option, not merely because it arrived on
			// the telnet port — PennMUSH's CONN_TELNET means the same, and a raw socket cannot claim it.
			if (metadata.GetValueOrDefault("TELNET", "0") == "1")
			{
				terminfo.Add("telnet");
			}

			if (metadata.GetValueOrDefault("GMCP", "0") == "1")
			{
				terminfo.Add("gmcp");
			}

			if (metadata.GetValueOrDefault("SSL", "0") == "1")
			{
				terminfo.Add("ssl");
			}

			if (metadata.GetValueOrDefault("ConnectionType", "") == "websocket")
			{
				terminfo.Add("websocket");
			}

			if (metadata.GetValueOrDefault("PresenceClass", PresenceClasses.Play) == PresenceClasses.Portal)
			{
				terminfo.Add(PresenceClasses.Portal);
			}

			if (metadata.GetValueOrDefault("PROMPT_NEWLINES", "0") == "1")
			{
				terminfo.Add("prompt_newlines");
			}
		}

		if (metadata.GetValueOrDefault("STRIPACCENTS", "0") == "1")
		{
			terminfo.Add("stripaccents");
		}

		// Not PennMUSH tokens: what the connection is sent beyond colour, read the way the renderer reads
		// it, so softcode can tell whether a link is clickable or a picture is drawn. Nothing when neither.
		var features = TerminalFeatureReader.For(metadata);
		if (features.HasFlag(TerminalFeatures.Hyperlinks)) terminfo.Add("hyperlinks");
		if (features.HasFlag(TerminalFeatures.CommandLinks)) terminfo.Add("commandlinks");
		if (TerminalFeatureReader.GraphicsName(features) is var graphics && graphics != TerminalGraphics.Off) terminfo.Add(graphics);
		if (features.HasFlag(TerminalFeatures.MovingPictures)) terminfo.Add("animation");

		// "One of the color styles shown in [colorstyle] will also be included" — always one, so a
		// client that pinned nothing still reports what it is being rendered at. An explicit
		// "SOCKSET colorstyle" wins; otherwise it is read back out of the client's own MTTS claims.
		terminfo.Add(TerminalCapabilityReader.ColorStyleFor(metadata, flags));

		return string.Join(" ", terminfo);
	}

	[SharpFunction(Name = "IDLESECS", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi,
		ParameterNames = ["player", "precision"])]
	public async ValueTask<CallState> IdleSecs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// Note: the parser always injects Arguments["0"] = CallState.Empty via DefaultIfEmpty,
		// so ContainsKey("0") is always true. Check for a non-empty value instead.
		var arg0 = parser.CurrentState.ArgumentList.TryGet(0, out var arg0State)
			? arg0State.Message.ToPlainText()
			: null;

		if (!string.IsNullOrEmpty(arg0))
		{
			return await IdleSeconds(parser, _2);
		}

		if (!TimePrecisions.TryParse(
					parser.CurrentState.ArgumentList.TryGet(1, out var precisionArg)
						? precisionArg.Message.ToPlainText()
						: null,
					out var precision))
		{
			return new CallState(ErrorMessages.Returns.InvalidPrecision);
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);

		// Connections with no known idle time are filtered out rather than mapped to -1: mixed in,
		// the sentinel wins the Min() and one unavailable connection hides every real idle time.
		var data = ConnectionService.Get(executor.Object().DBRef);
		var idleMilliseconds = await data
			.Where(x => x.Idle is not null)
			.Select(x => (long)x.Idle!.Value.TotalMilliseconds)
			.DefaultIfEmpty(-1L)
			.MinAsync();

		return new CallState(idleMilliseconds < 0
			? "-1"
			: TimePrecisions.Format(idleMilliseconds, precision));
	}

	/// <remarks>
	/// PennMUSH's <c>fun_checkpass</c> resolves its first argument with <c>lookup_player</c>, so a name
	/// works as well as a dbref; resolving it with a dbref parse alone answered
	/// <c>#-1 NO SUCH PLAYER</c> for every call that named a player.
	/// </remarks>
	[SharpFunction(Name = "checkpass", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		Restrict = [PortalPermission.PlayersModerate],
		ParameterNames = ["player", "password"])]
	public async ValueTask<CallState> Checkpass(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var target = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		return await LocateService.LocatePlayerAndNotifyIfInvalidWithCallStateFunction(
			parser, executor, executor, target,
			player => ValueTask.FromResult<CallState>(
				PasswordService.PasswordIsValid(
					parser.CurrentState.ArgumentList[1].Message.ToPlainText(),
					player.PasswordHash)
					? "1"
					: "0"));
	}
}