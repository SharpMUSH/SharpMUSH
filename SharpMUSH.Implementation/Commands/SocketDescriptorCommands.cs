using Microsoft.Extensions.Logging;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using TerminalFeatures = MarkupString.Ansi.TerminalFeatures;
using TerminalProfile = MarkupString.Ansi.TerminalProfile;
using SharpMUSH.Messaging.Messages;
using System.Globalization;
using System.Buffers;
using SharpMUSH.Library.Models;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

/// <summary>
/// The descriptor-scoped half of PennMUSH's socket command set — the commands
/// <c>src/bsd.c do_command()</c> answers <i>before</i> it branches on <c>d-&gt;connected</c>, so each
/// of them works identically at the connect screen and in game. That placement is the whole point:
/// a crawler bot sends <c>MSSP-REQUEST</c> without logging in, and a logged-in player still expects
/// <c>SCREENWIDTH</c> to reach their own descriptor rather than an object's.
///
/// <para>
/// Every command here therefore carries <see cref="CommandBehavior.SOCKET"/>, which
/// <c>CommandDispatcher.DispatchAsync</c> dispatches by exact name for any handle, logged in
/// or not, and which keeps them out of the in-game abbreviation trie.
/// </para>
/// </summary>
public partial class Commands
{
	/// <summary>PennMUSH <c>INFO_VERSION</c> (hdrs/conf.h) — the version of the INFO reply format.</summary>
	private const string InfoVersion = "1.1";

	/// <summary>
	/// The connection that typed the command. Socket commands act on their own descriptor, never on
	/// "the executor's first connection": a player with two clients open must be able to set the
	/// screen width of the one they are typing into.
	/// </summary>
	private IConnectionService.ConnectionData? CurrentConnection(IMUSHCodeParser parser)
		=> parser.CurrentState.Handle is { } handle ? ConnectionService.Get(handle) : null;

	/// <summary>
	/// The single unparsed argument of a <c>SOCKET | NoParse</c> command: everything after the
	/// command word. PennMUSH reads these with <c>strncmp</c> and then takes the remainder verbatim,
	/// so no evaluation, splitting or trimming happens on the way in.
	/// </summary>
	private string SocketArgument(IMUSHCodeParser parser)
		=> parser.CurrentState.ArgumentList.TryGet(0, out var arg)
			? arg.Message.ToPlainText()
			: string.Empty;

	/// <summary>
	/// PennMUSH <c>show_tm()</c> (src/strutil.c): <c>asctime()</c> without its trailing newline, with
	/// the day-of-month zero-padded rather than space-padded.
	/// </summary>
	private string ShowTime(DateTimeOffset when)
		=> when.ToLocalTime().ToString("ddd MMM dd HH:mm:ss yyyy", CultureInfo.InvariantCulture);

	/// <summary>PennMUSH <c>count_players()</c> (src/bsd.c); see <see cref="ConnectedPlayers"/>.</summary>
	private ValueTask<int> CountPlayers()
		=> ConnectedPlayers.CountAsync(ConnectionService, Mediator, Configuration.CurrentValue.Cosmetic.CountAll);

	/// <summary>
	/// <c>INFO</c> — PennMUSH <c>dump_info()</c> (src/bsd.c). A fixed, machine-readable block that
	/// MUD listing bots scrape; the field order and the <c>### Begin/End INFO</c> sentinels are part
	/// of the contract, so they are reproduced literally rather than prettified.
	/// </summary>
	[SharpCommand(Name = "INFO", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Info(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var net = Configuration.CurrentValue.Net;
		var uptime = await ObjectDataService.GetExpandedServerDataAsync<UptimeData>();
		var size = await Mediator.Send(new GetObjectCountQuery());

		// PennMUSH prints "Address:" unconditionally, even when mud_url is unset — unlike @version,
		// which omits the line. The block is a fixed-shape record for bots, so a field never vanishes.
		var lines = new[]
		{
			$"### Begin INFO {InfoVersion}",
			$"Name: {net.MudName}",
			$"Address: {net.MudUrl}",
			$"Uptime: {ShowTime(uptime?.StartTime ?? DateTimeOffset.UtcNow)}",
			$"Connected: {await CountPlayers()}",
			$"Size: {size}",
			$"Version: SharpMUSH {Implementation.Generated.VersionInfo.SharpMUSHVersion}",
			"### End INFO"
		};

		await NotifyService.Notify(parser.CurrentState.Handle!.Value, string.Join("\n", lines));

		return new None();
	}

	/// <summary>
	/// <c>MSSP-REQUEST</c> — PennMUSH <c>report_mssp()</c> (src/bsd.c) in its descriptor form: the
	/// same report the MSSP telnet option carries (<see cref="IMsspReportService"/>), as plain
	/// tab-separated text for crawlers that never negotiate telnet.
	/// </summary>
	[SharpCommand(Name = "MSSP-REQUEST", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> MsspRequest(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		// Leading blank line and tab separators are PennMUSH's, and the MSSP spec's. A variable with
		// several values repeats its name on one line per value, the default last.
		var lines = new List<string> { string.Empty, "MSSP-REPLY-START" };

		foreach (var variable in await MsspReport.BuildAsync())
		{
			lines.AddRange(variable.Values.Select(value => $"{variable.Name}\t{value}"));
		}

		// Deliberate divergence. PennMUSH nests the terminator inside `if (mssp)`, so a game with no
		// admin-defined mssp entries answers MSSP-REQUEST with a reply that never ends — a crawler
		// reading until MSSP-REPLY-END waits for a sentinel that is not coming. The terminator is
		// unconditional here; the spec requires it.
		lines.Add("MSSP-REPLY-END");

		await NotifyService.Notify(parser.CurrentState.Handle!.Value, string.Join("\n", lines));

		return new None();
	}

	/// <summary>
	/// <c>VERSION</c> — a deliberate divergence from PennMUSH, which has no bare <c>VERSION</c> socket
	/// command (only <c>@version</c>). Crawlers and players arriving from MUX-family servers type it
	/// unprefixed, and answering costs nothing that <c>INFO</c> does not already publish, so it is
	/// accepted here and reports the same lines <c>@version</c> does.
	/// </summary>
	[SharpCommand(Name = "VERSION", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> SocketVersion(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var net = Configuration.CurrentValue.Net;
		var uptime = await ObjectDataService.GetExpandedServerDataAsync<UptimeData>();

		var lines = new List<string> { $"You are connected to {net.MudName}" };

		// Same omission rule as @version (PennMUSH do_version, src/version.c): an unset mud_url means
		// the game publishes no address, which is not the same fact as "the address is unknown".
		if (!string.IsNullOrWhiteSpace(net.MudUrl))
		{
			lines.Add($"Address: {net.MudUrl}");
		}

		if (uptime is not null)
		{
			lines.Add($"Last restarted: {ShowTime(uptime.LastRebootTime)}");
		}

		lines.Add(Implementation.Generated.VersionInfo.Version);

		await NotifyService.Notify(parser.CurrentState.Handle!.Value, string.Join("\n", lines));

		return new None();
	}

	/// <summary>
	/// <c>IDLE</c> — PennMUSH's anti-timeout no-op (src/bsd.c). Two details are load-bearing: any text
	/// after the command word is echoed straight back (one separating space consumed), and the
	/// command deliberately does <b>not</b> refresh the idle timer or bump the command count, because
	/// <c>do_command</c> handles IDLE above the lines that do. <c>CommandDispatcher.DispatchAsync</c> already carves
	/// IDLE out of both counters, so this only has to perform the echo.
	/// </summary>
	[SharpCommand(Name = "IDLE", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 1, ParameterNames = ["echo"])]
	public async ValueTask<Option<CallState>> Idle(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var echo = SocketArgument(parser);

		if (!string.IsNullOrEmpty(echo))
		{
			await NotifyService.Notify(parser.CurrentState.Handle!.Value, echo);
		}

		return new None();
	}

	/// <summary>
	/// <c>SCREENWIDTH &lt;columns&gt;</c> — PennMUSH sets <c>d-&gt;width</c> from the argument and says
	/// nothing back. It is the manual counterpart to the NAWS telnet option, which writes the same
	/// <c>WIDTH</c> value from the client side.
	/// </summary>
	[SharpCommand(Name = "SCREENWIDTH", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 1, ParameterNames = ["columns"])]
	public ValueTask<Option<CallState>> ScreenWidth(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> SetScreenDimension(parser, "WIDTH");

	/// <summary>
	/// <c>SCREENHEIGHT &lt;rows&gt;</c> — the <c>d-&gt;height</c> counterpart of <see cref="ScreenWidth"/>.
	/// </summary>
	[SharpCommand(Name = "SCREENHEIGHT", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 1, ParameterNames = ["rows"])]
	public ValueTask<Option<CallState>> ScreenHeight(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> SetScreenDimension(parser, "HEIGHT");

	private ValueTask<Option<CallState>> SetScreenDimension(IMUSHCodeParser parser, string key)
	{
		// PennMUSH parse_integer() on a non-numeric argument yields 0, and the descriptor is set to it
		// silently. Storing the parsed value rather than the raw text keeps the metadata key in the
		// shape NAWS writes it, so readers never have to cope with two encodings of the same fact.
		var value = int.TryParse(SocketArgument(parser).Trim(), NumberStyles.Integer,
			CultureInfo.InvariantCulture, out var parsed)
			? parsed
			: 0;

		ConnectionService.Update(parser.CurrentState.Handle!.Value, key, value.ToString(CultureInfo.InvariantCulture));

		return ValueTask.FromResult<Option<CallState>>(new None());
	}

	/// <summary>
	/// <c>PROMPT_NEWLINES &lt;0|1&gt;</c> — whether a newline follows a prompt on this descriptor
	/// (PennMUSH <c>CONN_PROMPT_NEWLINES</c>). Silent, like the SCREEN* pair.
	/// </summary>
	[SharpCommand(Name = "PROMPT_NEWLINES", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 1, ParameterNames = ["enabled"])]
	public ValueTask<Option<CallState>> PromptNewlines(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var enabled = int.TryParse(SocketArgument(parser).Trim(), NumberStyles.Integer,
			CultureInfo.InvariantCulture, out var parsed) && parsed != 0;

		ConnectionService.Update(parser.CurrentState.Handle!.Value,
			SocketOptions.PromptNewlinesKey, enabled ? "1" : "0");

		return ValueTask.FromResult<Option<CallState>>(new None());
	}

	/// <summary>
	/// <c>LOGOUT</c> — PennMUSH <c>logout_sock()</c> (src/bsd.c). Leaves the character but keeps the
	/// socket: the player is returned to the connect screen and can log in again, or as someone else,
	/// without reconnecting. That is the whole distinction from QUIT, which takes the socket with it.
	///
	/// <para>
	/// The descriptor is deliberately left looking new — PennMUSH clears <c>output_prefix</c>,
	/// <c>output_suffix</c>, the command count and the hide flag, then calls the same
	/// <c>welcome_user</c> a fresh connection gets. A screen-scraping client's OUTPUTPREFIX surviving
	/// into someone else's session would be a leak between two logins on one socket.
	/// </para>
	/// </summary>
	[SharpCommand(Name = "LOGOUT", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Logout(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var handle = parser.CurrentState.Handle!.Value;
		var connection = CurrentConnection(parser);

		if (connection is null)
		{
			return new None();
		}

		// PennMUSH logs "Logout, never connected. <Connection not dropped>" and does nothing else: at
		// the connect screen there is no session to end, and the socket must not be disturbed.
		if (connection.Ref is null)
		{
			Logger?.LogInformation("Logout on handle {Handle}, never connected. <Connection not dropped>", handle);
			return new None();
		}

		// disconnect_player dumps the quit file for a logout exactly as it does for a quit.
		var leaving = await Mediator.Send(new GetObjectNodeQuery(connection.Ref.Value)) is AnySharpObject who ? who : null;
		if (await MessageService.RenderAsync(GameMessage.Quit, handle, leaving) is MString quitText)
		{
			await NotifyService.Notify(handle, quitText);
		}

		// Cleared before the unbind so the connect screen, which the state change sends, is not itself
		// wrapped in the departing player's OUTPUTPREFIX.
		connection.Metadata.TryRemove("OutputPrefix", out _);
		connection.Metadata.TryRemove("OutputSuffix", out _);
		// The session's commands join TOTCMDS now, while the count is still the session's own.
		try
		{
			await TotalCommands.AddSessionAsync(Mediator, connection.Ref.Value, connection.CommandCount);
		}
		catch (Exception ex)
		{
			Logger?.LogError(ex, "Error adding the session's commands to TOTCMDS for {Player}", connection.Ref);
		}
		connection.Metadata["CommandCount"] = "0";

		await ConnectionService.Unbind(handle);

		Logger?.LogInformation("Logout by {Player} on handle {Handle} <Connection not dropped>",
			connection.Ref, handle);

		return new None();
	}

	/// <summary>
	/// <c>SOCKSET [&lt;option&gt;=&lt;value&gt;]</c> — PennMUSH <c>sockset_wrapper()</c> (src/bsd.c).
	/// With no argument it reports the descriptor's settings; with <c>option=value</c> it sets one and
	/// echoes the result; with an argument but no <c>=</c> it complains. The wizard-only
	/// <c>@sockset</c> reaches the same engine against another descriptor.
	/// </summary>
	[SharpCommand(Name = "SOCKSET", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse,
		MinArgs = 0, MaxArgs = 1, ParameterNames = ["option"])]
	public async ValueTask<Option<CallState>> Sockset(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var handle = parser.CurrentState.Handle!.Value;
		var connection = CurrentConnection(parser);

		if (connection is null)
		{
			await NotifyService.NotifyLocalized(handle, nameof(ErrorMessages.Notifications.SocksetNotConnected));
			return new None();
		}

		var argument = SocketArgument(parser).TrimStart();

		if (argument.Length == 0)
		{
			await NotifyService.Notify(handle, SocketOptions.Show(HouseLook.Look, connection,
				await ArgHelpers.ColorFlagsOfAsync(Mediator, connection.Ref)));
			return new None();
		}

		var separator = argument.IndexOf('=');
		if (separator < 0)
		{
			await NotifyService.NotifyLocalized(handle, nameof(ErrorMessages.Notifications.SocksetNeedsOptionAndValue));
			return new None();
		}

		var result = SocketOptions.Set(connection, argument[..separator], argument[(separator + 1)..]);
		await NotifyService.NotifyLocalized(handle, result.Key, result.Arguments);
		await PublishSocketPinsAsync(connection, result.Probe, result.Pueblo, result.Telnet);

		return new None();
	}

	/// <summary>
	/// A colour-style or terminal-feature pin changes nothing until the socket owner knows about it — that
	/// process, not this one, renders output. The values are read back off the descriptor rather than out
	/// of the <see cref="SocketOptions.SocksetResult"/>, which carries the message and not the setting, so
	/// this stays correct for any option name that ends up writing the keys.
	/// </summary>
	/// <param name="probe">Also have the socket owner ask the terminal what it can draw.</param>
	/// <param name="pueblo">Also tell the socket owner the Pueblo flag, which was set.</param>
	/// <param name="telnet">Also tell the socket owner the telnet flag, which was set.</param>
	private async ValueTask PublishSocketPinsAsync(IConnectionService.ConnectionData connection, bool probe,
		bool pueblo = false, bool telnet = false)
	{
		if (MessageBus is null)
		{
			return;
		}

		// Absent means "auto": the flags and the negotiated terminal decide again.
		await MessageBus.Publish(new UpdateColorStyleMessage(connection.Handle,
			connection.Metadata.GetValueOrDefault(SocketOptions.ColorStyleKey)));
		await MessageBus.Publish(new UpdateTerminalFeaturesMessage(connection.Handle, TerminalPins.Of(connection.Metadata)));

		if (probe)
		{
			await MessageBus.Publish(new ProbeTerminalMessage(connection.Handle));
		}

		// Only when set: a connection that negotiated neither flag still speaks telnet and may still be MXP, and
		// telling the socket owner "off" for an option nobody touched would change how it is written.
		if (pueblo)
		{
			await MessageBus.Publish(new UpdatePuebloModeMessage(connection.Handle,
				connection.Metadata.GetValueOrDefault(SocketOptions.PuebloKey) == "1"));
		}

		if (telnet)
		{
			await MessageBus.Publish(new UpdateTelnetModeMessage(connection.Handle,
				connection.Metadata.GetValueOrDefault(SocketOptions.TelnetKey) == "1"));
		}
	}

	/// <summary>
	/// <c>SCREENREADER [on|off|auto]</c> — the MUD convention for telling the game a screen reader reads this
	/// connection, for a client with no MTTS option to say so. Bare, it turns the mode on; <c>auto</c> goes back
	/// to what the client said. A socket command, so it answers at the connect screen too, and the same
	/// setting as <c>SOCKSET screenreader=...</c>.
	/// </summary>
	[SharpCommand(Name = "SCREENREADER", Switches = [], Behavior = CB.SOCKET | CB.NoParse, MinArgs = 0, MaxArgs = 0, ParameterNames = ["setting"])]
	public async ValueTask<Option<CallState>> ScreenReader(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var connection = CurrentConnection(parser);
		if (connection is null)
		{
			return new None();
		}

		var setting = SocketArgument(parser).Trim();
		var result = SocketOptions.Set(connection, "SCREENREADER", setting.Length == 0 ? "on" : setting);
		await NotifyService.NotifyLocalized(connection.Handle, result.Key, result.Arguments);
		await PublishSocketPinsAsync(connection, result.Probe, result.Pueblo, result.Telnet);

		return new None();
	}

	/// <summary>
	/// <c>@sockset [&lt;descriptor&gt;]=&lt;option&gt;,&lt;value&gt;[,&lt;option&gt;,&lt;value&gt;…]</c> —
	/// PennMUSH <c>cmd_sockset</c> (src/cmds.c). The in-game face of the same option engine the
	/// <c>SOCKSET</c> socket command drives, with a descriptor argument so a wizard can adjust someone
	/// else's connection.
	///
	/// <para>
	/// Not wizard-only: PennMUSH lets anyone read and set options on their <i>own</i> descriptor here,
	/// and only requires privilege to reach another player's. Refusing mortals outright, as this
	/// command used to, made <c>@sockset</c> useless for the people it is mostly for.
	/// </para>
	/// </summary>
	[SharpCommand(Name = "@SOCKSET", Switches = [], Behavior = CB.Default | CB.EqSplit | CB.NoGagged | CB.RSArgs,
		MinArgs = 0, MaxArgs = 0, ParameterNames = ["socket", "option", "value"])]
	public async ValueTask<Option<CallState>> SocketSet(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentsOrdered;
		var isWizard = await executor.IsWizard();

		var descriptorArg = args.TryGetValue("0", out var arg0) ? arg0.Message.ToPlainText().Trim() ?? string.Empty : string.Empty;

		var target = await ResolveSocksetTarget(parser, executor, descriptorArg, isWizard);
		if (target is null)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.SocksetInvalidDescriptor), executor);
			return new CallState(ErrorMessages.Returns.NotFound);
		}

		// PennMUSH compares *player* identity here, not descriptor identity: a player with two clients
		// open may @sockset either of their own connections. Only reaching someone else's needs wizard.
		var isOwnDescriptor = target.Ref == executor.Object().DBRef;

		if (!isOwnDescriptor && !isWizard)
		{
			return await NotifyService.PermissionDeniedNeeds(executor, PortalPermission.GameWizard);
		}

		// PennMUSH walks args_right in (option, value) pairs starting at index 1, so the right-hand
		// side is "OPTION,VALUE" — not "OPTION=VALUE" — and several pairs may be set in one command.
		var pairs = args.Where(kv => kv.Key != "0")
			.OrderBy(kv => int.Parse(kv.Key))
			.Select(kv => kv.Value.Message.ToPlainText())
			.ToArray();

		if (pairs.Length == 0)
		{
			await NotifyService.Notify(executor, SocketOptions.Show(HouseLook.Look, target,
				await ArgHelpers.ColorFlagsOfAsync(Mediator, target.Ref)), executor);
			return CallState.Empty;
		}

		var (probe, pueblo, telnet) = (false, false, false);
		for (var i = 0; i + 1 < pairs.Length; i += 2)
		{
			var result = SocketOptions.Set(target, pairs[i], pairs[i + 1]);
			await NotifyService.NotifyLocalized(executor, result.Key, result.Arguments);
			probe |= result.Probe;
			pueblo |= result.Pueblo;
			telnet |= result.Telnet;
		}

		// Once, after the whole run: several pairs may be set in one command, and only the descriptor's
		// final state is worth telling the socket owner about.
		await PublishSocketPinsAsync(target, probe, pueblo, telnet);

		// An odd trailing element means the last option arrived without a value; PennMUSH answers the
		// same way it answers an empty option name.
		if (pairs.Length % 2 != 0)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.SocksetSetWhatOption), executor);
		}

		return CallState.Empty;
	}

	/// <summary>
	/// PennMUSH <c>lookup_desc()</c> (src/bsd.c): an empty argument means "the descriptor I am on", a
	/// number means that descriptor, and anything else is a player name whose least-idle connection is
	/// used.
	///
	/// <para>
	/// A descriptor number resolves for an unprivileged executor only when the descriptor is theirs.
	/// PennMUSH returns NULL otherwise, so the caller reports "Invalid descriptor." rather than a
	/// permission error: refusing by permission would tell a mortal which handle numbers are live.
	/// </para>
	/// </summary>
	private async ValueTask<IConnectionService.ConnectionData?> ResolveSocksetTarget(
		IMUSHCodeParser parser, AnySharpObject executor, string descriptorArg, bool isWizard)
	{
		if (descriptorArg.Length == 0)
		{
			return CurrentConnection(parser) ?? await LeastIdleConnection(executor.Object().DBRef);
		}

		if (long.TryParse(descriptorArg, out var handle))
		{
			var connection = ConnectionService.Get(handle);

			return connection is not null && (isWizard || connection.Ref == executor.Object().DBRef)
				? connection
				: null;
		}

		var player = await Mediator.CreateStream(new GetPlayerQuery(descriptorArg)).FirstOrDefaultAsync();
		if (player is null) return null;

		var playerRef = new DBRef(player.Object.Key, player.Object.CreationTime);

		return isWizard || playerRef == executor.Object().DBRef
			? await LeastIdleConnection(playerRef)
			: null;
	}

	/// <inheritdoc cref="ArgHelpers.LeastIdleConnectionAsync"/>
	private ValueTask<IConnectionService.ConnectionData?> LeastIdleConnection(DBRef who)
		=> ArgHelpers.LeastIdleConnectionAsync(ConnectionService, who);

	/// <summary>
	/// <c>OUTPUTPREFIX &lt;text&gt;</c> — PennMUSH src/bsd.c, <c>set_userstring(&amp;d-&gt;output_prefix, ...)</c>.
	/// A descriptor setting, not a player one: it is handled above the <c>d-&gt;connected</c> branch in
	/// <c>do_command</c>, so it answers at the connect screen too, and it applies to the socket that
	/// typed it rather than to whichever of the player's clients happens to be listed first.
	/// PennMUSH says nothing back — robot clients set this on every command and would drown in
	/// acknowledgements — so the confirmation lives only on <c>SOCKSET OUTPUTPREFIX=...</c>.
	/// </summary>
	[SharpCommand(Name = "OUTPUTPREFIX", Switches = [], Behavior = CB.SOCKET | CB.NoParse, MinArgs = 0, MaxArgs = 0, ParameterNames = ["prefix"])]
	public ValueTask<Option<CallState>> OutputPrefix(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> SetUserString(parser, "OutputPrefix");

	/// <summary>
	/// <c>OUTPUTSUFFIX &lt;text&gt;</c> — the trailing counterpart of <see cref="OutputPrefix"/>, and
	/// silent for the same reason.
	/// </summary>
	[SharpCommand(Name = "OUTPUTSUFFIX", Switches = [], Behavior = CB.SOCKET | CB.NoParse, MinArgs = 0, MaxArgs = 0, ParameterNames = ["suffix"])]
	public ValueTask<Option<CallState>> OutputSuffix(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> SetUserString(parser, "OutputSuffix");

	/// <summary>
	/// PennMUSH <c>set_userstring()</c> (src/bsd.c): leading whitespace is skipped, an otherwise empty
	/// value clears the setting, and trailing whitespace is kept — a prefix of <c>"&gt;&gt; "</c> is a
	/// legitimate thing to ask for.
	/// </summary>
	private ValueTask<Option<CallState>> SetUserString(IMUSHCodeParser parser, string key)
	{
		var connection = CurrentConnection(parser);
		if (connection is null)
		{
			return ValueTask.FromResult<Option<CallState>>(new None());
		}

		var value = ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 0, MarkupText.Empty)
			.ToPlainText().TrimStart();

		if (string.IsNullOrEmpty(value))
		{
			connection.Metadata.TryRemove(key, out _);
		}
		else
		{
			connection.Metadata[key] = value;
		}

		return ValueTask.FromResult<Option<CallState>>(new None());
	}

	/// <summary>
	/// @locale [locale]
	/// With no argument: displays the executor's current locale.
	/// With an empty argument (@locale =): clears the locale back to the server default ("en").
	/// With a non-empty argument: validates and sets the locale for the current session and persists it
	/// as the LOCALE attribute on the player object.
	/// Locale strings are BCP-47 tags (e.g. "en", "fr", "de").
	/// </summary>
	[SharpCommand(Name = "@LOCALE", Switches = [], Behavior = CB.Default | CB.NoParse | CB.EqSplit, MinArgs = 0, MaxArgs = 1, ParameterNames = ["locale"])]
	public async ValueTask<Option<CallState>> SetLocale(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentsOrdered;

		// No '=' sign at all → display current locale.
		if (args.Count == 0)
		{
			var current = "en";
			var handle = parser.CurrentState.Handle;
			if (handle.HasValue)
			{
				// Use the specific connection that ran @locale to avoid multi-session ambiguity.
				var conn = ConnectionService.Get(handle.Value);
				if (conn is not null && conn.Metadata.TryGetValue("Locale", out var stored) && !string.IsNullOrEmpty(stored))
				{
					current = stored;
				}
			}
			else
			{
				// No direct handle (e.g. @force context) — fall back to persisted LOCALE attribute.
				// Through the Mediator, not the store: GetAttributeQuery is ICacheable, and reading the
				// same attribute around the cache is what leaves a write's invalidation with nothing
				// to invalidate (engine data trunk §1).
				current = await Mediator.CreateStream(new GetAttributeQuery(executor.Object().DBRef, ["LOCALE"]))
					.Select(attr => attr.Value.ToPlainText())
					.FirstOrDefaultAsync(saved => !string.IsNullOrEmpty(saved)) ?? current;
			}
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.LocaleCurrentFormat), executor, current);
			return CallState.Empty;
		}

		var locale = ArgHelpers.NoParseDefaultNoParseArgument(args, 0, MarkupText.Empty).ToPlainText().Trim();

		// Explicit empty argument (@locale =) → clear locale back to server default.
		if (string.IsNullOrEmpty(locale))
		{
			await AttributeService.ClearAttributeAsync(executor, executor, "LOCALE",
				IAttributeService.AttributePatternMode.Exact);

			var clearing = ConnectionService.Get(executor.Object().DBRef)
				.Where(conn => conn.State == IConnectionService.ConnectionState.LoggedIn);
			await foreach (var conn in clearing)
			{
				ConnectionService.Update(conn.Handle, "Locale", string.Empty);
			}

			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.LocaleCleared), executor);
			return CallState.Empty;
		}

		System.Globalization.CultureInfo? culture;
		try
		{
			culture = System.Globalization.CultureInfo.GetCultureInfo(locale);
		}
		catch (System.Globalization.CultureNotFoundException)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.LocaleInvalidFormat), executor, locale);
			return CallState.Empty;
		}

		var canonicalLocale = culture.Name; // e.g. "en-US" → "en-US", "fr" → "fr"

		// Persist to the player's LOCALE attribute so it survives reconnects.
		await AttributeService.SetAttributeAsync(executor, executor, "LOCALE", MarkupText.Plain(canonicalLocale));

		var loggedIn = ConnectionService.Get(executor.Object().DBRef)
			.Where(conn => conn.State == IConnectionService.ConnectionState.LoggedIn);
		await foreach (var conn in loggedIn)
		{
			ConnectionService.Update(conn.Handle, "Locale", canonicalLocale);
		}

		await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.LocaleSetFormat), executor, canonicalLocale);
		return CallState.Empty;
	}
}

/// <summary>
/// PennMUSH's <c>sockset_show()</c> / <c>sockset()</c> pair (src/bsd.c), lifted out of the command so
/// the socket <c>SOCKSET</c> and the wizard <c>@sockset</c> share one implementation and cannot drift.
/// </summary>
public static class SocketOptions
{
	internal const string PromptNewlinesKey = "PROMPT_NEWLINES";
	internal const string StripAccentsKey = TerminalFeatureReader.StripAccentsKey;
	internal const string NoQuotaKey = "NOQUOTA";
	internal const string ColorStyleKey = "COLORSTYLE";
	internal const string PuebloKey = "PUEBLO";
	internal const string TelnetKey = "TELNET";
	internal const string OutputFormatKey = "OUTPUT_FORMAT";

	/// <summary>Capability evidence, independent of the player's selected output method.</summary>
	public static string GraphicsEvidence(IReadOnlyDictionary<string, string> metadata, TerminalFeatures feature)
	{
		var probe = TerminalFeatureReader.ProbeOf(metadata);
		var answer = feature switch
		{
			TerminalFeatures.KittyGraphics => probe?.KittyGraphics,
			TerminalFeatures.Sixel => probe?.SixelReply,
			_ => null
		};
		if (answer is { } supported) return supported ? "supported (terminal reply)" : "unsupported (terminal reply)";
		var terminal = TerminalFeatureReader.TerminalOf(metadata);
		return terminal is not null && terminal.Features.HasFlag(feature)
			? $"unconfirmed ({terminal.Name} profile)"
			: "unknown (no reply recorded)";
	}

	/// <summary>
	/// The settings report: PennMUSH's rows, as labelled values in a panel. Like PennMUSH it omits the
	/// prefix/suffix rows entirely when they are unset.
	/// </summary>
	/// <param name="colorFlags">
	/// The colour flags of whoever is behind the descriptor, or null at the connect screen. They can
	/// raise the depth above what the terminal negotiated, so the "auto (...)" reading is wrong
	/// without them.
	/// </param>
	public static MString Show(LayoutTheme look, IConnectionService.ConnectionData connection, PlayerColorFlags? colorFlags = null)
	{
		var rows = new List<(string Label, MString Value)>();

		void Row(string label, string value) => rows.Add((label, MarkupText.Plain(value)));

		if (connection.Metadata.TryGetValue("OutputPrefix", out var prefix) && !string.IsNullOrEmpty(prefix))
		{
			Row("OUTPUTPREFIX", prefix);
		}

		if (connection.Metadata.TryGetValue("OutputSuffix", out var suffix) && !string.IsNullOrEmpty(suffix))
		{
			Row("OUTPUTSUFFIX", suffix);
		}

		if (connection.Metadata.TryGetValue(NotifyService.SpeakerGmcpMetadata, out var speakerGmcp))
		{
			Row("Speaker GMCP", speakerGmcp);
		}

		Row("Pueblo", YesNo(connection.Metadata.GetValueOrDefault(PuebloKey) == "1"));
		// Whether the client answered telnet negotiation, not which port it arrived on — the same
		// CONN_TELNET terminfo() reports, so the two cannot disagree about a raw socket.
		Row("Telnet", YesNo(connection.Metadata.GetValueOrDefault(TelnetKey) == "1"));
		Row("Width", connection.Metadata.GetValueOrDefault("WIDTH", "78"));
		Row("Height", connection.Metadata.GetValueOrDefault("HEIGHT", "24"));
		Row("Terminal Type", connection.Metadata.GetValueOrDefault("TerminalType", "unknown"));
		// Not a PennMUSH row: the name and version a client gave over GMCP, MSDP or MNES, shown only once one did.
		if (connection.Metadata.TryGetValue(ConnectionClient.NameKey, out var client))
		{
			Row("Client", connection.Metadata.TryGetValue(ConnectionClient.VersionKey, out var version) ? $"{client} {version}" : client);
		}
		// Not a PennMUSH row either: the time zone the client reported, shown only once it did.
		if (connection.Metadata.TryGetValue(ConnectionTimeZone.Key, out var zone))
		{
			Row("Time Zone", zone);
		}
		Row("Stripaccents", YesNo(connection.Metadata.GetValueOrDefault(StripAccentsKey) == "1"));
		// The engine does not see what the client negotiated, so an unpinned charset is only "auto".
		Row("Charset", connection.Metadata.GetValueOrDefault(TerminalFeatureReader.CharsetKey) ?? "auto");

		// PennMUSH reports "auto (<derived>)" until the style has been pinned explicitly, so the
		// player can tell a negotiated default apart from a choice they made. The derived half is the
		// one terminfo() reports, read from the client's own terminal types rather than assumed.
		var colorStyle = connection.Metadata.GetValueOrDefault(ColorStyleKey);
		Row("Color Style", colorStyle
			?? $"auto ({TerminalCapabilityReader.ColorStyleFor(connection.Metadata, colorFlags)})");

		// The same "auto (...)" convention as the colour style: what is pinned, or what the terminal's
		// reports and answers give, read through the calculation the renderer uses.
		var features = TerminalFeatureReader.For(connection.Metadata);
		Row("Hyperlinks", PinnedOrAuto(TerminalFeatureReader.PinOf(connection.Metadata, TerminalFeatureReader.HyperlinksKey),
			features.HasFlag(TerminalFeatures.Hyperlinks)));
		Row("Command Links", PinnedOrAuto(TerminalFeatureReader.PinOf(connection.Metadata, TerminalFeatureReader.CommandLinksKey),
			features.HasFlag(TerminalFeatures.CommandLinks)));
		Row("Screen Reader", PinnedOrAuto(TerminalFeatureReader.PinOf(connection.Metadata, TerminalCapabilityReader.ScreenReaderKey),
			TerminalCapabilityReader.Read(connection.Metadata).ScreenReader));
		var altText = TerminalFeatureReader.PinOf(connection.Metadata, TerminalFeatureReader.AltTextKey);
		Row("Alt Text", PinnedOrAuto(altText, TerminalFeatureReader.PinOf(connection.Metadata, TerminalCapabilityReader.ScreenReaderKey)
			?? TerminalCapabilityReader.Read(connection.Metadata).ScreenReader));
		// Pictures are off until the player turns them on; "auto" says which method the terminal gets.
		Row("Graphics", connection.Metadata.GetValueOrDefault(TerminalFeatureReader.GraphicsKey) switch
		{
			null => TerminalGraphics.Off,
			TerminalGraphics.Auto => $"auto ({TerminalFeatureReader.GraphicsName(features)})",
			var method => method
		});
		Row("Kitty support", GraphicsEvidence(connection.Metadata, TerminalFeatures.KittyGraphics));
		Row("iTerm2 support", GraphicsEvidence(connection.Metadata, TerminalFeatures.InlineImages));
		Row("Sixel support", GraphicsEvidence(connection.Metadata, TerminalFeatures.Sixel));
		var probe = TerminalFeatureReader.ProbeOf(connection.Metadata);
		Row("Cell pixels", probe is { CellWidth: > 0, CellHeight: > 0 }
			? $"{probe.CellWidth}x{probe.CellHeight} (terminal reply)" : "unknown (no reply recorded)");
		Row("Animation", OnOff(features.HasFlag(TerminalFeatures.MovingPictures)));
		var terminal = TerminalFeatureReader.TerminalOf(connection.Metadata);
		Row("Terminal", connection.Metadata.ContainsKey(TerminalFeatureReader.TerminalKey)
			? terminal?.Name ?? "unknown"
			: $"auto ({terminal?.Name ?? "unknown"})");

		Row("Prompt Newlines", YesNo(connection.Metadata.GetValueOrDefault(PromptNewlinesKey) == "1"));

		return ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Connection settings"), ServerLayout.KeyValues(rows)), 78, look);

		static string YesNo(bool value) => value ? "Yes" : "No";
		static string OnOff(bool value) => value ? "on" : "off";
		static string PinnedOrAuto(bool? pin, bool resolved) => pin is { } pinned ? OnOff(pinned) : $"auto ({OnOff(resolved)})";
	}


	/// <summary>
	/// The message an option assignment produced, as a resource key plus its format arguments, so the
	/// caller can render it in the reader's locale. The socket <c>SOCKSET</c> answers a descriptor and
	/// <c>@sockset</c> answers an object; both go through <c>NotifyLocalized</c>.
	/// </summary>
	/// <param name="Probe">The option asks the terminal what it can draw (<c>graphics=auto</c> or <c>detect</c>).</param>
	/// <param name="Pueblo">The option set the Pueblo flag, which the socket owner has to act on.</param>
	/// <param name="Telnet">The option set the telnet flag, which the socket owner has to act on.</param>
	public readonly record struct SocksetResult(string Key, object[] Arguments, bool Probe = false,
		bool Pueblo = false, bool Telnet = false)
	{
		public static SocksetResult Of(string key) => new(key, []);
		public static SocksetResult Of(string key, params object[] arguments) => new(key, arguments);
	}

	/// <summary>
	/// Sets one option and reports the message PennMUSH would echo. Option names are matched
	/// case-insensitively; an unknown one is reported rather than silently ignored.
	/// </summary>
	public static SocksetResult Set(IConnectionService.ConnectionData connection, string name, string value)
	{
		name = name.Trim();

		if (name.Length == 0)
		{
			return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetSetWhatOption));
		}

		switch (name.ToUpperInvariant())
		{
			case "OUTPUTPREFIX":
				return SetOrClear("OutputPrefix", value,
					nameof(ErrorMessages.Notifications.OutputPrefixSet),
					nameof(ErrorMessages.Notifications.OutputPrefixCleared));

			// Not a PennMUSH option: the GMCP package sent before each line someone spoke (NotifyService.SpeakerGmcpMetadata).
			case "SPEAKERGMCP":
				return SetOrClear(NotifyService.SpeakerGmcpMetadata, value.Trim(),
					nameof(ErrorMessages.Notifications.SpeakerGmcpSet),
					nameof(ErrorMessages.Notifications.SpeakerGmcpCleared));

			case "OUTPUTSUFFIX":
				return SetOrClear("OutputSuffix", value,
					nameof(ErrorMessages.Notifications.OutputSuffixSet),
					nameof(ErrorMessages.Notifications.OutputSuffixCleared));

			case "WIDTH":
				return SetDimension("WIDTH", value,
					nameof(ErrorMessages.Notifications.SocksetWidthSet),
					nameof(ErrorMessages.Notifications.SocksetWidthNeedsPositiveInteger));

			case "HEIGHT":
				return SetDimension("HEIGHT", value,
					nameof(ErrorMessages.Notifications.SocksetHeightSet),
					nameof(ErrorMessages.Notifications.SocksetHeightNeedsPositiveInteger));

			case "TERMINALTYPE":
				connection.Metadata["TerminalType"] = value;
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetTerminalTypeSet));

			case "PROMPT_NEWLINES":
				connection.Metadata[PromptNewlinesKey] = IsYes(value) ? "1" : "0";
				return SocksetResult.Of(IsYes(value)
					? nameof(ErrorMessages.Notifications.SocksetPromptNewlinesOn)
					: nameof(ErrorMessages.Notifications.SocksetPromptNewlinesOff));

			case "PUEBLO":
				return SetPueblo(value);

			case "TELNET":
				if (IsYes(value))
				{
					connection.Metadata[TelnetKey] = "1";
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetTelnetSet)) with { Telnet = true };
				}

				connection.Metadata.TryRemove(TelnetKey, out _);
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetTelnetCleared)) with { Telnet = true };

			case "STRIPACCENTS":
			case "NOACCENTS":
				connection.Metadata[StripAccentsKey] = IsYes(value) ? "1" : "0";
				return SocksetResult.Of(IsYes(value)
					? nameof(ErrorMessages.Notifications.SocksetStripAccentsOn)
					: nameof(ErrorMessages.Notifications.SocksetStripAccentsOff));

			case "COLORSTYLE":
			case "COLOURSTYLE":
				return SetColorStyle(value);

			case "HYPERLINKS":
				return SetLinkPin(TerminalFeatureReader.HyperlinksKey, value,
					nameof(ErrorMessages.Notifications.SocksetHyperlinksSetFormat));

			case "COMMANDLINKS":
				return SetLinkPin(TerminalFeatureReader.CommandLinksKey, value,
					nameof(ErrorMessages.Notifications.SocksetCommandLinksSetFormat));

			case "SCREENREADER":
				return SetLinkPin(TerminalCapabilityReader.ScreenReaderKey, value,
					nameof(ErrorMessages.Notifications.SocksetScreenReaderSetFormat));

			case "ALTTEXT":
				return SetLinkPin(TerminalFeatureReader.AltTextKey, value,
					nameof(ErrorMessages.Notifications.SocksetAltTextSetFormat));

			case "GRAPHICS":
				return SetGraphics(value);

			case "ANIMATION":
				return SetAnimation(value);

			case "TERMINAL":
				return SetTerminal(value);

			case "CHARSET":
				return SetCharset(value);

			default:
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetInvalidOptionFormat), name);
		}

		SocksetResult SetPueblo(string newValue)
		{
			// PennMUSH turns Pueblo on for any value at all (the value is the client's PUEBLOCLIENT line) and off
			// only for an empty one. The format follows the handshake's rule: MXP stays MXP.
			if (newValue.Trim().Length == 0)
			{
				connection.Metadata.TryRemove(PuebloKey, out _);
				if (connection.Metadata.GetValueOrDefault(OutputFormatKey) == "pueblo")
				{
					connection.Metadata.TryRemove(OutputFormatKey, out _);
				}

				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetPuebloCleared)) with { Pueblo = true };
			}

			connection.Metadata[PuebloKey] = "1";
			connection.Metadata[OutputFormatKey] = connection.Metadata.GetValueOrDefault(OutputFormatKey) == "mxp" ? "mxp" : "pueblo";
			return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetPuebloSet)) with { Pueblo = true };
		}

		SocksetResult SetOrClear(string key, string newValue, string setKey, string clearedKey)
		{
			// PennMUSH routes both the socket command and this option through the same set_userstring:
			// leading whitespace is skipped and a value that is empty afterwards clears the setting.
			// Without the TrimStart, "SOCKSET OUTPUTPREFIX=   " would store spaces and Show() would
			// report a prefix as set, while the bare OUTPUTPREFIX command cleared it.
			newValue = newValue.TrimStart();

			if (string.IsNullOrEmpty(newValue))
			{
				connection.Metadata.TryRemove(key, out _);
				return SocksetResult.Of(clearedKey);
			}

			connection.Metadata[key] = newValue;
			return SocksetResult.Of(setKey);
		}

		SocksetResult SetDimension(string key, string newValue, string setKey, string errorKey)
		{
			if (!int.TryParse(newValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
					|| parsed < 1)
			{
				return SocksetResult.Of(errorKey);
			}

			connection.Metadata[key] = parsed.ToString(CultureInfo.InvariantCulture);
			return SocksetResult.Of(setKey);
		}

		SocksetResult SetColorStyle(string newValue)
		{
			// "auto" clears the pin and lets the negotiated capabilities decide again, exactly as
			// PennMUSH clearing CONN_COLORSTYLE does.
			var style = newValue.Trim().ToLowerInvariant() switch
			{
				"auto" => "auto",
				"plain" or "none" => ColorStyles.Plain,
				"hilite" or "highlight" => ColorStyles.Hilite,
				"16color" => ColorStyles.SixteenColor,
				"xterm256" or "256" => ColorStyles.Xterm256,
				// Not a PennMUSH style: PennMUSH predates clients that render ESC[38;2;r;g;b, but
				// SharpMUSH emits those for hex ansi() codes, so a player has to be able to ask for
				// them — or refuse them — the same way they can for the 256 palette.
				"truecolor" or "truecolour" or "rgb" or "24bit" => ColorStyles.Truecolor,
				_ => null
			};

			if (style is null)
			{
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetUnknownColorStyle));
			}

			if (style == "auto")
			{
				connection.Metadata.TryRemove(ColorStyleKey, out _);
			}
			else
			{
				connection.Metadata[ColorStyleKey] = style;
			}

			return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetColorStyleSetFormat), style);
		}

		// on, off or auto for a feature the terminal may or may not have. Stored as 1 or 0; auto removes
		// the pin and hands the decision back to what the terminal reported or answered.
		SocksetResult SetLinkPin(string key, string newValue, string setKey)
		{
			var setting = newValue.Trim().ToLowerInvariant() switch
			{
				"auto" => "auto",
				"on" or "yes" or "1" => "on",
				"off" or "no" or "0" => "off",
				_ => null
			};

			switch (setting)
			{
				case null:
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetUnknownLinkSetting));
				case "auto":
					connection.Metadata.TryRemove(key, out _);
					break;
				default:
					connection.Metadata[key] = setting == "on" ? "1" : "0";
					break;
			}

			return SocksetResult.Of(setKey, setting);
		}

		// Pictures are off until set. Explicit methods pin output; auto asks a known terminal what it can draw,
		// detect asks whatever is on the other end.
		// TNC processes replies immediately, independently of command-line submission.
		SocksetResult SetGraphics(string newValue)
		{
			var setting = newValue.Trim().ToLowerInvariant() switch
			{
				"auto" or "on" or "yes" => TerminalGraphics.Auto,
				"detect" => "detect",
				"kitty" => TerminalGraphics.Kitty,
				"iterm2" or "iterm" => TerminalGraphics.Iterm2,
				"sixel" => TerminalGraphics.Sixel,
				"blocks" or "block" => TerminalGraphics.Blocks,
				"off" or "none" or "no" => TerminalGraphics.Off,
				_ => null
			};

			switch (setting)
			{
				case null:
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetUnknownGraphics));
				case TerminalGraphics.Off:
					connection.Metadata.TryRemove(TerminalFeatureReader.GraphicsKey, out _);
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetGraphicsSetFormat), setting);
				case "detect":
					connection.Metadata[TerminalFeatureReader.GraphicsKey] = TerminalGraphics.Auto;
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetGraphicsDetecting)) with { Probe = true };
				default:
					connection.Metadata[TerminalFeatureReader.GraphicsKey] = setting;
					// auto asks only a known terminal: the questions are escape sequences a MUD client prints.
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetGraphicsSetFormat), setting) with
					{
						Probe = setting == TerminalGraphics.Auto && TerminalFeatureReader.TerminalOf(connection.Metadata) is not null
					};
			}
		}

		// Moving pictures play only when this is on, and only through Kitty graphics or iTerm2's inline images.
		SocksetResult SetAnimation(string newValue)
		{
			bool? on = newValue.Trim().ToLowerInvariant() switch
			{
				"on" or "yes" or "1" => true,
				"off" or "no" or "0" => false,
				_ => null
			};

			switch (on)
			{
				case null:
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetUnknownAnimationSetting));
				case true:
					connection.Metadata[TerminalFeatureReader.AnimationKey] = "1";
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetAnimationSetFormat), "on");
				default:
					connection.Metadata.TryRemove(TerminalFeatureReader.AnimationKey, out _);
					return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetAnimationSetFormat), "off");
			}
		}

		// The character set output is written in, for a client that gets it wrong or does not say; auto goes back
		// to what the client negotiated or claimed. A character the set lacks is sent as the nearest one it has.
		SocksetResult SetCharset(string newValue)
		{
			if (newValue.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
			{
				connection.Metadata.TryRemove(TerminalFeatureReader.CharsetKey, out _);
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetCharsetSetFormat), "auto");
			}

			if (TerminalCharsets.Parse(newValue) is not { } charset)
			{
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetUnknownCharset));
			}

			connection.Metadata[TerminalFeatureReader.CharsetKey] = charset;
			return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetCharsetSetFormat), charset);
		}

		// Names the terminal, for one that does not say what it is (Windows Terminal) or says it wrongly; auto
		// goes back to what it reported.
		SocksetResult SetTerminal(string newValue)
		{
			var id = newValue.Trim();
			if (id.Equals("auto", StringComparison.OrdinalIgnoreCase))
			{
				connection.Metadata.TryRemove(TerminalFeatureReader.TerminalKey, out _);
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetTerminalSetFormat), "auto");
			}

			if (TerminalProfile.Find(id) is not { } profile)
			{
				return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetUnknownTerminalFormat), id,
					string.Join(", ", TerminalProfile.Known.Select(known => $"'{known.Id}'")));
			}

			connection.Metadata[TerminalFeatureReader.TerminalKey] = profile.Id;
			return SocksetResult.Of(nameof(ErrorMessages.Notifications.SocksetTerminalSetFormat), profile.Id);
		}
	}

	/// <summary>PennMUSH <c>isyes()</c>: a leading y/t or a non-zero number.</summary>
	private static bool IsYes(string value)
	{
		value = value.Trim();

		if (value.Length == 0) return false;
		if (value[0] is 'y' or 'Y' or 't' or 'T') return true;

		return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed != 0;
	}
}
