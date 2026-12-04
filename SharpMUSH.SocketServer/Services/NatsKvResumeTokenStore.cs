using System.Security.Cryptography;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using System.Globalization;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.SocketServer.Services;

/// <summary>Durable, atomically consumed resume tokens. KV keys contain hashes, never bearer credentials.</summary>
public sealed class NatsKvResumeTokenStore : IResumeTokenStore, IAsyncDisposable
{
	private const string Bucket = "terminal_resume";
	private static readonly TimeSpan DefaultTtl = TimeSpan.FromHours(24);
	private readonly NatsConnection _nats;
	private readonly INatsKVStore _store;

	private NatsKvResumeTokenStore(NatsConnection nats, INatsKVStore store)
	{
		_nats = nats;
		_store = store;
	}

	public static async Task<NatsKvResumeTokenStore> CreateAsync(
		string url, ILogger<NatsKvResumeTokenStore> logger, TimeSpan? ttl = null, CancellationToken ct = default)
	{
		var maxAge = ttl ?? DefaultTtl;
		var nats = new NatsConnection(new NatsOpts { Url = url });
		await nats.ConnectAsync();
		var kv = new NatsKVContext(new NatsJSContext(nats));
		var store = await kv.CreateOrUpdateStoreAsync(new NatsKVConfig(Bucket) { MaxAge = maxAge }, ct);
		logger.LogInformation("KV resume bucket '{Bucket}' ready (TTL {Ttl})", Bucket, maxAge);
		return new NatsKvResumeTokenStore(nats, store);
	}

	// v1 indexed plaintext tokens and lacked atomic consumption. Deliberately reject them at this
	// upgrade boundary rather than restoring an authenticated session using the weaker protocol.
	private const string TokenFormatVersion = "2";
	private static string Key(string token) => $"v2.{ResumeTokenService.TokenKey(token)}";

	public async ValueTask<string> MintAsync(long handle, string session, CancellationToken ct = default)
	{
		if (await IsRevokedAsync(session, ct)) throw new InvalidOperationException("Cannot mint a token for a revoked session.");
		var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
		await _store.CreateAsync(Key(token), $"{TokenFormatVersion}:{handle}:{session}", cancellationToken: ct);
		return token;
	}

	public async ValueTask<(bool Found, long Handle, string Session)> TryResolveAsync(string token, CancellationToken ct = default)
	{
		var entry = await _store.TryGetEntryAsync<string>(Key(token), cancellationToken: ct);
		if (!entry.Success)
		{
			if (entry.Error is NatsKVKeyNotFoundException or NatsKVKeyDeletedException) return (false, 0, string.Empty);
			throw entry.Error;
		}
		var binding = Parse(entry.Value.Value);
		return binding.Found && !await IsRevokedAsync(binding.Session, ct) ? binding : (false, 0, string.Empty);
	}

	public async ValueTask<(bool Found, long Handle, string Session)> TryConsumeAsync(string token, CancellationToken ct = default)
	{
		var key = Key(token);
		var entry = await _store.TryGetEntryAsync<string>(key, cancellationToken: ct);
		if (!entry.Success)
		{
			if (entry.Error is NatsKVKeyNotFoundException or NatsKVKeyDeletedException) return (false, 0, string.Empty);
			throw entry.Error;
		}
		var binding = Parse(entry.Value.Value);
		if (!binding.Found || await IsRevokedAsync(binding.Session, ct)) return (false, 0, string.Empty);
		// A consumed marker is deliberately not parseable as a binding. The revision precondition
		// ensures two processes racing on the same token cannot both restore it. ConnectionPump
		// separately CASes the connection incarnation against logout before exposing replay.
		var spent = await _store.TryUpdateAsync(key, "consumed", entry.Value.Revision, cancellationToken: ct);
		if (spent.Success)
			return !await IsRevokedAsync(binding.Session, ct) ? binding : (false, 0, string.Empty);
		if (spent.Error is NatsKVWrongLastRevisionException) return (false, 0, string.Empty);
		throw spent.Error;
	}

	public async ValueTask RevokeSessionAsync(string session, CancellationToken ct = default) =>
		await _store.PutAsync($"revoked.{ResumeTokenService.TokenKey(session)}", "revoked", cancellationToken: ct);

	private async ValueTask<bool> IsRevokedAsync(string session, CancellationToken ct)
	{
		var entry = await _store.TryGetEntryAsync<string>($"revoked.{ResumeTokenService.TokenKey(session)}", cancellationToken: ct);
		if (entry.Success) return true;
		if (entry.Error is NatsKVKeyNotFoundException or NatsKVKeyDeletedException) return false;
		throw entry.Error;
	}

	/// <summary>
	/// The binding a stored value describes, or not found for anything else — a consumed marker, an
	/// older format version, or a value missing one of its parts.
	/// </summary>
	internal static (bool Found, long Handle, string Session) Parse(string? value)
	{
		// "<version>:<handle>:<session>"; the session is everything after the second separator.
		var text = value.AsSpan();
		Span<Range> parts = stackalloc Range[3];
		return text.Split(parts, ':') == parts.Length
			&& text[parts[0]].SequenceEqual(TokenFormatVersion)
			&& long.TryParse(text[parts[1]], out var handle)
			&& !text[parts[2]].IsEmpty
			? (true, handle, text[parts[2]].ToString())
			: (false, 0, string.Empty);
	}

	private static string SealKey(string session) => $"sealed.{ResumeTokenService.TokenKey(session)}";

	// "<version>:<endedAt unix ms>:<secure 0|1>:<account, UTF-8 hex>:<player objid>"; the objid ("#5:1234") is
	// everything after the fourth separator, and the account is hex so no separator in it can move that.
	private const string SealFormatVersion = "1";

	public async ValueTask SealAsync(string session, SealedSession seal, CancellationToken ct = default) =>
		await _store.PutAsync(SealKey(session),
			string.Join(':', SealFormatVersion, seal.EndedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
				seal.Secure ? "1" : "0", Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(seal.AccountId)), seal.PlayerObjid),
			cancellationToken: ct);

	public async ValueTask<Found<SealedSession>> TryGetSealAsync(string session, CancellationToken ct = default)
	{
		var entry = await _store.TryGetEntryAsync<string>(SealKey(session), cancellationToken: ct);
		if (!entry.Success)
		{
			if (entry.Error is NatsKVKeyNotFoundException or NatsKVKeyDeletedException) return new NotFound();
			throw entry.Error;
		}
		return await IsRevokedAsync(session, ct) ? new NotFound() : ParseSeal(entry.Value.Value);
	}

	/// <summary>The seal a stored value describes, or not found for anything else.</summary>
	internal static Found<SealedSession> ParseSeal(string? value)
	{
		var parts = value?.Split(':', 5);
		return parts is [SealFormatVersion, var endedAt, "0" or "1", { Length: > 0 } account, { Length: > 0 } player]
			&& long.TryParse(endedAt, NumberStyles.None, CultureInfo.InvariantCulture, out var ms)
			&& FromHex(account) is string accountId
				? new SealedSession(player, accountId, DateTimeOffset.FromUnixTimeMilliseconds(ms), parts[2] == "1")
				: new NotFound();
	}

	private static Found<string> FromHex(string hex)
	{
		try { return System.Text.Encoding.UTF8.GetString(Convert.FromHexString(hex)); }
		catch (FormatException) { return new NotFound(); }
	}

	public async ValueTask ForgetSealAsync(string session, CancellationToken ct = default) =>
		await _store.DeleteAsync(SealKey(session), cancellationToken: ct);

	public async ValueTask InvalidateAsync(string token, CancellationToken ct = default) =>
		await _store.DeleteAsync(Key(token), cancellationToken: ct);

	public async ValueTask DisposeAsync() => await _nats.DisposeAsync();
}
