using System.Globalization;
using Mediator;
using SharpMUSH.Configuration.Mssp;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <inheritdoc />
/// <remarks>
/// The server's own variables are PennMUSH <c>report_mssp()</c>'s (<c>src/bsd.c</c>) — NAME, PLAYERS,
/// UPTIME, PORT, SSL, PUEBLO, CODEBASE, FAMILY, WEBSITE — plus mudstandards.org's WEBSOCKET and the character sets and protocols the
/// connection server negotiates on every telnet connection. CREATED, WIKI and INTERMUD are the
/// administrator's to set, and the server fills them in where it knows them
/// (<see cref="MsspVariable.ServerFill"/>).
/// </remarks>
public sealed class MsspReportService(
	IOptionsWrapper<SharpMUSHOptions> options,
	IConnectionService connections,
	IMediator mediator,
	IExpandedObjectDataService serverData,
	TelnetListeners listeners) : IMsspReportService
{
	/// <summary>
	/// What the connection server negotiates on every telnet connection, so a game cannot switch it off
	/// (<c>TelnetServer</c>: GMCP, MSDP, MCCP and CHARSET are registered unconditionally, and the
	/// renderer writes ANSI, xterm 256 and 24-bit colour for any client that asks).
	/// </summary>
	private static readonly string[] AlwaysSupported = ["ANSI", "UTF-8", "XTERM 256 COLORS", "XTERM TRUE COLORS", "GMCP", "MSDP", "MCCP"];

	public async ValueTask<IReadOnlyList<MsspReportedVariable>> BuildAsync()
	{
		var current = options.CurrentValue;
		var net = current.Net;
		var uptime = await serverData.GetExpandedServerDataAsync<UptimeData>();
		var players = await ConnectedPlayers.CountAsync(connections, mediator, current.Cosmetic.CountAll);
		var ports = listeners.Advertised(net);

		var server = new Dictionary<string, string[]>(StringComparer.Ordinal)
		{
			["NAME"] = [net.MudName],
			["PLAYERS"] = [Number(players)],
			["UPTIME"] = [Number((uptime?.StartTime ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds())],
			["CODEBASE"] = [$"SharpMUSH {Generated.VersionInfo.SharpMUSHVersion}"],
			["FAMILY"] = ["TinyMUD"],
			["PORT"] = [Number(ports.Telnet)],
			// Preferred last, as the CHARSET option offers them (TelnetServer.WithCharsetOrder).
			["CHARSET"] = ["ISO-8859-1", "UTF-8"],
			["MXP"] = [Flag(net.Mxp)],
			["PUEBLO"] = [Flag(net.Pueblo)]
		};

		if (ports.Tls is { } tls)
		{
			server["SSL"] = [Number(tls)];
		}

		if (!string.IsNullOrWhiteSpace(net.MudUrl))
		{
			server["WEBSITE"] = [net.MudUrl];
		}

		if (TelnetWebSocket(net.MudUrl) is { } webSocket)
		{
			server["WEBSOCKET"] = [webSocket];
		}

		foreach (var name in AlwaysSupported)
		{
			server[name] = ["1"];
		}

		var filled = await FilledAsync(net.MudUrl);
		var settings = MsspCatalog.Normalize(current.Mssp.Variables, out _);

		var catalogued = MsspCatalog.All
			.Select(variable => (variable.Name, Values: variable.ReportedByServer
				? server.GetValueOrDefault(variable.Name)
				: Combine(variable, settings.GetValueOrDefault(variable.Name), filled.GetValueOrDefault(variable.Name))))
			.Where(entry => entry.Values is { Length: > 0 })
			.Select(entry => new MsspReportedVariable(entry.Name, entry.Values!));
		var others = settings
			.Where(entry => MsspCatalog.Find(entry.Key) is null)
			.Select(entry => new MsspReportedVariable(entry.Key, entry.Value));

		return [.. catalogued, .. others];
	}

	/// <summary>
	/// The values the server knows for variables the administrator can also set: the year Room Zero was
	/// created (the world's own creation, which a PennMUSH import carries over from the source), the
	/// portal's wiki, and I3 once the game has joined Intermud-3.
	/// </summary>
	private async ValueTask<Dictionary<string, string[]>> FilledAsync(string? website)
	{
		var filled = new Dictionary<string, string[]>(StringComparer.Ordinal);

		if (await mediator.Send(new GetObjectNodeQuery(new DBRef(0))) is AnySharpObject roomZero)
		{
			var year = DateTimeOffset.FromUnixTimeMilliseconds(roomZero.Object().CreationTime).UtcDateTime.Year;
			filled["CREATED"] = [Number(year)];
		}

		if (Uri.TryCreate(website, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
		{
			filled["WIKI"] = [$"{uri.Scheme}://{uri.Authority}/wiki"];
		}

		if (await serverData.GetExpandedServerDataAsync<IntermudListingData>() is { Enabled: true })
		{
			filled["INTERMUD"] = ["I3"];
		}

		return filled;
	}

	/// <summary>The administrator's values and the server's, as <see cref="MsspVariable.ServerFill"/> says to put them together.</summary>
	private static string[]? Combine(MsspVariable variable, string[]? set, string[]? known) => variable.ServerFill switch
	{
		MsspServerFill.UntilSet => set ?? known,
		MsspServerFill.Added when known is not null =>
			[.. set ?? [], .. known.Where(value => !(set ?? []).Contains(value, StringComparer.OrdinalIgnoreCase))],
		_ => set
	};

	/// <summary>
	/// The mudstandards.org WEBSOCKET variable: telnet over WebSocket, which every deployment's proxy serves at
	/// <c>/telnet</c> on the portal's address (<c>mud_url</c>, which setup fills in with that address).
	/// Null when <c>mud_url</c> is not an http or https address.
	/// </summary>
	private static string? TelnetWebSocket(string? website) =>
		Uri.TryCreate(website, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
			? $"{(uri.Scheme == "https" ? "wss" : "ws")}://{uri.Authority}/telnet"
			: null;

	private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

	private static string Flag(bool value) => value ? "1" : "0";
}
