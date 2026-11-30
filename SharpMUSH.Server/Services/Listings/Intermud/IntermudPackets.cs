using System.Globalization;

namespace SharpMUSH.Server.Services.Listings.Intermud;

/// <summary>A router: its name, starting with <c>*</c>, and its address.</summary>
public sealed record IntermudRouter(string Name, string Host, int Port)
{
	/// <summary>
	/// <c>*i4</c>, the router mu*index joined, where a game's entry also reaches mu*index. mu*index's
	/// <c>docs/i3-recommendation.md</c> has the measurements.
	/// </summary>
	public static readonly IntermudRouter Default = new("*i4", "204.209.44.3", 8080);

	/// <summary>The other router on the same network, run by LPMuds.net.</summary>
	public static readonly IntermudRouter Dalet = new("*dalet", "97.107.133.86", 8787);

	public override string ToString() => $"{Name} {Host} {Port.ToString(CultureInfo.InvariantCulture)}";

	/// <summary>Reads <c>*name host port</c>, or <c>*name host:port</c>.</summary>
	public static IntermudRouter? Parse(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}

		var parts = text.Trim().Split([' ', ':'], StringSplitOptions.RemoveEmptyEntries);
		return parts is [var name, var host, var port]
					 && name.StartsWith('*') && name.Length > 1
					 && int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and <= 65535
			? new IntermudRouter(name, host, number)
			: null;
	}
}

/// <summary>What this game tells the network about itself in <c>startup-req-3</c>.</summary>
/// <param name="MudName">The name, registered permanently on first connect.</param>
/// <param name="Password">The router-issued password, 0 on first connect.</param>
/// <param name="MudlistId">The id of the last mud list received, so the router sends only changes.</param>
/// <param name="PlayerPort">
/// The telnet port. mu*index binds an Intermud-3 entry to a game by (address, port), so this must be the
/// port players connect to, from the same address the router sees this connection come from.
/// </param>
/// <param name="Version">The engine's version, sent as the driver.</param>
/// <param name="OpenStatus">One of the spec's words: <c>open</c>, <c>closed</c>, <c>restricted</c>, <c>mudlib development</c>.</param>
/// <param name="AdminEmail">MSSP CONTACT, published to every mud on the network.</param>
public sealed record IntermudIdentity(
	string MudName,
	long Password,
	long MudlistId,
	int PlayerPort,
	string Version,
	string OpenStatus,
	string AdminEmail);

/// <summary>A packet read off the router, as much of it as this game uses.</summary>
public abstract record IntermudPacket
{
	/// <summary>The router accepted the game: its password and the routers it may use.</summary>
	public sealed record StartupReply(long Password, IReadOnlyList<IntermudRouter> Routers) : IntermudPacket;

	/// <summary>A mud list, whole or changes only.</summary>
	/// <param name="Id">The list's id, sent back on the next connect.</param>
	/// <param name="Muds">Each named mud: true when up, false when down or removed.</param>
	public sealed record Mudlist(long Id, IReadOnlyDictionary<string, bool> Muds) : IntermudPacket;

	/// <summary>Another mud asks who is on.</summary>
	public sealed record WhoRequest(string FromMud, string FromUser) : IntermudPacket;

	/// <summary>The router or a mud reports a failure.</summary>
	public sealed record Error(string Code, string Message, string? Concerning) : IntermudPacket;

	/// <summary>Anything this game does not use: channels, tells, and so on.</summary>
	public sealed record Other(string Type) : IntermudPacket;
}

/// <summary>
/// The packets of Intermud-3 this game speaks, built and read as <see cref="MudMode"/> values. The
/// layouts are the I3 v3 specification's (mudstandards.org/intermud/intermud3).
/// </summary>
public static class IntermudPackets
{
	private const int Ttl = 5;

	/// <summary>
	/// <c>startup-req-3</c>. Advertises <c>who</c> alone: mu*index measured that <c>*i4</c> silently drops a
	/// startup that offers no service, and <c>who</c> is the one a listing needs.
	/// </summary>
	public static List<object?> StartupRequest(IntermudIdentity identity, IntermudRouter router) =>
	[
		"startup-req-3", Ttl, identity.MudName, 0, router.Name, 0,
		identity.Password, identity.MudlistId, 0L,
		identity.PlayerPort, 0, 0,
		"SharpMUSH", "SharpMUSH", identity.Version, "MUSH", identity.OpenStatus, identity.AdminEmail,
		new Dictionary<string, object?> { ["who"] = 1 },
		0
	];

	/// <summary><c>who-reply</c>: each player's name and idle seconds.</summary>
	public static List<object?> WhoReply(string mudName, IntermudPacket.WhoRequest request,
		IEnumerable<(string Name, long IdleSeconds)> players) =>
	[
		"who-reply", Ttl, mudName, 0, request.FromMud, request.FromUser,
		players.Select(player => (object?)new List<object?> { player.Name, player.IdleSeconds, "" }).ToList()
	];

	/// <summary>Reads what this game needs from one packet; null when it is not a packet at all.</summary>
	public static IntermudPacket? Parse(object? value)
	{
		if (value is not List<object?> { Count: >= 6 } packet || packet[0] is not string type)
		{
			return null;
		}

		return type switch
		{
			"startup-reply" when packet.Count >= 8 => new IntermudPacket.StartupReply(
				Number(packet[7]), Routers(packet[6])),
			"mudlist" when packet.Count >= 8 => new IntermudPacket.Mudlist(Number(packet[6]), Muds(packet[7])),
			"who-req" => new IntermudPacket.WhoRequest(packet[2] as string ?? "", packet[3] as string ?? ""),
			"error" when packet.Count >= 8 => new IntermudPacket.Error(
				packet[6] as string ?? "", packet[7] as string ?? "",
				packet.Count > 8 && packet[8] is List<object?> { Count: > 0 } about ? about[0] as string : null),
			_ => new IntermudPacket.Other(type)
		};
	}

	private static long Number(object? value) => value is long number ? number : 0;

	private static List<IntermudRouter> Routers(object? value) =>
		value is not List<object?> routers
			? []
			: routers.OfType<List<object?>>()
				.Select(entry => entry is [string name, string address, ..] ? IntermudRouter.Parse($"{name} {address}") : null)
				.OfType<IntermudRouter>()
				.ToList();

	/// <summary>
	/// A mud is up when its entry's first field, its state, is -1; an entry of 0 removes the mud. Keys
	/// that are not strings are skipped.
	/// </summary>
	private static Dictionary<string, bool> Muds(object? value)
	{
		var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
		if (value is not Dictionary<object, object?> muds)
		{
			return result;
		}

		// Assigned rather than added: two names differing only in case are one mud to a router.
		foreach (var (key, entry) in muds)
		{
			if (key is string name)
			{
				result[name] = entry is List<object?> { Count: > 0 } info && info[0] is -1L;
			}
		}

		return result;
	}
}
