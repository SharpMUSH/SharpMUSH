using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Service for handling communication functions like pemit, emit, etc.
/// Centralizes the logic for sending messages to players, rooms, and ports.
/// </summary>
/// <summary>
/// Why a message could not be delivered to a target: the name did not resolve, or the target declined
/// to hear from the executor. Distinguishes "nobody received this" from a successful delivery without
/// resorting to a nullable service return.
/// </summary>
public readonly record struct DeliveryFailure(DeliveryFailure.Cause Reason)
{
	public enum Cause
	{
		TargetNotFound,
		TargetWillNotHear
	}
}

public interface ICommunicationService
{
	/// <summary>Admits and transforms local SAY/POSE/SEMIPOSE once before location delivery.</summary>
	ValueTask<CallState> SpeechAsync(IMUSHCodeParser parser, MString message, string token);

	/// <summary>
	/// Local speech in a frame of the caller's own, such as a plugin's OOC line. Admission (the location's
	/// Speech lock), SPEECHMOD (applied once, to <paramref name="message"/> alone, with
	/// <paramref name="token"/>) and the speaker's name (as SAY/POSE name them) are exactly SpeechAsync's;
	/// the room hears <paramref name="frame"/>(name, transformed message) instead of the built-in shape.
	/// The outcome carries the name and the transformed message, so the caller can keep what was heard.
	/// </summary>
	ValueTask<SpeechOutcome> FramedSpeechAsync(IMUSHCodeParser parser, MString message, string token,
		Func<MString, MString, MString> frame);

	/// <summary>
	/// <see cref="FramedSpeechAsync(IMUSHCodeParser, MString, string, Func{MString, MString, MString})"/> with a line for
	/// each hearer: <paramref name="frame"/>(name, transformed message, hearer) is called once for the location and for
	/// each player and thing in it that can hear the speaker, and gives the line that one hears.
	/// </summary>
	ValueTask<SpeechOutcome> FramedSpeechAsync(IMUSHCodeParser parser, MString message, string token,
		Func<MString, MString, AnySharpObject, ValueTask<MString>> frame)
		=> throw new NotSupportedException("This communication service does not write a line for each hearer.");

	/// <summary>
	/// Delivers private/prompt, immediate, outermost, named-location, omission or zone output.
	/// The executor resolves targets and authorizes Spoof; the selected speaker owns Speech/Page
	/// admission and hearing. NoSpoof independently suppresses recipient tagging.
	/// Explicit Speech/Page refusals use FailLock; denied fanout locations are filtered.
	/// </summary>
	/// <returns>An empty result after processing, or InvalidRoom with HadErrors for a noncontainer
	/// OEMIT location. Other delivery refusals notify through the normal lock/locate paths.</returns>
	ValueTask<CallState> EmitAsync(IMUSHCodeParser parser, EmitRequest request);

	/// <summary>
	/// PennMUSH's okay_pemit: whether <paramref name="speaker"/> may @pemit <paramref name="target"/>.
	/// Wizards and Pemit_All pass; a HAVEN player or a failed @lock/page refuses, running the page
	/// lock's failure messages, and <paramref name="showDefault"/> adds the default refusal when there
	/// is none of its own.
	/// </summary>
	ValueTask<bool> MayPemitAsync(IMUSHCodeParser parser, AnySharpObject speaker, AnySharpObject target, bool showDefault = true);

	/// <summary>Runs the same emit operation with explicit admission and target-failure metadata
	/// for payload-returning commands. A refused target does not prevent other targets receiving output.</summary>
	ValueTask<EmitOutcome> EmitWithOutcomeAsync(IMUSHCodeParser parser, EmitRequest request);

	/// <summary>
	/// Sends a private message to specified port recipients.
	/// Performs permission checks for ports with associated DBRef.
	/// </summary>
	/// <param name="executor">The object executing the function</param>
	/// <param name="ports">Array of port numbers</param>
	/// <param name="messageFunc">Function that takes the target and base message, returns the final message to send</param>
	/// <param name="notificationType">The type of notification to send</param>
	/// <returns>Task representing the async operation</returns>
	ValueTask SendToPortsAsync(
		AnySharpObject executor,
		long[] ports,
		Func<AnySharpObject, SharpMessage> messageFunc,
		INotifyService.NotificationType notificationType);

	/// <summary>
	/// Sends a message to all contents of a room.
	/// Filters recipients by CanInteract permission.
	/// </summary>
	/// <param name="executor">The object executing the function</param>
	/// <param name="room">The room whose contents will receive the message</param>
	/// <param name="messageFunc">Function that takes the target and base message, returns the final message to send</param>
	/// <param name="notificationType">The type of notification to send</param>
	/// <param name="sender">The object shown as the sender (for spoof support)</param>
	/// <param name="excludeObjects">Optional list of objects to exclude from receiving the message</param>
	/// <param name="interact">
	/// Which interaction gate each candidate recipient must pass. PennMUSH's <c>notify_except2</c>
	/// takes this per message: movement leave/enter messages are <c>NA_INTER_PRESENCE</c>, the
	/// OX-prefixed and zone messages are <c>NA_INTER_SEE</c>, and speech is <c>NA_INTER_HEAR</c>.
	/// </param>
	/// <returns>Task representing the async operation</returns>
	ValueTask SendToRoomAsync(
		AnySharpObject executor,
		AnySharpContainer room,
		Func<AnySharpObject, SharpMessage> messageFunc,
		INotifyService.NotificationType notificationType,
		AnySharpObject? sender = null,
		IEnumerable<AnySharpObject>? excludeObjects = null,
		IPermissionService.InteractType interact = IPermissionService.InteractType.Hear);

	/// <summary>
	/// PennMUSH's <c>notify_except</c> (<c>src/notify.c:989</c>): <paramref name="location"/> itself, then
	/// whatever it holds, each passing <paramref name="interact"/>, all but <paramref name="except"/>.
	/// <see cref="SendToRoomAsync"/> tells only the contents.
	/// </summary>
	ValueTask NotifyExceptAsync(
		AnySharpObject executor,
		AnySharpObject location,
		AnySharpObject? except,
		SharpMessage message,
		IPermissionService.InteractType interact);

	/// <summary>
	/// Sends a message to a single object after locating it and checking permissions.
	/// </summary>
	/// <param name="parser">The parser for locate and notify operations</param>
	/// <param name="executor">The object executing the function</param>
	/// <param name="enactor">The enactor for locate operations</param>
	/// <param name="targetName">The name or DBRef of the target</param>
	/// <param name="messageFunc">Function that takes the target and base message, returns the final message to send</param>
	/// <param name="notificationType">The type of notification to send</param>
	/// <param name="notifyOnPermissionFailure">Whether to notify executor if permission check fails</param>
	/// <returns>
	/// The object that received the message, or <see cref="DeliveryFailure"/> when it could not be
	/// delivered — the target could not be located, or it declined to hear from the executor.
	/// </returns>
	ValueTask<DeliveryResult> SendToObjectAsync(
		IMUSHCodeParser parser,
		AnySharpObject executor,
		AnySharpObject enactor,
		string targetName,
		Func<AnySharpObject, SharpMessage> messageFunc,
		INotifyService.NotificationType notificationType,
		bool notifyOnPermissionFailure = true);

	/// <summary>
	/// Sends a message to multiple objects specified by names or DBRefs.
	/// </summary>
	/// <param name="parser">The parser for locate and notify operations</param>
	/// <param name="executor">The object executing the function</param>
	/// <param name="enactor">The enactor for locate operations</param>
	/// <param name="targets">List of target names or DBRefs</param>
	/// <param name="messageFunc">Function that takes the target and base message, returns the final message to send</param>
	/// <param name="notificationType">The type of notification to send</param>
	/// <param name="notifyOnPermissionFailure">Whether to notify executor if permission check fails</param>
	/// <returns>The objects that actually received the message, in the order they were notified.</returns>
	ValueTask<IReadOnlyList<AnySharpObject>> SendToMultipleObjectsAsync(
		IMUSHCodeParser parser,
		AnySharpObject executor,
		AnySharpObject enactor,
		IAsyncEnumerable<DbRefOrName> targets,
		Func<AnySharpObject, SharpMessage> messageFunc,
		INotifyService.NotificationType notificationType,
		bool notifyOnPermissionFailure = true);
}
