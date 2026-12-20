using System.Globalization;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Implementation.Commands.MailCommand;

/// <summary>How @mail draws one message.</summary>
internal static class MailLayout
{
	/// <summary>
	/// Who a message is shown as from: <c>Anonymous</c> for anonymous mail, and PennMUSH's <c>!Purged!</c>
	/// (<c>get_sender</c>, <c>src/extmail.c</c>) when the sender no longer exists.
	/// </summary>
	public static async ValueTask<string> SenderName(SharpMail mail)
		=> mail.Anonymous
			? "Anonymous"
			: (await mail.From.WithCancellation(CancellationToken.None)).Object()?.Name ?? "!Purged!";

	/// <summary>
	/// <paramref name="mail"/> in a section titled <paramref name="title"/>: who sent it, when, its status and
	/// subject over a divider, then the message itself. A message the reader holds (<paramref name="held"/>) ends with
	/// links to answer, forward, follow and clear it (<see cref="MailLinks.Actions"/>), shown only to a client that follows
	/// links: elsewhere they would be words that do nothing.
	/// </summary>
	public static async ValueTask<MString> Message(LayoutTheme look, SharpMail mail, string title, MailPosition? held = null)
	{
		var sender = mail.Anonymous ? null : (await mail.From.WithCancellation(CancellationToken.None)).Object();
		var from = mail.Anonymous ? "Anonymous" : sender?.Name ?? "!Purged!";
		var status = string.Join(", ", new[]
		{
			mail.Read ? "Read" : "Unread",
			mail.Urgent ? "Urgent" : null,
			mail.Forwarded ? "Forwarded" : null,
			mail.Cleared ? "Cleared" : null,
			mail.Tagged ? "Tagged" : null,
		}.OfType<string>());

		Block[] actions = held is { } position
			? [new MarkupString.Layout.Linked(new Stack([new Rule(), new TextBlock(MailLinks.Actions(position, answerable: sender is not null))]))]
			: [];

		return ServerLayout.Build(ServerLayout.Section(MarkupText.Plain(title),
			[
				ServerLayout.KeyValues(
				[
					("From", MarkupText.Plain(from)),
					("Date", MarkupText.Plain(mail.DateSent.ToString("ddd MMM dd HH:mm yyyy", CultureInfo.InvariantCulture))),
					("Status", MarkupText.Plain(status)),
					("Subject", mail.Subject),
				]),
				new Rule(),
				ServerLayout.Body(mail.Content),
				.. actions,
			]), 78, look);
	}
}
