using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary>
/// The links @mail's output carries for a client that shows them: each names a message the way the reader would type
/// it, so a click does what typing it would.
/// </summary>
public class MailLinkTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private async ValueTask<(TestIsolationHelpers.TestPlayer Player, IMUSHCodeParser Parser)> PlayerAsync(string name)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, name);
		return (player, WebAppFactoryArg.CommandParserFor(player.DbRef, player.Handle));
	}

	private async ValueTask<string[]> RenderedAfterAsync(TestIsolationHelpers.TestPlayer player, IMUSHCodeParser parser, string command)
	{
		var before = WebAppFactoryArg.Notifications.RawCountFor(player.DbRef);
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		return [.. WebAppFactoryArg.Notifications.RawFor(player.DbRef).Skip(before)
			.Select(message => message switch { MString markup => markup.Render(MarkupFormat.Html), string text => text })];
	}

	/// <summary>
	/// A filtered list numbers each message by its place in its folder, and its number reads that message by id: the
	/// second message is still 2 when <c>unread</c> leaves the first out.
	/// </summary>
	[Test]
	public async ValueTask ListNumbersAreFolderPositionsThatReadTheMessage()
	{
		var (player, parser) = await PlayerAsync("MailLinkList");
		var self = $"#{player.DbRef.Number}";
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain($"@mail {self}=First link/One."));
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain($"@mail {self}=Second link/Two."));
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain("@mail 0:1"));

		var listed = string.Join("\n", await RenderedAfterAsync(player, parser, "@mail/list unread"));
		var (first, second) = (await HeldAsync(player, "First link"), await HeldAsync(player, "Second link"));

		await Assert.That(listed).Contains("Second link");
		await Assert.That(listed).Contains(">2<");
		await Assert.That(listed).Contains($"xch_cmd=\"@mail {second.Message}\"");
		await Assert.That(listed).DoesNotContain($"@mail {first.Message}");
		await Assert.That(listed).Contains($"@mail/thread {second.Thread}");
		await Assert.That(listed).Contains($"@mail/clear {second.Message}");
	}

	/// <summary>
	/// A message the reader holds has its subject as a menu of Thread and Clear, and no line of links under it.
	/// </summary>
	[Test]
	public async ValueTask ReadMessageSubjectIsItsMenu()
	{
		var (player, parser) = await PlayerAsync("MailLinkRead");
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain($"@mail #{player.DbRef.Number}=Act on me/Body."));

		var read = string.Join("\n", await RenderedAfterAsync(player, parser, "@mail 0:1"));
		var held = await HeldAsync(player, "Act on me");

		await Assert.That(read).Contains("ms-menu");
		await Assert.That(read).Contains($"@mail/thread {held.Thread}");
		await Assert.That(read).Contains($"@mail/clear {held.Message}");
		await Assert.That(read).DoesNotContain("@mail/reply");
		await Assert.That(read).DoesNotContain("@mail/fwd");
	}

	/// <summary>
	/// A Clear link made before an earlier message is filed still clears its own message, which then sits one number up.
	/// </summary>
	[Test]
	public async ValueTask ALinkStillReachesItsMessageAfterEarlierMailIsFiled()
	{
		var (player, parser) = await PlayerAsync("MailLinkFiled");
		var self = $"#{player.DbRef.Number}";
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain($"@mail {self}=Filed away/One."));
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain($"@mail {self}=Kept here/Two."));
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain($"@mail {self}=Left alone/Three."));
		var listed = string.Join("\n", await RenderedAfterAsync(player, parser, "@mail/list"));
		var kept = await HeldAsync(player, "Kept here");
		var clear = $"@mail/clear {kept.Message}";
		await Assert.That(listed).Contains(clear);

		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain("@mail/file 0:1=1"));
		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(clear));

		await Assert.That((await HeldAsync(player, "Kept here")).Cleared).IsTrue();
		await Assert.That((await HeldAsync(player, "Left alone")).Cleared).IsFalse();
	}

	/// <summary>
	/// Every message in a thread opens from it: the reader's own copy by <c>@mail</c>, and a message they sent and do not
	/// hold by <c>@mail/review</c>, which shows what they sent.
	/// </summary>
	[Test]
	public async ValueTask EveryMessageInAThreadOpens()
	{
		var (sender, senderParser) = await PlayerAsync("MailLinkThreadA");
		var (other, otherParser) = await PlayerAsync("MailLinkThreadB");
		await senderParser.CommandParse(sender.Handle, ConnectionService, MarkupText.Plain($"@mail #{other.DbRef.Number}=Boat trip/Bring a coat."));
		await otherParser.CommandParse(other.Handle, ConnectionService, MarkupText.Plain("@mail/reply 1=Will do."));
		var sent = await HeldAsync(other, "Boat trip");
		var reply = await HeldAsync(sender, "Re: Boat trip");

		var thread = string.Join("\n", await RenderedAfterAsync(sender, senderParser, "@mail/thread 1"));

		await Assert.That(thread).Contains($"@mail/review {sent.Message}");
		await Assert.That(thread).Contains($"@mail {reply.Message}");
		await Assert.That(thread).DoesNotContain("Thread ");

		var reviewed = string.Join("\n", await RenderedAfterAsync(sender, senderParser, $"@mail/review {sent.Message}"));
		await Assert.That(reviewed).Contains("Bring a coat.");
	}

	private async ValueTask<SharpMail> HeldAsync(TestIsolationHelpers.TestPlayer player, string subject) =>
		await Mediator.CreateStream(new GetAllMailListQuery((await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<SharpPlayer>()))
			.SingleAsync(held => held.Subject.ToPlainText() == subject);

	/// <summary>
	/// The new-mail notice links by the message's id, and <c>@mail &lt;id&gt;</c> reads the reader's copy wherever it
	/// was filed.
	/// </summary>
	[Test]
	public async ValueTask NewMailNoticeLinksByIdAndTheIdReadsTheMessage()
	{
		var (player, parser) = await PlayerAsync("MailLinkNew");
		var told = string.Join("\n", await RenderedAfterAsync(player, parser, $"@mail #{player.DbRef.Number}=By id/Found by its id."));

		var mail = await Mediator.CreateStream(new GetAllMailListQuery((await Mediator.Send(new GetObjectNodeQuery(player.DbRef))).Expect<SharpPlayer>()))
			.SingleAsync(held => held.Subject.ToPlainText() == "By id");
		await Assert.That(told).Contains($"xch_cmd=\"@mail {mail.Message}\"");

		await parser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain("@mail/file 0:1=1"));
		var read = string.Join("\n", await RenderedAfterAsync(player, parser, $"@mail {mail.Message}"));

		await Assert.That(read).Contains("Found by its id.");
		await Assert.That(read).Contains("Message 1:1");
	}
}
