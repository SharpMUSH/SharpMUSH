using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>
/// How a command tells its executor that an attribute write was refused: a sentence that says why ("A refusal says
/// why"), never the <c>#-1</c> a function returns, which the caller still gets back.
/// </summary>
internal static class AttributeWriteRefusals
{
	/// <summary>
	/// Tells <paramref name="executor"/> why writing <paramref name="attribute"/> (a name or a pattern) on
	/// <paramref name="target"/> was refused with <paramref name="error"/>, and returns <paramref name="error"/>. Given a
	/// <paramref name="handle"/>, only that connection is told, as the command's other replies are.
	/// </summary>
	public static async ValueTask<CallState> NotifyAsync(INotifyService notifyService, IPermissionService permissionService,
		AnySharpObject executor, AnySharpObject target, string attribute, string error, long? handle = null)
	{
		var (key, args) = error switch
		{
			// Control alone picks the sentence: asking the write key again would run its lock a second time.
			ErrorMessages.Returns.AttrSetPermissions => await permissionService.Controls(executor, target)
				? (nameof(ErrorMessages.Notifications.PermissionDeniedAttribute),
					new object[] { attribute.ToUpperInvariant(), target.Object().Name })
				: (nameof(ErrorMessages.Notifications.PermissionDeniedNotControlled), [target.Object().Name]),
			ErrorMessages.Returns.UnrecognizedAttributeFlag => (nameof(ErrorMessages.Notifications.UnrecognizedAttributeFlag),
				[]),
			_ when AttributeFlagRefusals.FromReturn(error) is PermissionRefusal flagRefusal => (flagRefusal.Key, flagRefusal.Args),
			_ => (nameof(ErrorMessages.Notifications.ErrorDetailFormat), [error])
		};

		await (handle switch
		{
			{ } connection when key == nameof(ErrorMessages.Notifications.ErrorDetailFormat)
				=> notifyService.NotifyLocalizedNotice(connection, key, executor, UnexplainedSource, NoticeKind.Error, MarkupText.Plain(error)),
			{ } connection => notifyService.NotifyLocalized(connection, key, executor, args),
			null when key == nameof(ErrorMessages.Notifications.ErrorDetailFormat)
				=> notifyService.NotifyLocalizedNotice(executor, key, executor, UnexplainedSource, NoticeKind.Error, MarkupText.Plain(error)),
			null => notifyService.NotifyLocalized(executor, key, executor, args)
		});

		return new CallState(error);
	}

	/// <summary>The source a refusal no sentence explains names in its lead: <c>[ATTRIBUTE] Error: #-1 …</c>.</summary>
	private const string UnexplainedSource = "ATTRIBUTE";
}
