namespace SharpMUSH.Client.Services;

/// <summary>
/// Derives the terminal WebSocket endpoint from the portal's own origin, so it survives a reverse
/// proxy. Only the dev launch profiles, which serve the portal on its own loopback ports while the
/// connection server listens apart on :4202, map to that dev connection server. Any other origin,
/// loopback included (a container that publishes its front door on localhost), is the connection
/// server's own front door.
/// </summary>
public static class TerminalEndpoint
{
	private static readonly HashSet<int> DevPortalPorts = [5284, 7102, 8080, 8081];

	public static string Resolve(string portalBaseUri)
	{
		var baseUri = new Uri(portalBaseUri);
		if (baseUri.IsLoopback && DevPortalPorts.Contains(baseUri.Port))
			return "ws://localhost:4202/ws";
		var scheme = baseUri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
		return $"{scheme}://{baseUri.Authority}/ws";
	}
}
