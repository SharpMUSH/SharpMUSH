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
	/// subject over a divider, then the message itself. In a message the reader holds (<paramref name="held"/>) the
	/// subject is a menu (<see cref="MailLinks.MessageMenu"/>).
	/// </summary>
	public static async ValueTask<MString> Message(LayoutTheme look, SharpMail mail, string title, MailPosition? held = null)
	{
		var from = await SenderName(mail);
		var status = string.Join(", ", new[]
		{
			mail.Read ? "Read" : "Unread",
			mail.Urgent ? "Urgent" : null,
			mail.Forwarded ? "Forwarded" : null,
			mail.Cleared ? "Cleared" : null,
			mail.Tagged ? "Tagged" : null,
		}.OfType<string>());

		var subject = held is { } position ? MailLinks.MessageMenu(position, mail.Subject) : mail.Subject;

		return ServerLayout.Build(ServerLayout.Section(MarkupText.Plain(title),
			[
				ServerLayout.KeyValues(
				[
					("From", MarkupText.Plain(from)),
					("Date", MarkupText.Plain(mail.DateSent.ToString("ddd MMM dd HH:mm yyyy", CultureInfo.InvariantCulture))),
					("Status", MarkupText.Plain(status)),
					("Subject", subject),
				]),
				new Rule(),
				ServerLayout.Body(mail.Content),
			]), 78, look);
	}
}
