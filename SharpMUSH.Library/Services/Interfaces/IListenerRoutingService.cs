using SharpMUSH.Messaging.Messages;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using System.Collections.Immutable;
using static SharpMUSH.Library.Services.Interfaces.INotifyService;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Service for routing notifications to listening objects.
/// Handles @listen attributes, ^-listen patterns, and puppet relaying.
/// </summary>
public interface IListenerRoutingService
{
	/// <summary>
	/// Runs the listener pass for the object a notification is addressed to: its ^-patterns, its
	/// LISTEN attribute, and its puppet relay. Called by NotifyService once per notification, before
	/// the message reaches that object's connections.
	/// </summary>
	ValueTask ProcessNotificationAsync(
		NotificationContext context,
		SharpMessage message,
		AnySharpObject? sender,
		NotificationType type);
}

/// <summary>
/// Context information for a notification being routed.
/// </summary>
/// <param name="Target">The object the notification is addressed to, and the only one the pass weighs.</param>
/// <param name="Location">Where it happened. Stands in for the speaker when there is no sender.</param>
/// <param name="ExcludedObjects">Objects the caller has already decided are not to hear this.</param>
public record NotificationContext(
	DBRef Target,
	DBRef? Location,
	DBRef[] ExcludedObjects
)
{
	private ImmutableHashSet<DBRef> _exclusions = ExcludedObjects.ToImmutableHashSet();
	public DBRef[] ExcludedObjects
	{
		get => _exclusions.ToArray();
		init => _exclusions = value.ToImmutableHashSet();
	}
	/// <summary>Copied at admission; later changes to the legacy array cannot change the audience.</summary>
	public ImmutableHashSet<DBRef> Exclusions => _exclusions;
	public DBRef? Executor { get; init; }
	public NotificationRelay Relay { get; init; }
	public bool PuppetOk { get; init; }

	/// <summary>
	/// A puppet relays this even in its owner's room (PennMUSH's <c>NA_MUST_PUPPET</c>), as for a whisper.
	/// </summary>
	public bool MustPuppet { get; init; }
	public MString Prefix { get; init; } = MString.Empty;

	/// <summary>
	/// The sender has just passed the Hear interaction with <see cref="Target"/> (<c>can_interact</c>), checked by
	/// the caller, so the listener pass does not check it again.
	/// </summary>
	public bool HearingChecked { get; init; }

	/// <summary>
	/// The line is a channel line or a page (<see cref="MarkupOutputMessage.Comm"/>). Only the target's own copy is
	/// marked: a listener's relay of it is not.
	/// </summary>
	public CommOutput Comm { get; init; }
}

public enum NotificationRelay { Initial, RelayOnce, NoRelay }
