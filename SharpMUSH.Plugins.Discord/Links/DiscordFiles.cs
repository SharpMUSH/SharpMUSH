using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Plugins.Discord.Links;

/// <summary>Where a file attached to a Discord message is.</summary>
public readonly record struct DiscordFileId(ulong ChannelId, ulong MessageId, ulong AttachmentId);

/// <summary>A link to an attached file that works now.</summary>
/// <param name="Url">Discord's own signed link.</param>
/// <param name="Until">When to ask Discord for another one.</param>
public sealed record DiscordFileLink(string Url, DateTimeOffset Until);

/// <summary>Discord could not be asked, so there may be a link later.</summary>
public readonly record struct DiscordUnreachable;

public union DiscordFileLookup(DiscordFileLink, NotFound, DiscordUnreachable);

/// <summary>The links of a message's attached files, by attachment id.</summary>
public sealed record DiscordMessageFiles(IReadOnlyDictionary<ulong, string> Urls);

public union DiscordMessageLookup(DiscordMessageFiles, NotFound, DiscordUnreachable);

/// <summary>Reads a message's attached files from Discord, which signs their links again each time.</summary>
public interface IDiscordMessageReader
{
	/// <returns><see cref="NotFound"/> when the message was deleted or the bot may not read it.</returns>
	Task<DiscordMessageLookup> FilesAsync(ulong channelId, ulong messageId, CancellationToken cancellationToken);
}

/// <summary>
/// The game's own addresses for files attached to Discord messages. Discord's links to them stop working after a day,
/// so a line holds an address on the game instead, which forwards to a new Discord link whenever it is opened.
/// </summary>
/// <remarks>
/// Each address is signed with a key only the game holds, so nobody can write one for a message in another channel the
/// bot can read. Discord's links are kept until shortly before they expire, so many viewers cost one request. The
/// host's services are resolved when first used: some are built after the plugin's.
/// </remarks>
public sealed class DiscordFiles(
	ISecretStore secrets,
	IDiscordMessageReader discord,
	IServiceProvider services,
	TimeProvider clock,
	ILogger<DiscordFiles> logger)
{
	/// <summary>Where the addresses are served.</summary>
	public const string Path = "/api/discord/files";

	/// <summary>The key the addresses are signed with. The game makes it for the first file.</summary>
	public static readonly SecretDefinition Key = new("discord.files",
		"The key that signs the game's addresses for files posted on Discord. Set by the server when it first needs one; "
		+ "files in earlier lines stop showing when it changes.", DiscordPlugin.AdminPermission);

	/// <summary>How long before a Discord link expires it is replaced.</summary>
	public static readonly TimeSpan Margin = TimeSpan.FromMinutes(10);

	/// <summary>How long a link that names no expiry is used.</summary>
	public static readonly TimeSpan UnknownExpiry = TimeSpan.FromMinutes(10);

	/// <summary>How long a message Discord does not have is remembered as gone.</summary>
	public static readonly TimeSpan GoneMemory = TimeSpan.FromMinutes(5);

	/// <summary>How long to wait after a failure before asking Discord again.</summary>
	public static readonly TimeSpan FailureMemory = TimeSpan.FromSeconds(30);

	/// <summary>How long Discord may take to answer.</summary>
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

	/// <summary>How many messages' links are kept; the ones that run out first go first.</summary>
	public const int MaxMessages = 2000;

	private const int KeyBytes = 32;
	private const int SignatureBytes = 16;

	private sealed record Held(Task<DiscordMessageLookup> Lookup, DateTimeOffset Until);

	private readonly Dictionary<(ulong Channel, ulong Message), Held> _messages = [];
	private readonly SemaphoreSlim _makingKey = new(1, 1);

	/// <summary>
	/// The address a line holds for a file: on the game's website (<c>mud_url</c>), or from the root of whichever site
	/// shows it when that is not set. Discord's own link when the game cannot sign one.
	/// </summary>
	public async Task<string> AddressAsync(DiscordFileId file, string fileName, string discordUrl, CancellationToken cancellationToken)
	{
		if (await SigningKeyAsync(cancellationToken) is not byte[] key)
		{
			return discordUrl;
		}

		var path = string.Create(CultureInfo.InvariantCulture,
			$"{Path}/{file.ChannelId}/{file.MessageId}/{file.AttachmentId}/{Sign(key, file)}/{Uri.EscapeDataString(fileName)}");
		var website = services.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>().CurrentValue.Net.MudUrl;
		return Uri.TryCreate(website?.Trim(), UriKind.Absolute, out var site) && site.Scheme is "http" or "https"
			? site.GetLeftPart(UriPartial.Authority) + path
			: path;
	}

	/// <summary>A Discord link to the file that works now; <see cref="NotFound"/> for an address the game did not make too.</summary>
	public async Task<DiscordFileLookup> OpenAsync(DiscordFileId file, string signature, CancellationToken cancellationToken)
	{
		if (await secrets.GetAsync(Key.Name, cancellationToken) is not string stored || !Signed(Decode(stored), file, signature))
		{
			return new NotFound();
		}

		var held = Look(file);
		return await held.Lookup.WaitAsync(cancellationToken) switch
		{
			DiscordMessageFiles files when files.Urls.TryGetValue(file.AttachmentId, out var url) => new DiscordFileLink(url, UseUntil(url)),
			DiscordUnreachable => new DiscordUnreachable(),
			_ => new NotFound(),
		};
	}

	/// <summary>What Discord says of the message, asking once however many viewers wait for the answer.</summary>
	private Held Look(DiscordFileId file)
	{
		var message = (file.ChannelId, file.MessageId);
		lock (_messages)
		{
			var now = clock.GetUtcNow();
			if (_messages.TryGetValue(message, out var held) && (!held.Lookup.IsCompleted || held.Until > now))
			{
				return held;
			}

			if (_messages.Count >= MaxMessages)
			{
				MakeRoom(now);
			}

			return _messages[message] = new Held(AskAsync(message), DateTimeOffset.MinValue);
		}
	}

	private async Task<DiscordMessageLookup> AskAsync((ulong Channel, ulong Message) message)
	{
		// Off the caller's thread, which holds the lock.
		await Task.Yield();
		using var timeout = new CancellationTokenSource(Timeout);
		DiscordMessageLookup lookup;
		try
		{
			lookup = await discord.FilesAsync(message.Channel, message.Message, timeout.Token);
		}
		catch (Exception exception)
		{
			logger.LogWarning("[Discord] Could not read message {Message} for its files: {Reason}", message.Message, exception.Message);
			lookup = new DiscordUnreachable();
		}

		var now = clock.GetUtcNow();
		var until = lookup switch
		{
			DiscordMessageFiles { Urls.Count: > 0 } files => files.Urls.Values.Min(UseUntil),
			DiscordUnreachable => now + FailureMemory,
			_ => now + GoneMemory,
		};
		lock (_messages)
		{
			_messages[message] = new Held(Task.FromResult(lookup), until);
		}

		return lookup;
	}

	/// <summary>Forgets the messages whose links have run out, and a tenth of the rest when that is not enough.</summary>
	private void MakeRoom(DateTimeOffset now)
	{
		var answered = _messages.Where(entry => entry.Value.Lookup.IsCompleted).OrderBy(entry => entry.Value.Until).ToList();
		var expired = answered.Count(entry => entry.Value.Until <= now);
		foreach (var (message, _) in answered.Take(Math.Max(expired, MaxMessages / 10)))
		{
			_messages.Remove(message);
		}
	}

	/// <summary>When to stop using a Discord link: shortly before the time its <c>ex</c> gives, in hexadecimal Unix seconds.</summary>
	private DateTimeOffset UseUntil(string url)
		=> Uri.TryCreate(url, UriKind.Absolute, out var address)
			&& QueryHelpers.ParseQuery(address.Query).TryGetValue("ex", out var expires)
			&& uint.TryParse(expires, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var seconds)
				? DateTimeOffset.FromUnixTimeSeconds(seconds) - Margin
				: clock.GetUtcNow() + UnknownExpiry;

	private static string Sign(byte[] key, DiscordFileId file)
		=> WebEncoders.Base64UrlEncode(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
			$"{file.ChannelId}/{file.MessageId}/{file.AttachmentId}"))).AsSpan(0, SignatureBytes));

	private static bool Signed(byte[]? key, DiscordFileId file, string signature)
		=> key is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(key, file)), Encoding.UTF8.GetBytes(signature));

	/// <summary>The key, made and stored the first time; <see cref="NotFound"/> when the stored one cannot be read.</summary>
	private async Task<Found<byte[]>> SigningKeyAsync(CancellationToken cancellationToken)
	{
		await _makingKey.WaitAsync(cancellationToken);
		try
		{
			switch (await secrets.GetAsync(Key.Name, cancellationToken))
			{
				case string stored when Decode(stored) is { } key:
					return key;
				case NotFound:
					var made = RandomNumberGenerator.GetBytes(KeyBytes);
					if (await secrets.SetAsync(Key.Name, Convert.ToBase64String(made), DiscordRelay.Author, cancellationToken) is Error<string> refused)
					{
						logger.LogWarning("[Discord] Files keep Discord's one-day links: {Reason}", refused.Value);
						return new NotFound();
					}

					return made;
				case Error<string> unreadable:
					logger.LogWarning("[Discord] Files keep Discord's one-day links: {Reason}", unreadable.Value);
					return new NotFound();
				default:
					logger.LogWarning("[Discord] Files keep Discord's one-day links: the secret {Name} is not a base64 key of {Bytes} bytes or more.",
						Key.Name, KeyBytes);
					return new NotFound();
			}
		}
		finally
		{
			_makingKey.Release();
		}
	}

	private static byte[]? Decode(string stored)
	{
		var bytes = new byte[stored.Length];
		return Convert.TryFromBase64String(stored.Trim(), bytes, out var length) && length >= KeyBytes ? bytes[..length] : null;
	}
}
