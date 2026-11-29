using System.Security.Cryptography;
using System.Text;

namespace SharpMUSH.Library.Push;

/// <summary>
/// Which push endpoints the server sends to. A subscription's endpoint comes from the browser, and every browser
/// family names its own push service (Chromium forks too), so any HTTPS URL without a user name or password is
/// taken. What keeps a signed-in player from making the server POST into its own network is the web push HTTP
/// client, which connects only to public addresses (<c>WebPush:PrivateHosts</c> names the exceptions).
/// </summary>
public static class PushEndpoints
{
	/// <summary>
	/// The push services of the browsers most in use: Chrome and other Chromium browsers (FCM), Firefox (Mozilla
	/// autopush), Safari (Apple) and Edge on Windows (WNS). Any HTTPS push service is taken; this lists only examples.
	/// </summary>
	public static readonly IReadOnlyList<string> KnownHosts =
	[
		"fcm.googleapis.com",
		"updates.push.services.mozilla.com",
		"web.push.apple.com",
		"*.push.apple.com",
		"*.notify.windows.com"
	];

	/// <summary>The same as <see cref="IsAllowed(string)"/>: any HTTPS push service is taken, so <paramref name="additionalHosts"/> is not read.</summary>
	public static bool IsAllowed(string endpoint, IEnumerable<string> additionalHosts) => IsAllowed(endpoint);

	/// <summary>Whether <paramref name="endpoint"/> is an HTTPS URL of at most 2048 characters with no user name or password.</summary>
	public static bool IsAllowed(string endpoint)
		=> endpoint.Length <= 2048
			&& Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
			&& uri.Scheme == Uri.UriSchemeHttps
			&& uri.UserInfo.Length == 0;

	/// <summary>A subscription's id: the SHA-256 of its endpoint, base64url.</summary>
	public static string IdOf(string endpoint)
		=> System.Buffers.Text.Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));

	/// <summary>Which VAPID key a subscription was made with: the first 12 bytes of the SHA-256 of its public key, base64url.</summary>
	public static string KeyIdOf(byte[] publicKey)
		=> System.Buffers.Text.Base64Url.EncodeToString(SHA256.HashData(publicKey).AsSpan(0, 12));
}
