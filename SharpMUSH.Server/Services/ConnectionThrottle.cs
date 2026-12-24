using System.Globalization;
using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.Server.Services;

/// <summary>
/// Counts what each connection sends against its player's throttle, and keeps the connection server told of the longest
/// line it may send, so a longer one is refused before it reaches the bus.
/// </summary>
public sealed class ConnectionThrottle(
	IThrottleService throttles,
	IConnectionService connections,
	IMediator mediator,
	INotifyService notify,
	IMessageBus bus)
{
	/// <summary>Connection metadata: the input limit the connection server was last told.</summary>
	private const string ToldKey = "InputLimit";

	/// <summary>Whether a line of <paramref name="length"/> characters from the connection may run.</summary>
	public async ValueTask<bool> AdmitAsync(long handle, int length, CancellationToken cancellationToken)
		=> await ThrottleAsync(handle, cancellationToken) is not { } throttle || throttle.TryLine(length) is null;

	/// <summary>
	/// Counts a line the connection server refused. When the limit has since been raised past its length, the player is
	/// asked to send it again: the connection server has been told the new limit.
	/// </summary>
	public async ValueTask RefusedAsync(long handle, int length, CancellationToken cancellationToken)
	{
		if (await ThrottleAsync(handle, cancellationToken) is not { } throttle) return;
		if (throttle.TryLine(length) is null)
			await notify.Notify(handle, NoticeMarkup.Message("GAME", "That was longer than your old limit allowed, and was not run. The limit has been raised, so send it again."));
	}

	/// <summary>Works out the connection's limits again, and tells the connection server if the longest line changed.</summary>
	public async ValueTask SyncAsync(long handle, CancellationToken cancellationToken) => await ThrottleAsync(handle, cancellationToken);

	/// <summary>Tells the connection server the longest line its player may send; null when nobody is logged in.</summary>
	public async ValueTask TellConnectionAsync(long handle, int? limit, CancellationToken cancellationToken)
	{
		connections.Update(handle, ToldKey, limit?.ToString(CultureInfo.InvariantCulture) ?? "");
		await bus.Publish(new UpdateInputLimitMessage(handle, limit), cancellationToken);
	}

	private async ValueTask<PlayerThrottle?> ThrottleAsync(long handle, CancellationToken cancellationToken)
	{
		if (connections.Get(handle) is not { } connection) return null;
		if (connection.Ref is not { } player) return throttles.ForConnection(connection);
		if (await mediator.Send(new GetObjectNodeQuery(player), cancellationToken) is not AnySharpObject character) return null;

		var throttle = await throttles.ForPlayerAsync(character, cancellationToken);
		var ceiling = throttle.Limits.InputCeiling;
		if (connection.Metadata.GetValueOrDefault(ToldKey) != ceiling.ToString(CultureInfo.InvariantCulture))
			await TellConnectionAsync(handle, ceiling, cancellationToken);
		return throttle;
	}
}
