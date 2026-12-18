using Mediator;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Commands.MailCommand;

public static class RetractMail
{
	public static async ValueTask<MString> Handle(IMUSHCodeParser parser, ILocateService locateService, IMediator mediator, INotifyService notifyService, string target, string msgList)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);
		// The list counts what the executor sent that player, as @mail/review shows it; the player is found
		// anywhere, as @mail/review finds them.
		var maybeLocate = await locateService.LocateAndNotifyIfInvalid(parser,
			executor, executor, target,
			LocateFlags.PlayersPreference |
			LocateFlags.MatchWildCardForPlayerName |
			LocateFlags.MatchOptionalWildCardForPlayerName |
			LocateFlags.OnlyMatchTypePreference |
			LocateFlags.AbsoluteMatch);

		if (maybeLocate is not (AnySharpObject and SharpPlayer targetPlayer))
		{
			return MarkupText.Plain(ErrorMessages.Returns.NoSuchPlayer);
		}

		return MessageListHelper.HandleSent(mediator, MarkupText.Plain(msgList), executor, targetPlayer) switch
		{
			IAsyncEnumerable<SharpMail> foundMailList => await RetractAsync(mediator, notifyService, executor, foundMailList),
			Error<string> error => MarkupText.Plain(error.Value)
		};
	}

	/// <summary>Deletes each message in the list that nobody has read yet.</summary>
	private static async ValueTask<MString> RetractAsync(IMediator mediator, INotifyService notifyService,
		AnySharpObject executor, IAsyncEnumerable<SharpMail> foundMailList)
	{
		var length = 0;
		await foreach (var mail in foundMailList)
		{
			if (!mail.Fresh)
			{
				await notifyService.Notify(executor, MailNotice.Of("Mail already read.", NoticeKind.Warn), executor);
				continue;
			}

			length++;
			await mediator.Send(new DeleteMailCommand(mail));
		}

		return MarkupText.Plain(length.ToString());
	}
}