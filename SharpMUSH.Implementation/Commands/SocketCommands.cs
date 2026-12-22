using DotNext.Collections.Generic;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using SharpMUSH.Implementation.Commands.MailCommand;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Configuration;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using System.Text.RegularExpressions;
using SharpMUSH.Library.Common;
using System.Collections.Immutable;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	private static readonly Regex ConnectionPatternRegex = ConnectionPattern();

	/// <summary>PennMUSH's <c>DOING_LEN</c>: how much of an <c>@doing</c> a listing shows.</summary>
	private const int DoingCells = 40;

	/// <summary>Wide enough that no column of a listing is ever left out; each line ends at its last character.</summary>
	private const int ListingCells = 200;

	/// <summary>What a connect naming no player is told (<c>connect_player</c>, <c>src/player.c</c>).</summary>
	private const string NoSuchPlayer = "There is no player with that name.";

	/// <summary>
	/// PennMUSH's <c>dump_users</c> and <c>do_who_mortal</c> columns (<c>src/bsd.c</c>), for <c>WHO</c> and <c>DOING</c>, one cell apart, so the listing reads
	/// as PennMUSH's, with the hidden-row <c>D</c> at the end of the idle cell. A WHO crawler reads one
	/// line per player, so no cell wraps: <c>@doing</c> is cut at PennMUSH's 40 characters, a long name
	/// widens its column, and the listing is laid out the same for every client (not fluid), in plain
	/// ASCII with no box drawing. The portal draws it as a table.
	/// </summary>
	private static readonly ImmutableArray<TableColumn> MortalWhoColumns =
	[
		new(MarkupText.Plain("Player Name")) { Min = 16, Wrap = false },
		new(MarkupText.Plain("On For")) { Min = 10, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Idle ")) { Min = 7, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Doing")) { Max = DoingCells, Wrap = false },
	];

	/// <summary>
	/// The wizard <c>dump_users</c> columns. Unlike PennMUSH, the host lines up under its heading however many
	/// connection flags the descriptor carries.
	/// </summary>
	private static readonly ImmutableArray<TableColumn> WizardWhoColumns =
	[
		new(MarkupText.Plain("Player Name")) { Min = 16, Wrap = false },
		new(MarkupText.Plain("Loc #")) { Min = 6, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("On For")) { Min = 9, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Idle")) { Min = 5, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Cmds")) { Min = 5, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Des")) { Min = 5, Wrap = false },
		new(MarkupText.Plain("Host")) { Wrap = false },
	];

	[SharpCommand(Name = "WHO", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse, MinArgs = 0, MaxArgs = 1, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Who(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		// WHO is CommandBehavior.SOCKET precisely so it answers at the connect screen, where nothing
		// is bound to the handle yet. KnownExecutorObject() throws on that None, so resolve the
		// executor optionally: an anonymous viewer is never a wizard and gets the mortal listing.
		var executor = await parser.CurrentState.ExecutorObject(Mediator) is AnySharpObject found ? found : null;
		var isWizard = executor is not null && await executor.IsWizard();
		var pattern = parser.CurrentState.ArgumentList.TryGetValue("0", out var argument)
			? argument.Message.ToPlainText().TrimStart(' ')
			: string.Empty;

		var rows = new List<ImmutableArray<Block>>();
		var count = 0;
		await foreach (var player in ConnectionsNewestFirst()
			.Where(player => player.Ref.HasValue && player.IsPresent))
		{
			// PennMUSH dump_users skips a descriptor whose player is not a GoodObject. A handle can
			// outlive the object it is bound to — @nuke a connected player, or a stale entry recovered
			// from the state store — so that descriptor is omitted rather than taking the whole listing
			// down with an #-1 EXCEPTION.
			if (await Mediator.Send(new GetObjectNodeQuery(player.Ref!.Value)) is not AnySharpObject known)
			{
				continue;
			}

			// A row is treated as hidden-from-mortals either because the object itself is DARK,
			// or because this specific connection is Hidden (PennMUSH DESC.hide / @HIDE) — the
			// latter doesn't touch the object's flags, so it can't be seen via HasFlag("DARK").
			// CanSee(viewer, target) is `viewer.IsPriv() || viewer.IsSee_All() || !target.IsDark()`,
			// which only knows about the DARK flag. isHiddenRow folds in the per-connection Hidden
			// state too, so the row is visible when either CanSee's own privilege
			// exemption applies, or the row isn't hidden by either mechanism. An anonymous
			// connect-screen viewer has no executor and is never privileged.
			var isHiddenRow = player.IsHidden || await known.HasFlag("DARK");
			var visible = executor is null
				? !isHiddenRow
				: !isHiddenRow || await executor.IsPriv() || await executor.IsSee_All();
			if (!visible)
			{
				continue;
			}

			// The count takes no notice of the pattern, as in PennMUSH.
			count++;
			if (!await WhoListsAsync(known, executor, pattern))
			{
				continue;
			}

			var name = await new NameFormatter(AttributeService, Configuration).NameAsync(known, MonikerPlace.Who);
			var onFor = TimeHelpers.TimeString(player.Connected ?? TimeSpan.Zero, accuracy: 3);
			var idle = TimeHelpers.TimeString(player.Idle ?? TimeSpan.Zero);

			string[] cells;
			if (isWizard)
			{
				var location = known.AsOptionalContent is AnySharpContent connected
					? "#" + ((await connected.Location())?.Object().DBRef.Number.ToString() ?? "-1")
					: "#-1";
				// Host truncated + " (Dark)" for dark/hidden players, else truncated to 27 (PennMUSH). A bare
				// address (a website connection's) is never cut: an IPv6 one runs to 39 characters, and the
				// whole of it is what a @sitelock rule needs.
				var hostName = player.HostName;
				var keepWhole = IPAddress.TryParse(hostName, out _);
				var host = isHiddenRow
					? (hostName.Length > 20 && !keepWhole ? hostName[..20] : hostName) + " (Dark)"
					: hostName.Length > 27 && !keepWhole ? hostName[..27] : hostName;
				// "Des" is the descriptor (handle) plus connection-type flags: S=SSL, L=local, W=WebSocket.
				cells = [location, onFor, idle, player.CommandCount.ToString(CultureInfo.InvariantCulture),
					$"{player.Handle,3}{ConnType(player)}", host];
			}
			else
			{
				// @doing is read without permission checks (get_doing, bsd.c:6251), so the connect
				// screen, which has no executor, shows the same column a logged-in viewer sees.
				var doingText = await GetDoingText(parser, executor ?? known, known);
				cells = [onFor, idle + (isHiddenRow ? "D" : " "), doingText];
			}

			rows.Add([name, .. cells.Select(cell => (Block)MarkupText.Plain(cell))]);
		}

		var footer = PlayersConnected(count);

		var listing = ServerLayout.Build(new Table(isWizard ? WizardWhoColumns : MortalWhoColumns, [.. rows]) { Gap = 1, HeaderRule = MarkupText.Empty }, ListingCells, parser.HouseLook(), fluid: false);
		var message = MarkupText.Concat([listing, MarkupText.NewLine, MarkupText.Plain(footer)]);

		await NotifyService.Notify(handle: parser.CurrentState.Handle!.Value, what: message);

		return new None();

		// PennMUSH conntype: S (SSL) or L (local, non-SSL), optionally followed by W (WebSocket).
		static string ConnType(IConnectionService.ConnectionData c)
		{
			var flags = c.Metadata.GetValueOrDefault("SSL", "0") == "1"
				? "S"
				: c.InternetProtocolAddress is "127.0.0.1" or "::1" or "localhost" ? "L" : "";
			return c.ConnectionType == "websocket" ? flags + "W" : flags;
		}
	}

	/// <summary>The footer of <c>WHO</c>, <c>DOING</c> and <c>SESSION</c>, as PennMUSH's <c>do_who_mortal</c> words it.</summary>
	private static string PlayersConnected(int count) => count switch
	{
		0 => "There are no players connected.",
		1 => "There is one player connected.",
		_ => $"There are {count} players connected."
	};

	/// <summary>
	/// Who <c>WHO &lt;pattern&gt;</c> lists. At the connect screen PennMUSH's <c>dump_users</c> takes the pattern as a
	/// prefix of the name and nothing else; once connected, <c>do_who_mortal</c> and <c>do_who_admin</c> read it as
	/// <c>DOING</c> does (<see cref="MatchesPattern"/>).
	/// </summary>
	private async ValueTask<bool> WhoListsAsync(AnySharpObject player, AnySharpObject? viewer, string pattern)
		=> pattern.Length == 0
			|| (viewer is null
				? player.Object().Name.StartsWith(pattern, StringComparison.OrdinalIgnoreCase)
				: await MatchesPattern(player, pattern));

	private IAsyncEnumerable<IConnectionService.ConnectionData> ConnectionsNewestFirst()
		=> ConnectionService.GetAllNewestFirst();

	/// <summary>
	/// PennMUSH's <c>do_who_session</c> columns (<c>src/bsd.c</c>): the wizard WHO with the host replaced by
	/// the connection's bytes. Penn heads the bytes the client sent <c>Sent</c> and the bytes written to it
	/// <c>Recv</c>, as the player sees them.
	/// </summary>
	private static readonly ImmutableArray<TableColumn> SessionColumns =
	[
		new(MarkupText.Plain("Player Name")) { Min = 16, Wrap = false },
		new(MarkupText.Plain("Loc #")) { Min = 6, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("On For")) { Min = 9, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Idle")) { Min = 5, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Cmds")) { Min = 5, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Des")) { Min = 4, Wrap = false },
		new(MarkupText.Plain("Sent")) { Min = 7, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Recv")) { Min = 7, Alignment = Alignment.Right, Wrap = false },
		new(MarkupText.Plain("Pend")) { Min = 7, Alignment = Alignment.Right, Wrap = false },
	];

	/// <summary>
	/// PennMUSH's <c>cmd_session</c> (<c>src/cmds.c</c>): <c>Priv_Who</c> gets every connection with its byte
	/// counts (<c>do_who_session</c>), anyone else the <c>DOING</c> listing. The counts come from the
	/// connection server; a connection it does not report shows <c>-</c>.
	/// </summary>
	[SharpCommand(Name = "SESSION", Switches = [], Behavior = CommandBehavior.Default, MinArgs = 0, MaxArgs = 1, ParameterNames = ["pattern"])]
	public async ValueTask<Option<CallState>> Session(IMUSHCodeParser parser, SharpCommandAttribute command)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (!await executor.IsPriv() && !await executor.IsSee_All())
		{
			return await Doing(parser, command);
		}

		var args = parser.CurrentState.ArgumentList;
		var pattern = args.TryGetValue("0", out var argument) ? argument.Message.ToPlainText() : string.Empty;
		var traffic = await ConnectionTraffic.GetAsync();

		var rows = new List<ImmutableArray<Block>>();
		var count = 0;
		await foreach (var connection in ConnectionsNewestFirst())
		{
			var known = connection.Ref is { } dbref && await Mediator.Send(new GetObjectNodeQuery(dbref)) is AnySharpObject found
				? found
				: null;
			if (known is not null)
			{
				count++;
			}

			if (!string.IsNullOrEmpty(pattern) && (known is null || !await MatchesPattern(known, pattern)))
			{
				continue;
			}

			var name = known is null
				? MarkupText.Plain("Connecting...")
				: await new NameFormatter(AttributeService, Configuration).NameAsync(known, MonikerPlace.Who);
			rows.Add([name, .. (await SessionCells(connection, known, traffic.GetValueOrDefault(connection.Handle)))
				.Select(cell => (Block)MarkupText.Plain(cell))]);
		}

		var footer = PlayersConnected(count);

		var listing = ServerLayout.Build(new Table(SessionColumns, [.. rows]) { Gap = 1, HeaderRule = MarkupText.Empty }, ListingCells, parser.HouseLook(), fluid: false);
		await NotifyService.Notify(executor, MarkupText.Concat([listing, MarkupText.NewLine, MarkupText.Plain(footer)]), executor);
		return new None();
	}

	/// <summary>A <see cref="SessionColumns"/> row after the name, which is <c>Connecting...</c> for a connection no player is
	/// bound to, as in PennMUSH.</summary>
	private static async ValueTask<string[]> SessionCells(IConnectionService.ConnectionData connection, AnySharpObject? player,
		ConnectionTraffic? traffic)
	{
		var location = player?.AsOptionalContent is AnySharpContent content
			? "#" + ((await content.Location())?.Object().DBRef.Number.ToString(CultureInfo.InvariantCulture) ?? "-1")
			: "#-1";
		var secure = connection.Metadata.GetValueOrDefault("SSL", "0") == "1" ? "S" : "";
		return
		[
			location,
			TimeHelpers.TimeString(connection.Connected ?? TimeSpan.Zero, accuracy: 3),
			TimeHelpers.TimeString(connection.Idle ?? TimeSpan.Zero),
			connection.CommandCount.ToString(CultureInfo.InvariantCulture),
			$"{connection.Handle,3}{secure}",
			Bytes(traffic?.Received),
			Bytes(traffic?.Sent),
			Bytes(traffic?.Pending)
		];

		static string Bytes(long? count) => count?.ToString(CultureInfo.InvariantCulture) ?? "-";
	}

	/// <summary>
	/// PennMUSH's alternate login words (<c>bsd.c:4431-4497</c>): <c>cd</c> connects and forces the
	/// player's <c>DARK</c> flag on (and hides the connection if the player has permission), <c>cv</c>
	/// connects and forces <c>DARK</c> off, <c>ch</c> connects and hides the connection if permitted
	/// without touching <c>DARK</c>. Plain <c>connect</c> is <see cref="Normal"/> and touches neither.
	/// </summary>
	private enum ConnectMode
	{
		Normal,
		Dark,
		Visible,
		Hidden
	}

	/// <example>
	/// connect "person with long name" password
	/// connect person password
	/// connect PersonWithoutAPassword
	/// connect "person without a password"
	/// connect guest
	/// </example>
	[SharpCommand(Name = "CONNECT", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse, MinArgs = 1,
		MaxArgs = 2, ParameterNames = ["player", "password"])]
	public ValueTask<Option<CallState>> Connect(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> ConnectCoreAsync(parser, ConnectMode.Normal);

	/// <summary>PennMUSH <c>cd</c>: connect and force the player's <c>DARK</c> flag on (<c>bsd.c:4431-4497</c>).</summary>
	[SharpCommand(Name = "CD", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse, MinArgs = 1,
		MaxArgs = 2, ParameterNames = ["player", "password"])]
	public ValueTask<Option<CallState>> ConnectDark(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> ConnectCoreAsync(parser, ConnectMode.Dark);

	/// <summary>PennMUSH <c>cv</c>: connect and force the player's <c>DARK</c> flag off (<c>bsd.c:4431-4497</c>).</summary>
	[SharpCommand(Name = "CV", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse, MinArgs = 1,
		MaxArgs = 2, ParameterNames = ["player", "password"])]
	public ValueTask<Option<CallState>> ConnectVisible(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> ConnectCoreAsync(parser, ConnectMode.Visible);

	/// <summary>PennMUSH <c>ch</c>: connect and hide the connection if permitted, <c>DARK</c> untouched (<c>bsd.c:4431-4497</c>).</summary>
	[SharpCommand(Name = "CH", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse, MinArgs = 1,
		MaxArgs = 2, ParameterNames = ["player", "password"])]
	public ValueTask<Option<CallState>> ConnectHidden(IMUSHCodeParser parser, SharpCommandAttribute _2)
		=> ConnectCoreAsync(parser, ConnectMode.Hidden);

	private async ValueTask<Option<CallState>> ConnectCoreAsync(IMUSHCodeParser parser, ConnectMode mode)
	{
		if (ConnectionService.Get(parser.CurrentState.Handle!.Value)?.Ref is not null)
		{
			await NotifyService.Notify(parser.CurrentState.Handle!.Value, "Huh?  (Type \"help\" for help.)");
			return new CallState(ErrorMessages.Returns.AlreadyConnected);
		}

		var match = ConnectionPatternRegex.Match(parser.CurrentState.ArgumentList[0].Message.ToPlainText());
		var username = match.Groups["User"].Value;
		var password = match.Groups["Password"].Value;

		var handle = parser.CurrentState.Handle!.Value;
		var connectionData = ConnectionService.Get(handle);
		var ipAddress = connectionData?.Metadata.TryGetValue("InternetProtocolAddress", out var ip) == true ? ip : "unknown";
		var hostName = connectionData?.HostName ?? ipAddress;

		// Sitelock gate for the whole connect surface (character login, OTT/token login,
		// AND guest login below all count as a "game connection"). Checked before any username/
		// credential parsing so a blocked site never learns whether a name it tried is valid.
		if (SitelockMatcher.IsBlocked(Configuration.CurrentValue.SitelockRules.Rules, ipAddress, hostName, SitelockMatcher.ConnectFlag))
		{
			LogSitelockRefusal(username.Length > 0 ? username : "a player", ipAddress, hostName);
			await NotifyService.Notify(handle, "Access from your location is restricted.");
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (!await BeginLoginAttemptAsync(handle, ipAddress))
		{
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		try
		{
			return await ConnectAdmittedAsync(parser, handle, username, password, ipAddress, hostName, mode);
		}
		finally
		{
			LoginFailures.End(handle);
		}
	}

	/// <summary>The connect commands once the address may try: a guest, a token or a player.</summary>
	private async ValueTask<Option<CallState>> ConnectAdmittedAsync(IMUSHCodeParser parser, long handle, string username,
		string password, string ipAddress, string hostName, ConnectMode mode)
	{
		if (username.Equals("guest", StringComparison.OrdinalIgnoreCase))
		{
			return await HandleGuestLogin(parser, handle, ipAddress, hostName);
		}

		if (username.Equals("token", StringComparison.OrdinalIgnoreCase))
		{
			return password.StartsWith("nc1_", StringComparison.Ordinal)
				? await HandleNativeTokenLogin(parser, handle, password, ipAddress, hostName)
				: await HandleTokenLogin(parser, handle, password, ipAddress);
		}

		var nameItems = ArgHelpers.NameList(username).ToList();

		if (nameItems.Count != 1)
		{
			await TriggerLoginFailAsync(handle, ipAddress, "invalid player name", "#-1", username);
			await NotifyService.Notify(handle, NoSuchPlayer);
			return new CallState(ErrorMessages.Returns.PlayerNotFound);
		}

		var foundDB = nameItems.First() switch
		{
			DBRef dbref => await Mediator.Send(new GetObjectNodeQuery(dbref)) is AnySharpObject and SharpPlayer player
				? player
				: null,
			string name => await Mediator.CreateStream(new GetPlayerQuery(name)).FirstOrDefaultAsync()
		};

		if (foundDB is null)
		{
			await TriggerLoginFailAsync(handle, ipAddress, "player not found", "#-1", username);
			await NotifyService.Notify(handle, NoSuchPlayer);
			return new CallState(ErrorMessages.Returns.PlayerNotFound);
		}

		return await LoginPlayerAsync(parser, handle, ipAddress, foundDB, password, mode);
	}

	/// <summary>
	/// Fires SOCKET`LOGINFAIL as a system event.
	/// PennMUSH spec: socket`loginfail (descriptor, IP, count, reason, playerobjid, name)
	/// </summary>
	/// <remarks>
	/// A wrong name, password or token counts toward <c>connect_fail_limit</c>; any other refusal only
	/// reports the count, as PennMUSH's <c>mark_failed</c> and <c>count_failed</c> divide them.
	/// </remarks>
	private async ValueTask TriggerLoginFailAsync(long handle, string ipAddress, string reason, string playerObjid, string name,
		bool badCredentials = true)
		=> await EventService.TriggerEventAsync(SharpEvents.SocketLoginFail,
			null, // System event
			handle.ToString(),
			ipAddress,
			(badCredentials ? LoginFailures.Fail(handle) : LoginFailures.Count(ipAddress)).ToString(),
			reason,
			playerObjid,
			name);

	/// <summary>
	/// PennMUSH's <c>check_fails</c> (<c>src/player.c</c>): once an address has failed
	/// <c>connect_fail_limit</c> logins in ten minutes, it is told so and nothing else is tried. An
	/// admitted attempt holds its place in the count until the caller ends it.
	/// </summary>
	private async ValueTask<bool> BeginLoginAttemptAsync(long handle, string ipAddress)
	{
		if (LoginFailures.TryBegin(ipAddress, handle, Configuration.CurrentValue.Limit.ConnectFailLimit))
		{
			return true;
		}

		await NotifyService.Notify(handle, "This IP address has failed too many times. Please try again in 10 minutes.");
		return false;
	}

	/// <summary>Checks the password and the account, then binds the connection to the player and logs it in.</summary>
	private async ValueTask<Option<CallState>> LoginPlayerAsync(
		IMUSHCodeParser parser, long handle, string ipAddress, SharpPlayer foundDB, string password, ConnectMode mode)
	{
		var validPassword = PasswordService.PasswordIsValid(password, foundDB.PasswordHash);

		if (!validPassword && !string.IsNullOrEmpty(foundDB.PasswordHash)
			&& !await AccountPasswordMatchesAsync(foundDB, password))
		{
			await RecordFailedConnectAsync(handle, foundDB);
			await TriggerLoginFailAsync(handle, ipAddress, "invalid password", $"#{foundDB.Object.Key}", foundDB.Object.Name);
			await NotifyService.Notify(handle, "That is not the correct password.");
			return new CallState(ErrorMessages.Returns.InvalidPassword);
		}

		// Rehash legacy PennMUSH passwords to modern PBKDF2 format on successful login
		if (validPassword && PasswordService.NeedsRehash(foundDB.PasswordHash))
		{
			await PasswordService.RehashPasswordAsync(foundDB, password);
			Logger?.LogInformation("Rehashed legacy password for player #{Key}", foundDB.Object.Key);
		}

		if (await AccountRefusalAsync(foundDB.Object.DBRef) is { } refusal)
		{
			await TriggerLoginFailAsync(handle, ipAddress, "account not active", $"#{foundDB.Object.Key}", foundDB.Object.Name,
				badCredentials: false);
			await NotifyService.Notify(handle, refusal);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (await LoginsClosedAsync()
			&& !await PermissionService.CanLogin(new AnySharpObject(foundDB)))
		{
			// check_connect records a connect logins_disabled refuses as a failed one (src/bsd.c).
			await RecordFailedConnectAsync(handle, foundDB);
			await NotifyLoginsDisabledAsync(handle, new AnySharpObject(foundDB));
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (await SitelockRefusesPlayerAsync(handle, foundDB))
		{
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (await NoConnectRefusesAsync(handle, foundDB))
		{
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		var playerDbRef = new DBRef(foundDB.Object.Key, foundDB.Object.CreationTime);
		await ConnectionService.Bind(handle, playerDbRef);
		await ApplyConnectModeAsync(handle, foundDB, mode);

		await CompletePlayerLoginAsync(parser, handle, foundDB, playerDbRef);
		Logger?.LogDebug("Successful login and binding for {@person}", foundDB.Object);
		return new CallState(playerDbRef);
	}

	/// <summary>
	/// Whether <paramref name="password"/> is the password of the account that holds <paramref name="character"/>, so a
	/// character made on the portal, which has no password of its own, connects with its account's. A character on no
	/// account, or on a deleted account, one with no password or one whose password staff set to be changed at its next
	/// sign-in, checks a hash nothing matches instead, so a wrong
	/// password takes as long whether the character has an account or not.
	/// </summary>
	private async ValueTask<bool> AccountPasswordMatchesAsync(SharpPlayer character, string password)
	{
		var account = await AccountService.GetAccountForCharacterAsync(character.Object.DBRef);
		var accountHash = account is { Status: not AccountStatus.Deleted, MustChangePassword: false, PasswordHash: { Length: > 0 } hash }
			? hash
			: null;
		var matches = PasswordService.PasswordIsValid(password, accountHash ?? UnmatchedAccountHash);
		return accountHash is not null && matches;
	}

	/// <summary>The hash <see cref="AccountPasswordMatchesAsync"/> checks when there is no account password: of a random password, never shown.</summary>
	private string UnmatchedAccountHash => field ??= PasswordService.HashPassword(PasswordService.GenerateRandomPassword());

	/// <summary>
	/// What <c>cd</c>, <c>cv</c> and <c>ch</c> add to a plain <c>connect</c>: <c>cd</c> and <c>ch</c> hide
	/// the connection when the player may hide, <c>cd</c> sets <c>DARK</c> and <c>cv</c> clears it.
	/// </summary>
	private async ValueTask ApplyConnectModeAsync(long handle, SharpPlayer player, ConnectMode mode)
	{
		if (mode == ConnectMode.Normal)
		{
			return;
		}

		var connectedPlayer = new AnySharpObject(player);

		if (mode is ConnectMode.Dark or ConnectMode.Hidden && await connectedPlayer.CanHide())
		{
			ConnectionService.Update(handle, "Hidden", "1");
		}

		await (mode switch
		{
			ConnectMode.Dark => SetDarkOnConnectAsync(connectedPlayer),
			ConnectMode.Visible => ClearDarkOnConnectAsync(connectedPlayer),
			_ => ValueTask.CompletedTask
		});
	}

	/// <summary>
	/// PennMUSH's set_flag special-cases DARK: only a Wizard or a player with the Can_Dark power may
	/// set it on a living player (flags.c ~1793-1798) - cd must respect the same gate rather than
	/// force DARK on unconditionally.
	/// </summary>
	private async ValueTask SetDarkOnConnectAsync(AnySharpObject player)
	{
		if (await Mediator.Send(new GetObjectFlagQuery("DARK")) is { } darkFlag && await player.CanDark())
		{
			await Mediator.Send(new SetObjectFlagCommand(player, darkFlag));
		}
	}

	/// <summary>
	/// cv (clearing DARK) has no special case in PennMUSH - clearing your own flag only needs ordinary
	/// self-set permission, which every player already has - so it stays ungated here.
	/// </summary>
	private async ValueTask ClearDarkOnConnectAsync(AnySharpObject player)
	{
		if (await Mediator.Send(new GetObjectFlagQuery("DARK")) is { } darkFlag)
		{
			await Mediator.Send(new UnsetObjectFlagCommand(player, darkFlag));
		}
	}

	private async ValueTask<Option<CallState>> HandleTokenLogin(
		IMUSHCodeParser parser, long handle, string token, string ipAddress)
	{
		var playerDbRef = await OttStore.ValidateAndConsumeAsync(token);

		if (playerDbRef is null)
		{
			await TriggerLoginFailAsync(handle, ipAddress, "invalid or expired login token", "#-1", "token");
			await NotifyService.Notify(handle, "Invalid or expired login token.");
			Logger?.LogWarning("OTT login failed for handle {Handle} from {IP}: token invalid/expired", handle, ipAddress);
			return new CallState(ErrorMessages.Returns.InvalidPassword);
		}

		var playerNode = await Mediator.Send(new GetObjectNodeQuery(playerDbRef.Value));
		if (playerNode is not (AnySharpObject and SharpPlayer foundPlayer))
		{
			await NotifyService.Notify(handle, NoSuchPlayer);
			return new CallState(ErrorMessages.Returns.PlayerNotFound);
		}

		// A login token outlives the session that minted it by up to its lifetime; a ban in between still holds.
		if (await AccountRefusalAsync(foundPlayer.Object.DBRef) is { } refusal)
		{
			await NotifyService.Notify(handle, refusal);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (await LoginsClosedAsync()
			&& !await PermissionService.CanLogin(new AnySharpObject(foundPlayer)))
		{
			await NotifyLoginsDisabledAsync(handle, new AnySharpObject(foundPlayer));
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (await SitelockRefusesPlayerAsync(handle, foundPlayer))
		{
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (await NoConnectRefusesAsync(handle, foundPlayer))
		{
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		await ConnectionService.Bind(handle, playerDbRef.Value);

		await CompletePlayerLoginAsync(parser, handle, foundPlayer, playerDbRef.Value);
		Logger?.LogInformation("OTT login succeeded for player {Name} (#{Key}) from {IP}",
			foundPlayer.Object.Name, foundPlayer.Object.Key, ipAddress);
		return new CallState(playerDbRef.Value);
	}

	/// <summary>
	/// What a character is told when its account may not sign in (disabled, banned or closed), or null when
	/// it may. A character with no account is not refused here.
	/// </summary>
	private async ValueTask<string?> AccountRefusalAsync(DBRef player)
		=> await AccountService.GetAccountForCharacterAsync(player) is { IsActive: false } account
			? (await AccountService.UnavailableAsync(account)).Message
			: null;

	private async ValueTask<Option<CallState>> HandleGuestLogin(IMUSHCodeParser parser, long handle, string ipAddress, string hostName)
	{
		// Guest-specific sitelock gate, on top of (not instead of) the !connect gate
		// already applied in Connect() above — a site can allow normal logins but disallow guests.
		if (SitelockMatcher.IsBlocked(Configuration.CurrentValue.SitelockRules.Rules, ipAddress, hostName, SitelockMatcher.GuestFlag))
		{
			LogSitelockRefusal("a guest", ipAddress, hostName);
			await NotifyService.Notify(handle, "Access from your location is restricted.");
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (await LoginsClosedAsync())
		{
			await NotifyLoginsDisabledAsync(handle);
			return new CallState(ErrorMessages.Returns.PermissionDenied);
		}

		if (!Configuration.CurrentValue.Net.Guests)
		{
			await NotifyService.Notify(handle, "Guest logins are not enabled.");
			return new CallState(ErrorMessages.Returns.GuestLoginsDisabled);
		}

		var guestPlayers = await GuestCharacters.AllAsync(Mediator).ToListAsync();

		if (guestPlayers.Count == 0)
		{
			await TriggerLoginFailAsync(handle, ipAddress, "no guest characters available", "#-1", "guest", badCredentials: false);

			await NotifyService.Notify(handle, "Sorry, there are no guest characters available.");
			return new CallState(ErrorMessages.Returns.NoGuestCharacters);
		}

		var maxGuests = Configuration.CurrentValue.Limit.MaxGuests;

		SharpPlayer? selectedGuest = null;

		if (maxGuests == -1)
		{
			selectedGuest = await guestPlayers.ToAsyncEnumerable()
				.FirstOrDefaultAsync(async (guest, ct) =>
				{
					var guestDbRef = new DBRef(guest.Object.Key, guest.Object.CreationTime);
					return !await ConnectionService.Get(guestDbRef).AnyAsync(ct);
				});

			if (selectedGuest == null)
			{
				await TriggerLoginFailAsync(handle, ipAddress, "all guest characters in use", "#-1", "guest", badCredentials: false);

				await NotifyService.Notify(handle, "Sorry, all guest characters are currently in use.");
				return new CallState(ErrorMessages.Returns.AllGuestsInUse);
			}
		}
		else if (maxGuests == 0)
		{
			// No limit - use any guest (prefer first)
			selectedGuest = guestPlayers.First();
		}
		else
		{
			var totalGuestConnections = await guestPlayers.ToAsyncEnumerable()
				.Select((SharpPlayer guest, CancellationToken ct) =>
				{
					var guestDbRef = new DBRef(guest.Object.Key, guest.Object.CreationTime);
					return ConnectionService.Get(guestDbRef).CountAsync(ct);
				})
				.SumAsync();

			if (totalGuestConnections >= maxGuests)
			{
				await TriggerLoginFailAsync(handle, ipAddress, "maximum guest connections reached", "#-1", "guest", badCredentials: false);

				await NotifyService.Notify(handle, "Sorry, the maximum number of guest connections has been reached.");
				return new CallState(ErrorMessages.Returns.MaxGuestsReached);
			}

			SharpPlayer? leastUsedGuest = null;
			var minConnections = int.MaxValue;

			foreach (var guest in guestPlayers)
			{
				var guestDbRef = new DBRef(guest.Object.Key, guest.Object.CreationTime);
				var guestConnections = await ConnectionService.Get(guestDbRef).CountAsync();

				if (guestConnections < minConnections)
				{
					minConnections = guestConnections;
					leastUsedGuest = guest;
				}
			}

			selectedGuest = leastUsedGuest;
		}

		if (selectedGuest == null)
		{
			// This shouldn't happen, but handle it just in case
			await TriggerLoginFailAsync(handle, ipAddress, "unexpected guest selection failure", "#-1", "guest", badCredentials: false);

			await NotifyService.Notify(handle, "Sorry, there are no guest characters available.");
			return new CallState(ErrorMessages.Returns.GuestSelectionFailed);
		}

		var playerDbRef = new DBRef(selectedGuest.Object.Key, selectedGuest.Object.CreationTime);
		await ConnectionService.Bind(handle, playerDbRef);

		await CompletePlayerLoginAsync(parser, handle, selectedGuest, playerDbRef, isGuest: true);
		Logger?.LogDebug("Successful guest login for {@guest}", selectedGuest.Object);
		return new CallState(playerDbRef);
	}

	[SharpCommand(Name = "QUIT", Behavior = CommandBehavior.SOCKET | CommandBehavior.NoParse, MinArgs = 0, MaxArgs = 0, ParameterNames = [])]
	public async ValueTask<Option<CallState>> Quit(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var handle = parser.CurrentState.Handle!.Value;

		// PennMUSH's disconnect_player dumps the quit file to the leaving descriptor only. Sent to the
		// handle, not the player, so the character's other connections never see it; they are told
		// they partially disconnected (ConnectionStateEventHandler). At the connect screen there is no
		// player, and the message renders without one.
		var leaving = await parser.CurrentState.ExecutorObject(Mediator) is AnySharpObject found ? found : null;

		if (await MessageService.RenderAsync(GameMessage.Quit, handle, leaving) is MString quitText)
		{
			await NotifyService.Notify(handle, quitText);
		}

		await ConnectionService.Disconnect(handle);

		// Tell ConnectionServer to close the actual socket connection
		if (MessageBus != null)
		{
			await MessageBus.Publish(new DisconnectConnectionMessage(handle, "QUIT"));
		}

		return new None();
	}

	/// <summary>
	/// The zone <paramref name="player"/> reads times in: its own <c>TZ</c>, else its account's, as <c>timezone()</c>
	/// reads them; null when neither names a zone <c>when()</c> knows.
	/// </summary>
	private async ValueTask<string?> PlayerTimeZoneAsync(SharpPlayer player)
	{
		var self = new AnySharpObject(player);
		var written = await AttributeService.GetAttributeAsync(self, self, "TZ", IAttributeService.AttributeMode.Read, true) switch
		{
			SharpAttribute[] tz => tz.Last().Value.ToPlainText().Trim(),
			_ => await AccountTimeZoneAsync(player),
		};
		return written is { Length: > 0 } && TimeMarkup.TryParseZone(written, out _) ? written : null;
	}

	private async ValueTask<string?> AccountTimeZoneAsync(SharpPlayer player)
	{
		var token = ExecutionBudget.CurrentToken;
		var self = new AnySharpObject(player);
		return AccountHolders.ForAccount((await AccountService.GetAccountForCharacterAsync(player.Object.DBRef, token))?.Id) is DBRef reference
			&& await Mediator.Send(new GetAccountHolderQuery(reference), token) is SharpAccountHolder account
			&& await AttributeService.GetAttributeAsync(self, new AnySharpObject(account), "TZ", IAttributeService.AttributeMode.Read, false) is SharpAttribute[] tz
				? tz.Last().Value.ToPlainText().Trim()
				: null;
	}

	/// <summary>
	/// Query player flags and send output preferences to ConnectionServer
	/// </summary>
	private async Task SyncPlayerOutputPreferences(long handle, SharpObject player)
	{
		var ansiEnabled = await player.HasFlag("ANSI");
		var colorEnabled = await player.HasFlag("COLOR");
		var xterm256Enabled = await player.HasFlag("XTERM256");
		var truecolorEnabled = await player.HasFlag("TRUECOLOR");
		var showSeparators = await player.HasFlag("SHOW_SEPARATORS");
		var noAccents = await player.HasFlag("NOACCENTS");
		var keepAlive = await player.HasFlag("KEEPALIVE");

		if (MessageBus != null)
		{
			await MessageBus.Publish(new UpdatePlayerPreferencesMessage(
				handle,
				ansiEnabled,
				colorEnabled,
				xterm256Enabled,
				truecolorEnabled,
				showSeparators,
				noAccents,
				keepAlive
			));

			Logger?.LogDebug("Synced output preferences for handle {Handle}: ANSI={Ansi}, COLOR={Color}, XTERM256={Xterm}, TRUECOLOR={Truecolor}",
				handle, ansiEnabled, colorEnabled, xterm256Enabled, truecolorEnabled);
		}
	}

	/// <summary>
	/// Whether a login now needs a character that may log in while the game is closed: logins are off, or
	/// <c>max_logins</c> connections already have a player logged in (<see cref="ConnectedPlayers.IsGameFullAsync"/>).
	/// </summary>
	private async ValueTask<bool> LoginsClosedAsync()
		=> !Configuration.CurrentValue.Net.Logins
			|| await ConnectedPlayers.IsGameFullAsync(ConnectionService, Mediator, Configuration.CurrentValue.Limit.MaxLogins);

	/// <summary>
	/// PennMUSH's refusal of a login (<c>dump_messages</c>): while logins are off, the down message, then
	/// <c>@motd/down</c>'s, then the line that says why; while the game is full, <c>@motd/full</c>'s and the line
	/// that says so. <paramref name="player"/> is who was refused, when a password named one.
	/// </summary>
	private async ValueTask NotifyLoginsDisabledAsync(long handle, AnySharpObject? player = null)
	{
		if (Configuration.CurrentValue.Net.Logins)
		{
			if ((await ObjectDataService.GetExpandedServerDataAsync<MotdData>())?.FullMotd is { Length: > 0 } fullMotd)
			{
				await NotifyService.Notify(handle, fullMotd);
			}

			await NotifyService.Notify(handle, "The game is full. Try again later.");
			return;
		}

		if (await MessageService.RenderAsync(GameMessage.Down, handle, player) is MString downText)
		{
			await NotifyService.Notify(handle, downText);
		}

		if ((await ObjectDataService.GetExpandedServerDataAsync<MotdData>())?.DownMotd is { Length: > 0 } downMotd)
		{
			await NotifyService.Notify(handle, downMotd);
		}

		await NotifyService.Notify(handle, "Logins are disabled.");
	}

	/// <summary>
	/// PennMUSH <c>create_player</c> (<c>src/player.c:562</c>): a character made from a site whose sitelock
	/// rule carries <c>suspect</c> is set SUSPECT, without the connection's log line.
	/// </summary>
	private async ValueTask MarkSuspectCreationAsync(long handle, AnySharpObject player)
	{
		var (ipAddress, hostName) = ConnectionOrigin(handle);
		if (!SitelockMatcher.Applies(Configuration.CurrentValue.SitelockRules.Rules, ipAddress, hostName,
				SitelockMatcher.SuspectOption)
			|| await Mediator.Send(new GetObjectFlagQuery("SUSPECT")) is not { } suspect)
		{
			return;
		}

		await Mediator.Send(new SetObjectFlagCommand(player, suspect));
	}

	/// <summary>
	/// The shared post-login sequence run after a handle is bound to <paramref name="player"/>:
	/// syncs output preferences, shows login messages, announces the connection, queues the connect
	/// events and hooks, and performs auto-look. Identical across
	/// CONNECT (name/password and OTT token) and the account-mode CREATE/PLAY commands; guest logins
	/// share the same sequence but additionally show the guest file, hence <paramref name="isGuest"/>.
	/// </summary>
	private async ValueTask CompletePlayerLoginAsync(
		IMUSHCodeParser parser, long handle, SharpPlayer player, DBRef playerRef, bool isGuest = false)
	{
		if (await HostLocksOutLoginAsync(handle, player)) return;
		await MarkSuspectSiteAsync(handle, player);
		// PennMUSH check_connect (src/bsd.c:4369-4377): announce_connect queues PLAYER`CONNECT and the
		// ACONNECT hooks, then the look runs in place. The events and hooks below are queue entries of
		// their own, each with its own time limit, so none of them can run the login out of time; they
		// run after the look.
		await SyncPlayerOutputPreferences(handle, player.Object);
		// After the flags, which set the preferences the theme joins; null clears a theme the socket kept.
		// A THEME that no longer reads (set by hand, naming a theme since disabled or removed, or code that
		// works out to nothing usable) is not sent; the player is told why after the login messages, and
		// layouts use the game's theme meanwhile.
		var theme = await PlayerThemeAsync(parser, new AnySharpObject(player));
		var unreadable = theme is Error<string> error ? error.Value : null;
		await MessageBus.Publish(new UpdateThemeMessage(handle, theme is string spec ? spec : null));
		await MessageBus.Publish(new UpdateTimeZoneMessage(handle, await PlayerTimeZoneAsync(player)));

		// The portal's background terminal is not the player entering the game: it is bound quietly, with
		// no messages, announcements, hooks, events, LAST bookkeeping or look.
		if (ConnectionService.Get(handle)?.PresenceClass == PresenceClasses.Portal) return;

		await ShowPostLoginMessages(handle, new AnySharpObject(player), isGuest);
		if (unreadable is not null)
		{
			await NotifyService.NotifyLocalized(handle, nameof(ErrorMessages.Notifications.ThemeUnreadableFormat), null, unreadable);
		}

		// Trigger PLAYER`CONNECT event - PennMUSH compatible
		// PennMUSH spec: player`connect (objid, number of connections, descriptor)
		var connectionCount = await ConnectionService.Get(playerRef).CountAsync(c => c.PresenceClass != PresenceClasses.Portal);
		await EventService.TriggerEventAsync(SharpEvents.PlayerConnect,
			playerRef,
			$"#{player.Object.Key}",
			connectionCount.ToString(),
			handle.ToString());

		await ConnectionAnnounceService.AnnounceConnectAsync(
			new AnySharpObject(player), connectionCount, ConnectionService.Get(handle)?.IsHidden ?? false);
		using (LoginOutput.To(playerRef, handle))
		{
			await CheckLastAsync(handle, player, isGuest);
			// check_connect's queue_eol: a blank line on this connection before the mail report.
			await NotifyService.Notify(handle, " ");
			if (await CommandPermission.Value.CanRunAsync(new AnySharpObject(player), "@MAIL"))
			{
				await CheckAllMailAsync(player);
			}
		}

		// The player's own channel list, which a fresh connection has not been sent yet.
		await EventService.TriggerEventAsync(SharpEvents.PlayerChannels,
			playerRef,
			player.Object.DBRef.ToString(),
			"connect",
			string.Empty);

		// Refresh everyone in the room the player just appeared in.
		var connectRoomContainer = await player.Location.WithCancellation(CancellationToken.None);
		await EventService.TriggerEventAsync(SharpEvents.RoomContents,
			playerRef,
			connectRoomContainer.Object().DBRef.ToString(),
			"connect");

		using (LoginOutput.To(playerRef, handle))
		{
			await LookAfterLoginAsync(parser, handle, player);
		}

		// check_connect (src/bsd.c:4380): after the look, a player set ON-VACATION is reminded of it. The login line's
		// budget may already be spent on the server's work before the look; this is the server's too.
		if (await player.Object.HasFlag("ON-VACATION", CancellationToken.None))
		{
			await NotifyService.Notify(handle, ErrorMessages.Notifications.WelcomeBackFromVacation);
		}
	}

	/// <summary>
	/// The look a login ends with, the one evaluation it does (the room's and player's formats), under a
	/// <c>queue_entry_cpu_time</c> limit of its own: the login line itself is not timed (see
	/// <c>TaskScheduler.RunsSoftcode</c>), so the server's login work before it cannot spend the player's
	/// limit. Running out tells the player "CPU usage exceeded.", unless QUIET, as a queue entry's would.
	/// </summary>
	private async ValueTask LookAfterLoginAsync(IMUSHCodeParser parser, long handle, SharpPlayer player)
	{
		using var budget = ExecutionBudget.FromMilliseconds(Configuration.CurrentValue.Limit.QueueEntryCpuTime,
			ExecutionBudget.Current?.CancelledBy ?? CancellationToken.None);
		using (budget.Enter())
		{
			try
			{
				await parser.FromState(parser.CurrentState with { ExecutionBudget = budget })
					.CommandParse(handle, ConnectionService, MarkupText.Plain("look"));
				// The look's output carries this budget's token, and ending the budget cancels it: publish it first.
				await OutputBatch.FlushAsync();
			}
			catch (OperationCanceledException) when (budget.IsExpired) { }
		}

		if (budget.IsExpired && !await player.Object.HasFlag("QUIET"))
		{
			await NotifyService.NotifyLocalized(player.Object.DBRef, nameof(ErrorMessages.Notifications.CpuUsageExceeded), null);
		}
	}

	/// <summary>
	/// PennMUSH <c>check_last</c> (<c>src/player.c:651-692</c>), run right after announce_connect: tells a
	/// non-guest where and when they last connected, and where their last failed connect came from (on the
	/// connection that logged in, where Penn's notify_format reaches every one; see <see cref="LoginOutput"/>), then
	/// records this connect in <c>LAST</c>, <c>LASTSITE</c> and <c>LASTIP</c> and clears <c>LASTFAILED</c>.
	/// The writes are God's, as Penn's <c>atr_add(..., GOD, 0)</c> are: the attributes are wizard-flagged.
	/// The paycheck Penn gives on the first connect of a day is not ported.
	/// </summary>
	private async ValueTask CheckLastAsync(long handle, SharpPlayer player, bool isGuest)
	{
		var playerRef = player.Object.DBRef;
		var last = await PlainAttributeAsync(playerRef, "LAST");
		if (!isGuest && last is not null)
		{
			if (await PlainAttributeAsync(playerRef, "LASTSITE") is { } lastSite)
			{
				await NotifyService.NotifyLocalized(playerRef, nameof(ErrorMessages.Notifications.LastConnectFormat), null,
					lastSite, last);
			}

			if (await PlainAttributeAsync(playerRef, "LASTFAILED") is { Length: > 2 } lastFailed)
			{
				await NotifyService.NotifyLocalized(playerRef, nameof(ErrorMessages.Notifications.LastFailedConnectFormat), null,
					lastFailed);
			}
		}

		if (await HelperFunctions.GetGod(Mediator) is not SharpPlayer god) return;
		var connection = ConnectionService.Get(handle);
		await Mediator.Send(new SetAttributeCommand(playerRef, ["LAST"], MarkupText.Plain(ConnectRecord.Now()), god));
		await Mediator.Send(new SetAttributeCommand(playerRef, ["LASTSITE"],
			MarkupText.Plain(connection?.HostName ?? string.Empty), god));
		await Mediator.Send(new SetAttributeCommand(playerRef, ["LASTIP"],
			MarkupText.Plain(connection?.InternetProtocolAddress ?? string.Empty), god));
		await Mediator.Send(new SetAttributeCommand(playerRef, ["LASTFAILED"], MarkupText.Plain(" "), god));
	}

	/// <summary>
	/// PennMUSH <c>check_all_mail</c> (<c>src/extmail.c</c>), run at login when the player may use <c>@mail</c>: one
	/// line for each folder holding mail, in folder order, with a warning when the inbox is within five messages of
	/// the player's limit, or a line saying there is no mail at all.
	/// </summary>
	private async ValueTask CheckAllMailAsync(SharpPlayer player)
	{
		var folders = await MailFolders.LoadAsync(ObjectDataService, player);
		var counts = (await Mediator.CreateStream(new GetAllMailListQuery(player)).ToArrayAsync())
			.Select(mail => (Number: folders.NumberOf(mail.Folder) is int number ? number : -1, Mail: mail))
			.Where(entry => entry.Number >= 0)
			.GroupBy(entry => entry.Number, entry => entry.Mail)
			.Select(folder => (Number: folder.Key, Mail: folder.ToArray()))
			.OrderBy(folder => folder.Number)
			.ToArray();

		if (counts.Length == 0)
		{
			// Penn's "\nMAIL: You have no mail.\n", as a [MAIL] notice: a line's own trailing newline is not sent, so the
			// blank line after it is a line of its own.
			await NotifyService.Notify(player.Object.DBRef,
				MarkupText.Concat([MarkupText.NewLine, NoticeMarkup.Message("MAIL", "You have no mail.")]));
			await NotifyService.Notify(player.Object.DBRef, " ");
			return;
		}

		foreach (var (number, mail) in counts)
		{
			var unread = mail.Count(message => !message.Cleared && !message.Read);
			var cleared = mail.Count(message => message.Cleared);
			await NotifyService.Notify(player.Object.DBRef,
				NoticeMarkup.Message("MAIL", MarkupText.Concat([
					MarkupText.Plain($"{mail.Length} messages in "),
					ServerLayout.CommandLink($"folder {number} [{folders.DisplayName(number)}]", MailLinks.List(number)),
					MarkupText.Plain($" ({unread} unread, {cleared} cleared).")])));

			if (number == 0 && await MailDelivery.MailLimitAsync(AttributeService, Configuration, player) is var limit
					&& mail.Length + 5 > limit)
			{
				await NotifyService.Notify(player.Object.DBRef,
					NoticeMarkup.Message("MAIL", $"Limit on inbox messages is {limit}!", NoticeKind.Warn));
			}
		}
	}

	/// <summary>
	/// PennMUSH <c>check_lastfailed</c> (<c>src/player.c</c>): a wrong password, or a login refused while logins are
	/// disabled, records where it came from and when in <c>LASTFAILED</c>, which the next login reports. God's write, as <see cref="CheckLastAsync"/>'s are.
	/// </summary>
	private async ValueTask RecordFailedConnectAsync(long handle, SharpPlayer player)
	{
		if (await HelperFunctions.GetGod(Mediator) is not SharpPlayer god) return;
		var host = ConnectionService.Get(handle)?.HostName ?? string.Empty;
		await Mediator.Send(new SetAttributeCommand(player.Object.DBRef, ["LASTFAILED"],
			MarkupText.Plain($"{host} on {ConnectRecord.Now()}"), god));
	}

	/// <summary>An attribute's plain value on the object itself (Penn's <c>atr_get_noparent</c>), or null.</summary>
	private async ValueTask<string?> PlainAttributeAsync(DBRef dbref, string name)
		=> await Mediator.CreateStream(new GetAttributeQuery(dbref, [name])).LastOrDefaultAsync() is { } attribute
			? attribute.Value.ToPlainText()
			: null;

	/// <summary>
	/// Shows the post-login messages: the MOTD, the wizard MOTD to wizards and royalty, the guest message to a
	/// guest, and to any other character on no account the message saying what one is for. An <c>@motd</c> or
	/// <c>@wizmotd</c> stands in for its message while it is set.
	/// </summary>
	private async Task ShowPostLoginMessages(long handle, AnySharpObject player, bool isGuest = false)
	{
		var motdData = await ObjectDataService.GetExpandedServerDataAsync<MotdData>();

		await ShowAsync(GameMessage.Motd, motdData?.ConnectMotd);

		if (await player.IsWizard() || await player.IsRoyalty())
		{
			await ShowAsync(GameMessage.WizMotd, motdData?.WizardMotd);
		}

		if (isGuest)
		{
			await ShowAsync(GameMessage.Guest, null);
		}
		else if (await AccountService.GetAccountForCharacterAsync(player.Object().DBRef) is null)
		{
			await ShowAsync(GameMessage.NoAccount, null);
		}

		async ValueTask ShowAsync(GameMessage message, string? temporary)
		{
			if (!string.IsNullOrWhiteSpace(temporary))
			{
				await NotifyService.Notify(handle, temporary);
			}
			else if (await MessageService.RenderAsync(message, handle, player) is MString text)
			{
				await NotifyService.Notify(handle, text);
			}
		}
	}

	/// <summary>
	/// A quoted name takes the rest of the line as its password, so an account passphrase with spaces connects; an
	/// unquoted one takes the last word.
	/// </summary>
	[GeneratedRegex("^(?<User>\"(?:.+?)\")(?:\\s+(?<Password>.+))?$|^(?<User>.+?)(?:\\s+(?<Password>\\S+))?$")]
	private static partial Regex ConnectionPattern();
}
