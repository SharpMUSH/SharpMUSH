using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.SocketServer.Services;

/// <summary>
/// Mints and resolves opaque resume tokens binding a fresh reconnect back to a prior connection within a
/// short grace window. A token carries both the <c>handle</c> (to rebind the live session) and its
/// per-incarnation <c>session</c> id (to replay that incarnation's buffered output — never a later
/// occupant's, even when the handle has since been recycled). Implementations: in-memory, and a NATS
/// KV-backed store that survives a ConnectionServer restart / instance change.
/// </summary>
public interface IResumeTokenStore
{
	ValueTask<string> MintAsync(long handle, string session, CancellationToken ct = default);

	/// <summary>Read-only inspection. Never use this to authorize a resume; use TryConsumeAsync.</summary>
	ValueTask<(bool Found, long Handle, string Session)> TryResolveAsync(string token, CancellationToken ct = default);

	/// <summary>Atomically spends an unexpired token; at most one caller receives its binding.</summary>
	ValueTask<(bool Found, long Handle, string Session)> TryConsumeAsync(string token, CancellationToken ct = default);

	/// <summary>Revokes every token belonging to a session after logout, boot, or grace expiry.</summary>
	ValueTask RevokeSessionAsync(string session, CancellationToken ct = default);

	ValueTask InvalidateAsync(string token, CancellationToken ct = default);

	/// <summary>
	/// Records that <paramref name="session"/> ended because its hold ran out, and whom it played, so the tab that held
	/// it may recall the output it never saw. Its tokens stay resolvable for that, and resume nothing: the session is gone.
	/// </summary>
	ValueTask SealAsync(string session, SealedSession seal, CancellationToken ct = default);

	/// <summary>The seal <see cref="SealAsync"/> recorded for <paramref name="session"/>, if it is still kept.</summary>
	ValueTask<Found<SealedSession>> TryGetSealAsync(string session, CancellationToken ct = default);

	/// <summary>Forgets a session's seal once its output was recalled, or will never be.</summary>
	ValueTask ForgetSealAsync(string session, CancellationToken ct = default);
}

/// <summary>
/// A session that ended because nobody resumed it in time: who it played, and when it ended. Its tab may recall the
/// output it missed (<see cref="IResumeTokenStore.SealAsync"/>). <see cref="AccountId"/> is the account the connection
/// was bound through (telnet account mode), or empty when it signed in with a login token, as the portal's Play does.
/// </summary>
public sealed record SealedSession(string PlayerObjid, string AccountId, DateTimeOffset EndedAt, bool Secure);
