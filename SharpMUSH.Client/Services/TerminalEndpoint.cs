namespace SharpMUSH.Client.Services;

/// <summary>
/// Derives the terminal WebSocket endpoint from the portal's own origin, so it survives a reverse
/// proxy: the connection server is reached at the portal's own <c>/ws</c>. A dev run is the one
/// exception. Its portal and connection server listen apart, so appsettings.Development.json names
/// the connection server under <see cref="ConfigurationKey"/>, and a loopback portal uses that. A
/// published image never loads that file, so a container reached on localhost, on any port, uses its
/// own front door.
/// </summary>
public static class TerminalEndpoint
{
	public const string ConfigurationKey = "TerminalAddress";

	private static string? _devAddress;

	/// <summary>Sets the dev connection server, once at startup, from configuration.</summary>
	public static void UseDevAddress(string? address) =>
		_devAddress = string.IsNullOrWhiteSpace(address) ? null : address;

	public static string Resolve(string portalBaseUri) => Resolve(portalBaseUri, _devAddress);

	public static string Resolve(string portalBaseUri, string? devAddress)
	{
		var baseUri = new Uri(portalBaseUri);
		if (baseUri.IsLoopback && !string.IsNullOrWhiteSpace(devAddress))
			return devAddress;
		var scheme = baseUri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
		return $"{scheme}://{baseUri.Authority}/ws";
	}
}
