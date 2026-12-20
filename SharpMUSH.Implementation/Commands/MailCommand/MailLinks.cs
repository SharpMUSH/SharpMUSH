using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Implementation.Commands.MailCommand;

/// <summary>
/// The commands @mail's own output links to. Each names its message by id (<see cref="SharpMail.Message"/>), so a link
/// still reaches that message after mail before it is filed or purged; mail with no id is named by
/// <c>&lt;folder&gt;:&lt;number&gt;</c>.
/// </summary>
internal static class MailLinks
{
	/// <summary>The message as a msg-list: its id, or its folder and number when it has none.</summary>
	private static string Target(MailPosition held) => held.Mail.Message?.ToString() ?? held.ToString();

	/// <summary>The message's conversation as <c>@mail/thread</c> takes it: the thread id, or the message itself.</summary>
	private static string Conversation(MailPosition held) => held.Mail.Thread?.ToString() ?? Target(held);

	/// <summary><c>@mail &lt;message&gt;</c>, which reads the message.</summary>
	public static string Read(MailPosition held) => $"@mail {Target(held)}";

	/// <summary><c>@mail/list &lt;folder&gt;:</c>, which lists a folder's mail.</summary>
	public static string List(int folder) => $"@mail/list {folder}:";

	/// <summary>
	/// <paramref name="text"/> as a menu of what can be done with a message: read it (what a click does), see its
	/// conversation, and clear it, or restore it when it is cleared.
	/// </summary>
	public static MarkupText Menu(MailPosition held, MarkupText text) =>
		ServerLayout.CommandMenu(text,
			new CommandChoice("Read", Read(held)),
			new CommandChoice("Thread", $"@mail/thread {Conversation(held)}"),
			held.Mail.Cleared
				? new CommandChoice("Restore", $"@mail/unclear {Target(held)}")
				: new CommandChoice("Clear", $"@mail/clear {Target(held)}"));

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
			items.Add(ServerLayout.PromptLink("Reply", $"@mail/reply {Target(held)}="));
		}

		items.Add(ServerLayout.PromptLink("Reply all", $"@mail/replyall {Target(held)}="));
		items.Add(ServerLayout.PromptLink("Forward", $"@mail/fwd {Target(held)}="));
		items.Add(ServerLayout.CommandLink("Thread", $"@mail/thread {Conversation(held)}"));
		items.Add(held.Mail.Cleared
			? ServerLayout.CommandLink("Restore", $"@mail/unclear {Target(held)}")
			: ServerLayout.CommandLink("Clear", $"@mail/clear {Target(held)}"));
		return ServerLayout.Actions(items);
	}
}
