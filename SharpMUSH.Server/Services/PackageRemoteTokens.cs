using System.Net;
using System.Security.Cryptography;
using System.Text;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// The access token a package remote signs in with, for a private repository. It is a secret in
/// <see cref="ISecretStore"/> named for the remote (<see cref="SecretName"/>), so it is stored encrypted, never shown
/// again, and an operator can supply it from the environment instead. The token is sent only to the remote's own
/// host, and only over HTTPS (plain HTTP to the server's own machine excepted).
/// </summary>
public static class PackageRemoteTokens
{
	/// <summary>The prefix of every remote's token secret.</summary>
	public const string SecretPrefix = "packages.remote.";

	/// <summary>The user name sent with a token that does not name one: what GitHub expects for any token.</summary>
	public const string DefaultUserName = "x-access-token";

	/// <summary>
	/// The secret holding <paramref name="remoteName"/>'s token: <c>packages.remote.</c>, then the name in lower case
	/// with every run of other characters written as one <c>.</c>. <c>Acme Private</c> is
	/// <c>packages.remote.acme.private</c>. A name with no letter or digit in it is named by a hash.
	/// </summary>
	public static string SecretName(string remoteName)
	{
		var parts = new List<string>();
		var part = new StringBuilder();
		foreach (var c in remoteName.ToLowerInvariant())
		{
			if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
			{
				part.Append(c);
			}
			else if (part.Length > 0)
			{
				parts.Add(part.ToString());
				part.Clear();
			}
		}

		if (part.Length > 0)
		{
			parts.Add(part.ToString());
		}

		var slug = string.Join('.', parts);
		if (slug.Length == 0)
		{
			slug = "r" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(remoteName)))[..12].ToLowerInvariant();
		}

		var room = SecretNames.MaxLength - SecretPrefix.Length;
		return SecretPrefix + (slug.Length <= room ? slug : slug[..room].TrimEnd('.'));
	}

	/// <summary>
	/// Where <paramref name="secretName"/>'s value comes from. <see cref="ISecretStore.ListAsync"/> leaves out a name that
	/// nothing declares or stores, so a token given only from outside the game, as an environment variable or a file,
	/// is looked for the way the store looks for it.
	/// </summary>
	public static SecretStatus Status(IReadOnlyList<SecretStatus> listed, SecretStoreOptions options, string secretName)
		=> listed.FirstOrDefault(status => status.Name == secretName) ?? Outside(options, secretName);

	private static SecretStatus Outside(SecretStoreOptions options, string secretName)
	{
		var variable = SecretNames.EnvironmentVariable(secretName);
		if (options.Environment(variable) is { Length: > 0 })
		{
			return Unstored(secretName, SecretSource.Environment, variable);
		}

		var path = Path.Join(options.FilesPath, secretName);
		try
		{
			return File.Exists(path) && File.ReadAllText(path).TrimEnd('\r', '\n').Length > 0
				? Unstored(secretName, SecretSource.File, path)
				: Unstored(secretName, SecretSource.Unset, null);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return Unstored(secretName, SecretSource.Unset, null);
		}
	}

	private static SecretStatus Unstored(string secretName, SecretSource source, string? where)
		=> new(secretName, null, source, where, false, null, null, null, false);

	/// <summary>Whether the value comes from outside the game, where the portal cannot remove it.</summary>
	public static bool IsGivenFromOutside(SecretStatus status)
		=> status.Source is SecretSource.Environment or SecretSource.File;

	/// <summary>
	/// Whether a token may be sent to <paramref name="url"/>: over HTTPS, or over plain HTTP to this machine
	/// (a git server beside the game). Anywhere else plain HTTP would carry it unencrypted.
	/// </summary>
	public static bool MayCarryToken(Uri url)
		=> url.Scheme == Uri.UriSchemeHttps
			|| (url.Scheme == Uri.UriSchemeHttp && (url.IsLoopback || IPAddress.TryParse(url.Host, out var ip) && IPAddress.IsLoopback(ip)));

	/// <summary>Whether <paramref name="url"/> carries a user name or password of its own, which the remote list would show.</summary>
	public static bool HasUserInfo(string url)
		=> Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.UserInfo.Length > 0;

	/// <summary>
	/// The user name and token a stored value stands for: <c>user:token</c> names the user (Bitbucket, Gitea), a bare
	/// token is sent as <see cref="DefaultUserName"/> (GitHub, GitLab).
	/// </summary>
	public static (string UserName, string Token) Split(string value)
		=> value.IndexOf(':') is var colon and > 0 && colon < value.Length - 1
			? (value[..colon], value[(colon + 1)..])
			: (DefaultUserName, value);

	/// <summary>
	/// The token <paramref name="remote"/> signs in with, when it has one. <see cref="NotFound"/> when none is set; an
	/// error when one is set but cannot be read or must not be sent to the remote's URL.
	/// </summary>
	public static async ValueTask<FoundResult<PackageRemoteToken>> ForAsync(ISecretStore secrets, PackageRemoteRecord remote,
		CancellationToken cancellationToken = default)
	{
		var name = SecretName(remote.Name);
		return await secrets.GetAsync(name, cancellationToken) switch
		{
			string value => Sendable(remote, name, value),
			Error<string> error => error,
			NotFound => new NotFound()
		};
	}

	private static FoundResult<PackageRemoteToken> Sendable(PackageRemoteRecord remote, string name, string value)
	{
		if (!Uri.TryCreate(remote.Url, UriKind.Absolute, out var url) || !MayCarryToken(url))
		{
			return new Error<string>(
				$"Remote '{remote.Name}' has an access token, but its URL is not HTTPS, so the token would be sent unencrypted. Use the https:// address of the repository.");
		}

		var (user, token) = Split(value);
		return new PackageRemoteToken(name, url.Host, user, token);
	}
}

/// <summary>A remote's access token, ready to send: only to <paramref name="Host"/>.</summary>
/// <param name="SecretName">The secret it was read from.</param>
/// <param name="Host">The remote's host; a request for credentials from any other host gets nothing.</param>
/// <param name="UserName">The user name sent with it.</param>
/// <param name="Token">The token itself.</param>
public sealed record PackageRemoteToken(string SecretName, string Host, string UserName, string Token)
{
	/// <summary>Never the token: a record's generated text would otherwise print it into a log.</summary>
	public override string ToString() => $"PackageRemoteToken {{ SecretName = {SecretName}, Host = {Host} }}";
}
