using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Implementation.Commands.MailCommand;

/// <summary>
/// The commands @mail's own output links to, each naming a message the way the reader would type it:
/// <c>&lt;folder&gt;:&lt;number&gt;</c>.
/// </summary>
internal static class MailLinks
{
	/// <summary><c>@mail &lt;folder&gt;:&lt;number&gt;</c>, which reads the message.</summary>
	public static string Read(MailPosition held) => $"@mail {held}";

	/// <summary><c>@mail/list &lt;folder&gt;:</c>, which lists a folder's mail.</summary>
	public static string List(int folder) => $"@mail/list {folder}:";

	/// <summary>
	/// <paramref name="text"/> as a menu of what can be done with a message: read it (what a click does), see its
	/// conversation, and clear it, or restore it when it is cleared.
	/// </summary>
	public static MarkupText Menu(MailPosition held, MarkupText text) =>
		ServerLayout.CommandMenu(text,
			new CommandChoice("Read", Read(held)),
			new CommandChoice("Thread", $"@mail/thread {held}"),
			held.Mail.Cleared
				? new CommandChoice("Restore", $"@mail/unclear {held}")
				: new CommandChoice("Clear", $"@mail/clear {held}"));

	/// <summary>
	/// The line under a message the reader holds: reply, reply to everyone, forward (each put on the input line for
	/// the reader to finish), the conversation, and clear or restore. Mail that cannot be answered (anonymous, or
	/// from a sender who no longer exists) offers no reply.
	/// </summary>
	public static MarkupText Actions(MailPosition held, bool answerable)
	{
		var items = new List<MarkupText>();
		if (answerable)
		{
			items.Add(ServerLayout.PromptLink("Reply", $"@mail/reply {held}="));
		}

		items.Add(ServerLayout.PromptLink("Reply all", $"@mail/replyall {held}="));
		items.Add(ServerLayout.PromptLink("Forward", $"@mail/fwd {held}="));
		items.Add(ServerLayout.CommandLink("Thread", $"@mail/thread {held}"));
		items.Add(held.Mail.Cleared
			? ServerLayout.CommandLink("Restore", $"@mail/unclear {held}")
			: ServerLayout.CommandLink("Clear", $"@mail/clear {held}"));
		return ServerLayout.Actions(items);
	}
}
