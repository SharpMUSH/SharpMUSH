using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Controllers;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// +help reading its topics from the wiki: the bundled plus-help-wiki package, installed from the catalogue and driven with
/// typed commands as a player and as a wizard. Each test installs the package and removes it again. Not in parallel: +help
/// is global.
/// </summary>
[NotInParallel]
public class PlusHelpWikiIntegrationTests
{
	private const string BuiltIn = "the search reads bodies without evaluating them";

	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IConnectionService ConnectionService => Services.GetRequiredService<IConnectionService>();
	private IMediator Mediator => Services.GetRequiredService<IMediator>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;

	private async Task<string> God(string command) =>
		(await WebAppFactoryArg.CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message.ToPlainText()?.Trim()
		?? string.Empty;

	/// <summary>What <paramref name="player"/> was told while <paramref name="command"/> ran, with line breaks as spaces.</summary>
	private async Task<string> As(TestIsolationHelpers.TestPlayer player, string command)
	{
		var before = Notifications.CountFor(player.DbRef);
		await WebAppFactoryArg.CommandParser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		var said = string.Join(' ', Notifications.For(player.DbRef).Skip(before));
		return string.Join(' ', said.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
	}

	/// <summary>What <paramref name="command"/> shows <paramref name="player"/>, as Pueblo, where a link names its command.</summary>
	private async Task<string> LinksIn(TestIsolationHelpers.TestPlayer player, string command)
	{
		var before = Notifications.RawCountFor(player.DbRef);
		await WebAppFactoryArg.CommandParser.CommandParse(player.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join('\n', Notifications.RawFor(player.DbRef).Skip(before)
			.Select(message => message is MString text ? text.Render(MarkupFormat.Pueblo) : ""));
	}

	/// <summary>A connected player in a room of its own.</summary>
	private async Task<TestIsolationHelpers.TestPlayer> Player(string prefix, bool wizard = false)
	{
		var god = (await Mediator.Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		var home = await Mediator.Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName($"{prefix}Room"), god));
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, ConnectionService, prefix, home);
		if (wizard)
		{
			await God($"@set #{player.DbRef.Number}=WIZARD");
		}

		return player;
	}

	/// <summary>A topic name no other test uses, as <c>+help</c> takes it, and the page it is kept on.</summary>
	private static (string Topic, string Page) NewTopic()
	{
		var word = TestIsolationHelpers.GenerateUniqueName("Hw").ToLowerInvariant().Replace("_", "");
		return ($"{word} rules", $"help:{word}_rules");
	}

	private async Task InstallAsync()
	{
		// Other suites move package objects, and a $-command is found only in the master room.
		var objects = await Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("plus-help");
		await God($"@teleport {DBRef.Parse(objects.Single(o => o.Ref == "librarian").Objid)}=#2");
		foreach (var package in new[] { "plus-help-wiki", "plus-help-wiki-config" })
		{
			var controller = ActivatorUtilities.CreateInstance<PackagesController>(Services);
			var applied = await controller.Apply(new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
			await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
			await WebAppFactoryArg.QueueBarrierAsync();
		}
	}

	private async Task UninstallAsync() => await Services.UninstallWithBridgesAsync("plus-help-wiki");

	[Test]
	public async Task AnEditedPage_IsWhatHelpShows_UntilASettingTurnsItOff()
	{
		var edited = TestIsolationHelpers.GenerateUniqueName("Edited");
		try
		{
			await InstallAsync();
			var ann = await Player("HwAnn");
			var staff = await Player("HwStaff", wizard: true);

			await Assert.That(await As(ann, "+help plus-help/search")).Contains(BuiltIn).And.Contains("@wiki help:plus-help.search");

			await As(staff, $"@wiki/edit help:plus-help.search=Look for a topic. {edited}");
			await Assert.That(await As(ann, "+help plus-help/search")).Contains(edited).And.DoesNotContain(BuiltIn);
			await Assert.That(await As(ann, $"+help/search {edited}")).Contains("plus-help/search");
			await Assert.That(await As(ann, "+help/sources")).Contains("Read from the wiki").And.Contains("plus-help");

			// One system's built-in topics, with the wiki still on for the others.
			await Assert.That(await As(staff, "+config/add help/builtin=plus-help")).Contains("Done:");
			await Assert.That(await As(ann, "+help plus-help/search")).Contains(BuiltIn).And.DoesNotContain(edited).And.DoesNotContain("@wiki");
			await Assert.That(await As(staff, "+config/add help/builtin=nosuchsystem")).Contains("No +help source is called nosuchsystem");
			await As(staff, "+config/reset help/builtin");
			await Assert.That(await As(ann, "+help plus-help/search")).Contains(edited);

			// Every system's.
			await Assert.That(await As(ann, "+config help/wiki=no")).Contains("needs the config.admin permission");
			await As(staff, "+config help/wiki=no");
			await Assert.That(await As(ann, "+help plus-help/search")).Contains(BuiltIn).And.DoesNotContain(edited);
			await Assert.That(await As(ann, "+help/sources")).DoesNotContain("Read from the wiki");
			await As(staff, "+config/reset help/wiki");

			// Without the package, +help has its built-in topics.
			await UninstallAsync();
			await Assert.That(await As(ann, "+help plus-help/search")).Contains(BuiltIn).And.DoesNotContain(edited);
		}
		finally
		{
			await UninstallAsync();
			await God("@wiki/delete/quiet help:plus-help.search");
		}
	}

	[Test]
	public async Task APageThePlayerMayNotRead_IsNoTopicForThem()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("HwAnn");
			var staff = await Player("HwStaff", wizard: true);

			await As(staff, "@wiki/require help:plus-help.search=read wiki.admin");

			await Assert.That(await As(ann, "+help plus-help/search")).Contains("No local topic").And.DoesNotContain(BuiltIn)
				.Because("the built-in topic does not stand in for a page the player may not read");
			await Assert.That(await As(ann, "+help/list plus-help")).DoesNotContain("plus-help/search").And.Contains("plus-help/sources");
			await Assert.That(await As(ann, "+help/search bodies without evaluating")).DoesNotContain("plus-help/search");
			await Assert.That(await As(staff, "+help plus-help/search")).Contains(BuiltIn);
		}
		finally
		{
			await God("@wiki/require/quiet help:plus-help.search=read");
			await UninstallAsync();
		}
	}

	[Test]
	public async Task StaffWriteTheGamesTopicsAsPages()
	{
		var (topic, page) = NewTopic();
		try
		{
			await InstallAsync();
			var ann = await Player("HwAnn");
			var staff = await Player("HwStaff", wizard: true);

			await Assert.That(await As(ann, $"+help/write {topic}=Mine.")).Contains("Permission denied").And.Contains("wiki.admin");
			await Assert.That(await God($"think wiki({page},revision)")).StartsWith("#-1");

			await Assert.That(await As(staff, $"+help/write {topic}=Be kind; share, please: %[this%] is 50%% off."))
				.IsEqualTo($"[HELP] Done: Wrote game/{topic} on the wiki page {page}.");
			await Assert.That(await God($"think wiki({page},markdown)")).IsEqualTo("Be kind; share, please: [this] is 50% off.");
			await Assert.That(await God($"think wiki({page},categories)")).IsEqualTo("plus_help");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("Be kind; share, please:").And.Contains($"@wiki {page}");

			// The start of a switch is enough, and writing again changes the page.
			await Assert.That(await As(staff, $"+help/wri {topic}=Second version.")).IsEqualTo($"[HELP] Done: Wrote game/{topic} on the wiki page {page}.");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("Second version.").And.DoesNotContain("Be kind");

			await Assert.That(await As(staff, $"+help/add {topic}=Third version.")).IsEqualTo($"[HELP] Done: Wrote game/{topic} on the wiki page {page}.");
			await As(staff, $"+help/write {topic}=Second version.");
			await Assert.That(await As(staff, $"+help/rename {topic}={topic} two")).Contains("A wiki page keeps its name.");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("Second version.");

			await Assert.That(await As(staff, $"+help/restrict {topic}=flag^")).Contains("That is not a lock: flag^");
			await Assert.That(await As(staff, $"+help/restrict {topic}=perm^no.such")).Contains("There is no permission called no.such");
			await Assert.That(await As(staff, $"+help/restrict {topic}=perm^wiki.admin"))
				.IsEqualTo($"[HELP] Done: game/{topic} is now shown only to: perm^wiki.admin");
			await Assert.That(await God($"think wiki({page},lock)")).IsEqualTo("PERM^wiki.admin");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("No local topic");
			await Assert.That(await As(staff, $"+help {topic}")).Contains("Second version.");
			await Assert.That(await As(staff, $"+help/unrestrict {topic}")).IsEqualTo($"[HELP] Done: game/{topic} has no lock of its own now.");
			await Assert.That(await As(staff, $"+help/unrestrict {topic}")).Contains("That game topic has no lock of its own.");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("Second version.");

			await Assert.That(await As(ann, $"+help/delete {topic}")).Contains("Permission denied");
			await Assert.That(await As(staff, $"+help/delete {topic}={topic}s")).Contains("The two names differ, so nothing was deleted.");
			await Assert.That(await As(staff, $"+help/delete {topic}={topic}")).IsEqualTo($"[HELP] Done: Deleted game/{topic}.");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("No local topic");
			await Assert.That(await As(staff, $"+help/delete {topic}")).Contains("No game topic by that name.");
			await Assert.That(await As(staff, $"+help/write {topic}")).Contains("Usage: +help/write");
		}
		finally
		{
			await God($"@wiki/delete/quiet {page}");
			await UninstallAsync();
		}
	}

	/// <summary>
	/// However staff write a link to another topic, the page is saved with a wiki link, which a web page draws, and +help
	/// draws the same link as one that shows the topic.
	/// </summary>
	[Test]
	public async Task TopicsLinkToEachOther_OnTheWikiAndInHelp()
	{
		var (topic, page) = NewTopic();
		var (other, otherPage) = NewTopic();
		try
		{
			await InstallAsync();
			var ann = await Player("HwLinkAnn");
			var staff = await Player("HwLinkStaff", wizard: true);
			await As(staff, $"+help/write {other}=The other one.");

			await As(staff, $"+help/write {topic}=Read %[{other}%] or `+help {other}`. Then %[plus-help/search%]. Not %[nothing here%], `%[{other}%]` or %[text%](https://example.com).");
			await Assert.That(await God($"think wiki({page},markdown)")).IsEqualTo(
				$"Read [[{other}|{otherPage}]] or [[+help {other}|{otherPage}]]. Then [[plus-help/search|help:plus-help.search]]. "
				+ $"Not [nothing here], `[{other}]` or [text](https://example.com).");

			// Code between two backticks stays as typed, and so does the name of a topic that has no page.
			await As(staff, $"+help/write {topic}=Type ``%[{other}%]`` or `` `+help {other}` ``. Read `+help plus-help/index` and `+help {other}`.");
			await Assert.That(await God($"think wiki({page},markdown)")).IsEqualTo(
				$"Type ``[{other}]`` or `` `+help {other}` ``. Read `+help plus-help/index` and [[+help {other}|{otherPage}]].");
			await Assert.That(await LinksIn(ann, $"+help {topic}")).Contains("+help plus-help/index");
			await As(staff, $"+help/write {topic}=Read %[{other}%] and %[plus-help/search%].");

			// The links are commands, which only the markup carries.
			await Assert.That(await LinksIn(ann, $"+help {topic}")).Contains($"+help game/{other}").And.Contains("+help plus-help/search")
				.And.DoesNotContain($"@wiki {otherPage}");

			// Written on the wiki, with a heading; and a command that names a topic, or does not.
			await As(staff, $"@wiki/edit {page}=See %[%[it|{otherPage}#rules%]%], `+help {other}` and `+help nosuchtopic`.");
			await Assert.That(await LinksIn(ann, $"+help {topic}")).Contains($"\"+help game/{other}").And.Contains($"\"+help {other}")
				.And.DoesNotContain("\"+help nosuchtopic");
		}
		finally
		{
			await God($"@wiki/delete/quiet {page}");
			await God($"@wiki/delete/quiet {otherPage}");
			await UninstallAsync();
		}
	}

	/// <summary>A topic staff locked while it was built in keeps its lock when its text moves to a page.</summary>
	[Test]
	public async Task ABuiltInTopicsLockMovesToItsPage()
	{
		var word = TestIsolationHelpers.GenerateUniqueName("Hm").ToLowerInvariant().Replace("_", "");
		try
		{
			await InstallAsync();
			var bea = await Player("HwMoveBea");
			var staff = await Player("HwMoveStaff", wizard: true);
			await As(staff, "+config/add help/builtin=game");
			await Assert.That(await As(staff, $"+help/write {word}=Built in text.")).DoesNotContain("wiki page");
			await As(staff, $"+help/restrict {word}=flag^wizard");
			await As(staff, "+config/reset help/builtin");

			await As(staff, $"+help/write {word}=Page text.");

			await Assert.That(await God($"think wiki(help:{word},lock)")).IsEqualTo("FLAG^WIZARD");
			await Assert.That(await As(bea, $"+help {word}")).Contains("No local topic");
			await Assert.That(await As(staff, $"+help {word}")).Contains("Page text.");
		}
		finally
		{
			await God($"@wiki/delete/quiet help:{word}");
			await UninstallAsync();
		}
	}

	/// <summary>Any key @lock takes locks a page, and the pages of the topics below it, for players and for web visitors.</summary>
	[Test]
	public async Task ALockCoversTheTopicsBelowIt()
	{
		var word = TestIsolationHelpers.GenerateUniqueName("Hw").ToLowerInvariant().Replace("_", "");
		var (topic, page, below) = ($"{word}", $"help:{word}", $"help:{word}/rules");
		try
		{
			await InstallAsync();
			var ann = await Player("HwAnn");
			var bea = await Player("HwBea");
			var staff = await Player("HwStaff", wizard: true);
			await As(staff, $"+help/write {topic}=Top text.");
			await As(staff, $"+help/write {topic}/rules=Rules text.");

			await Assert.That(await As(staff, $"+help/restrict {topic}==#{ann.DbRef.Number}|flag^wizard"))
				.IsEqualTo($"[HELP] Done: game/{topic} is now shown only to: =#{ann.DbRef.Number}|flag^wizard");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("Top text.").And.Contains("Shown only to:");
			await Assert.That(await As(ann, $"+help {topic}/rules")).Contains("Rules text.");
			foreach (var hidden in new[] { page, below })
			{
				await Assert.That(await As(bea, $"think wiki({hidden})")).StartsWith("#-1");
				await Assert.That(await As(bea, $"@wiki {hidden}")).DoesNotContain("text.");
				await Assert.That(await God($"think wikiaccess({hidden},read,#-1)")).IsEqualTo("0").Because("a web visitor passes no lock");
			}

			await Assert.That(await As(bea, $"+help {topic}/rules")).Contains("No local topic");
			await Assert.That(await As(bea, "+help/list game")).DoesNotContain(topic);
			await Assert.That(await As(bea, "think wikicategory(plus_help)")).DoesNotContain(page);
			await Assert.That(await As(bea, "think wikisearch(text)")).DoesNotContain(word);

			// A topic written below a locked one starts with its lock.
			await As(staff, $"+help/write {topic}/new=New text.");
			await Assert.That(await As(bea, $"+help {topic}/new")).Contains("No local topic");
			await Assert.That(await As(ann, $"+help {topic}/new")).Contains("New text.");

			// A lock of its own is asked for as well, and coming off leaves the one above.
			await As(staff, $"+help/restrict {topic}/rules=flag^wizard");
			await Assert.That(await As(ann, $"+help {topic}/rules")).Contains("No local topic");
			await Assert.That(await As(staff, $"+help/unrestrict {topic}/rules")).Contains("A topic above it is still shown only to:");
			await Assert.That(await As(ann, $"+help {topic}/rules")).Contains("Rules text.");
			await Assert.That(await As(bea, $"+help {topic}/rules")).Contains("No local topic");

			// A lock given to a page on the wiki stays when the topic above it changes.
			await As(staff, $"@wiki/require {below}=read role^wizard");
			await Assert.That(await As(staff, $"+help/unrestrict {topic}")).Contains($"{below} keeps the lock it was given on the wiki.");
			await Assert.That(await As(bea, $"+help {topic}")).Contains("Top text.").And.DoesNotContain("Shown only to:");
			await Assert.That(await As(bea, $"+help {topic}/new")).Contains("New text.");
			await Assert.That(await As(bea, $"+help {topic}/rules")).Contains("No local topic");
		}
		finally
		{
			foreach (var made in new[] { page, below, $"{page}/new" }) await God($"@wiki/delete/quiet {made}");
			await UninstallAsync();
		}
	}

	/// <summary>
	/// A subtopic is a subpage and a space is a _, so each finds the other. The wiki's own addresses cannot be a
	/// subpage's name.
	/// </summary>
	[Test]
	public async Task ASubtopicIsASubpage()
	{
		var (topic, page) = NewTopic();
		try
		{
			await InstallAsync();
			var ann = await Player("HwSubAnn");
			var staff = await Player("HwSubStaff", wizard: true);
			await As(staff, $"+help/write {topic}=The rules.");
			await Assert.That(await As(staff, $"+help/write {topic}/your pets=Pets stay outside."))
				.IsEqualTo($"[HELP] Done: Wrote game/{topic}/your pets on the wiki page {page}/your_pets.");

			await Assert.That(await As(ann, $"+help {topic}")).Contains("Subtopics: your pets");
			await Assert.That(await As(ann, $"+help {topic}/your pets")).Contains("Pets stay outside.");
			await Assert.That(await God($"think wiki({page},subpages)")).IsEqualTo($"{page}/your_pets");
			await Assert.That(await As(ann, $"@wiki {page}/your_pets")).Contains("Pets stay outside.").And.Contains("Above");

			await Assert.That(await As(staff, $"+help/write {topic}/edit=No.")).Contains("cannot end in /edit");
			await Assert.That(await As(staff, $"+help/write {topic}//x=No.")).Contains("A topic name is words");
			await As(staff, $"@wiki/require {page}/your_pets=read wiki.admin");
			await Assert.That(await As(ann, $"+help {topic}")).DoesNotContain("your pets");
			await Assert.That(await As(ann, $"think wiki({page},subpages)")).IsEmpty();
		}
		finally
		{
			await God($"@wiki/delete/quiet {page}/your_pets");
			await God($"@wiki/delete/quiet {page}");
			await UninstallAsync();
		}
	}

	/// <summary>The staff topics of +help itself are pages only staff read.</summary>
	[Test]
	public async Task StaffTopicsAreLockedPages()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("HwAnn");
			var staff = await Player("HwStaff", wizard: true);

			await Assert.That(await As(staff, "+help plus-help/locks")).Contains("@wiki help:plus-help.locks").And.Contains("Shown only to: FLAG^WIZARD|FLAG^ROYALTY");
			await Assert.That(await As(staff, "@wiki/access help:plus-help.locks")).Contains("FLAG^WIZARD|FLAG^ROYALTY");
			await Assert.That(await As(ann, "+help plus-help/locks")).Contains("No local topic");
			await Assert.That(await As(ann, "+help/list plus-help")).DoesNotContain("locks").And.Contains("plus-help/search");
			await Assert.That(await As(ann, "@wiki help:plus-help.locks")).DoesNotContain("A source declares");
			await Assert.That(await God("think wikiaccess(help:plus-help.write,read,#-1)")).IsEqualTo("0");
		}
		finally
		{
			await UninstallAsync();
		}
	}

	[Test]
	public async Task ATopicWrittenBeforeTheWikiWasUsed_IsShownUntilItHasAPage()
	{
		var (topic, page) = NewTopic();
		try
		{
			var staff = await Player("HwStaff", wizard: true);
			await InstallAsync();
			await As(staff, "+config/add help/builtin=game");
			await Assert.That(await As(staff, $"+help/write {topic}=Kept in the game.")).IsEqualTo($"[HELP] Done: Wrote game/{topic}.");
			await As(staff, "+config/reset help/builtin");

			await Assert.That(await As(staff, $"+help {topic}")).Contains("Kept in the game.");
			await Assert.That(await As(staff, $"+help/restrict {topic}=flag^wizard")).Contains($"game/{topic} is now shown only to: flag^wizard");
			await Assert.That(await As(staff, $"+help/unrestrict {topic}")).Contains("Done:");

			await Assert.That(await As(staff, $"+help/rename {topic}={topic} two")).Contains($"is now game/{topic} two");
			await Assert.That(await As(staff, $"+help {topic} two")).Contains("Kept in the game.");
			await Assert.That(await As(staff, $"+help/rename {topic} two={topic}")).Contains($"is now game/{topic}.");

			await As(staff, $"+help/write {topic}=Kept on the wiki.");
			await Assert.That(await As(staff, $"+help {topic}")).Contains("Kept on the wiki.").And.DoesNotContain("Kept in the game.");
			await As(staff, $"+help/delete {topic}");
			await Assert.That(await As(staff, $"+help {topic}")).Contains("No local topic").Because("the built-in text goes with the page");
		}
		finally
		{
			await God($"@wiki/delete/quiet {page}");
			await UninstallAsync();
		}
	}

	[Test]
	public async Task OnlyWikiAdminsFileAPageAsHelp()
	{
		var (topic, page) = NewTopic();
		try
		{
			await InstallAsync();
			var editor = await Player("HwEditor");
			await God($"@permission/allow #{editor.DbRef.Number}=wiki.create");
			await God($"@permission/allow #{editor.DbRef.Number}=wiki.edit");
			await As(editor, $"@wiki/create Help:{topic}=Not staff.");
			await Assert.That(await God($"think wiki({page},markdown)")).IsEqualTo("Not staff.").Because("wiki.create is enough to make a page");

			await As(editor, $"@wiki/category {page}=plus_help");

			await Assert.That(await God($"think wiki({page},categories)")).IsEqualTo("");
			await Assert.That(await As(editor, $"+help {topic}")).Contains("No local topic");
			var staff = await Player("HwStaff", wizard: true);
			await Assert.That(await As(staff, $"+help/write {topic}=Mine.")).Contains("that is not a +help file");
			await Assert.That(await God($"think wiki({page},markdown)")).IsEqualTo("Not staff.");
		}
		finally
		{
			await God($"@wiki/delete/quiet {page}");
			await UninstallAsync();
		}
	}

	[Test]
	public async Task AReaderGetsTheirLanguage()
	{
		var (topic, page) = NewTopic();
		try
		{
			await InstallAsync();
			var ann = await Player("HwAnn");
			var staff = await Player("HwStaff", wizard: true);
			await As(staff, $"+help/write {topic}=Be kind.");
			await As(staff, $"@wiki/translate {page}/fr=Soyez gentils.");

			await Assert.That(await As(ann, $"+help {topic}")).Contains("Be kind.");
			await God($"&LOCALE #{ann.DbRef.Number}=fr");
			await Assert.That(await As(ann, $"+help {topic}")).Contains("Soyez gentils.").And.DoesNotContain("Be kind.");
		}
		finally
		{
			await God($"@wiki/delete/quiet {page}");
			await UninstallAsync();
		}
	}

	[Test]
	public async Task NobodyButTheLibrarianMayAskForPages()
	{
		try
		{
			await InstallAsync();
			var ann = await Player("HwAnn");
			await Assert.That(await As(ann, "think helppages(list,plus-help)")).IsEqualTo("#-1 PERMISSION DENIED");
			await Assert.That(await God("think helppages(list,plus-help)")).IsEqualTo("#-1 PERMISSION DENIED");
		}
		finally
		{
			await UninstallAsync();
		}
	}
}
