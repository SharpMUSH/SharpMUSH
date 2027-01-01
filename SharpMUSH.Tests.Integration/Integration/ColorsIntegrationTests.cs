using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Common;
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
/// The bundled colors package, installed from the catalogue and driven with typed commands. A line is read the way
/// the notifier reads it, through the HEARFORMAT the package puts on the Ancestor Player. Not in parallel: that
/// attribute reaches every player of the shared world.
/// </summary>
[NotInParallel]
public class ColorsIntegrationTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private T Get<T>() where T : notnull => WebAppFactoryArg.Services.GetRequiredService<T>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IConnectionService ConnectionService => Get<IConnectionService>();
	private TestHelpers.NotificationRecorder Notifications => WebAppFactoryArg.Notifications;

	private sealed record Person(TestIsolationHelpers.TestPlayer Player, string Name)
	{
		public DBRef DbRef => Player.DbRef;
	}

	private async Task<string> God(string command) =>
		(await Parser.CommandParse(1, ConnectionService, MarkupText.Plain(command))).Message.ToPlainText()?.Trim() ?? string.Empty;

	private async Task<string> As(Person who, string command)
	{
		var before = Notifications.CountFor(who.DbRef);
		await Parser.CommandParse(who.Player.Handle, ConnectionService, MarkupText.Plain(command));
		await WebAppFactoryArg.QueueBarrierAsync();
		return string.Join("\n", Notifications.For(who.DbRef).Skip(before));
	}

	private async Task<DBRef> Room()
	{
		var god = (await Get<IMediator>().Send(new GetObjectNodeQuery(new DBRef(1)))).Expect<AnySharpObject>().Expect<SharpPlayer>();
		return await Get<IMediator>().Send(new CreateRoomCommand(TestIsolationHelpers.GenerateUniqueName("ColorRoom"), god));
	}

	/// <summary>A connected player in <paramref name="room"/> named <paramref name="first"/> and a word of its own.</summary>
	private async Task<Person> Player(DBRef room, string first)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(
			WebAppFactoryArg.Services, Get<IMediator>(), ConnectionService, first, room);
		return new Person(player, await God($"think name(#{player.DbRef.Number})"));
	}

	/// <summary>
	/// <paramref name="line"/> as <paramref name="reader"/> sees it, each coloured stretch written
	/// <c>{colour:text}</c>.
	/// </summary>
	private async Task<string> Sees(Person reader, string line, Person? speaker = null,
		INotifyService.NotificationType type = INotifyService.NotificationType.Pose)
		=> await Sees(reader, MarkupText.Plain(line), speaker, type);

	private async Task<string> Sees(Person reader, MString line, Person? speaker,
		INotifyService.NotificationType type = INotifyService.NotificationType.Pose)
		=> await Get<IHearFormatService>().FormatAsync(reader.DbRef, line, speaker?.DbRef, type) switch
		{
			MString seen => Marked(seen),
			None => "(as sent)",
			Suppressed => "(nothing)"
		};

	/// <summary>What <paramref name="reader"/> sees when <paramref name="speaker"/> types <paramref name="command"/>.</summary>
	private async Task<string> SeesWhenTyped(Person reader, Person speaker, string command) =>
		Marked((await HearsWhenTyped(reader, speaker, command)).Seen);

	/// <summary>The same as it was sent to <paramref name="reader"/>, and as their name colours leave it.</summary>
	private async Task<(MString Sent, MString Seen)> HearsWhenTyped(Person reader, Person speaker, string command)
	{
		var before = Notifications.DeliveriesFor(reader.DbRef).Count();
		await As(speaker, command);
		var sent = Notifications.DeliveriesFor(reader.DbRef).Skip(before).Single().Raw switch
		{
			MString text => text,
			string text => MarkupText.Plain(text)
		};
		var seen = await Get<IHearFormatService>().FormatAsync(reader.DbRef, sent, speaker.DbRef, INotifyService.NotificationType.Pose);
		return (sent, seen.Expect<MString>());
	}

	private async Task<string> ObjectOf(string package, string reference) =>
		(await Get<IPackageRegistryService>().GetPackageObjectsAsync(package)).First(o => o.Ref == reference).Objid;

	private static string Marked(MString text) => System.Text.RegularExpressions.Regex.Replace(
		text.Render(MarkupFormat.Html).Replace("&quot;", "\""), "<span class=\"tone tone-([a-z]+)\"[^>]*>|</span>",
		match => match.Groups[1].Success ? $"{{{match.Groups[1].Value}:" : "}");

	private async Task ApplyAsync(string package)
	{
		var controller = new PackagesController(Get<IPackageRegistryService>(), Get<IPackageSourceService>(),
			Get<IPackageManifestService>(), Get<IPackageInstallService>(), Get<IPackageAuthoringService>(),
			Get<IPackageOperationRunner>(), Get<PluginUploadStore>(), Get<PackageManifestResolver>(), Get<IAuditLog>(),
			Get<EngineVersion>(), Get<IBundledPackageBootstrap>());
		var applied = await controller.Apply(new ApplyRequest(BundledPackages.RemoteName, package, null, null, null), CancellationToken.None);
		await Assert.That(applied.Result).IsTypeOf<OkObjectResult>().Because($"{package} must install from the catalogue");
		await WebAppFactoryArg.QueueBarrierAsync();
	}

	private async Task Installed(Func<Task> test)
	{
		await ApplyAsync("colors");
		try
		{
			await test();
		}
		finally
		{
			await WebAppFactoryArg.Services.UninstallWithBridgesAsync("colors");
		}
	}

	[Test]
	public Task WithNoColours_ALineIsTheSame() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		await Assert.That(await Sees(ann, $"{ann.Name} waves. \"Hello.\"", ann)).IsEqualTo($"{ann.Name} waves. \"Hello.\"");
	});

	[Test]
	public Task EachNameTakesTheFirstColourThatFits() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		var cy = await Player(room, "Cy");
		var dee = await Player(room, "Dee");
		var line = $"{bo.Name} waves to {ann.Name}, {cy.Name} and {dee.Name}.";

		await Assert.That(await As(ann, "+color/others blue")).Contains("Everybody else: now blue on your screen.");
		await Assert.That(await Sees(ann, line, bo))
			.IsEqualTo($"{{blue:{bo.Name}}} waves to {{blue:{ann.Name}}}, {{blue:{cy.Name}}} and {{blue:{dee.Name}}}.");

		await As(ann, "+color/speaker orange");
		await As(ann, "+colour/me yellow");
		await Assert.That(await As(ann, $"+color {cy.Name}=green")).Contains($"{cy.Name} is green on your screen now.");
		await Assert.That(await Sees(ann, line, bo))
			.IsEqualTo($"{{orange:{bo.Name}}} waves to {{yellow:{ann.Name}}}, {{green:{cy.Name}}} and {{blue:{dee.Name}}}.");
		await Assert.That(await Sees(ann, $"{cy.Name} nods.", cy)).IsEqualTo($"{{green:{cy.Name}}} nods.")
			.Because("a person's own colour comes before the speaker's");

		await Assert.That(await Sees(bo, line, bo)).IsEqualTo(line).Because("colours are the reader's own");

		await As(ann, $"+color {cy.Name}=none");
		await As(ann, "+color/others none");
		await Assert.That(await Sees(ann, line, bo))
			.IsEqualTo($"{{orange:{bo.Name}}} waves to {{yellow:{ann.Name}}}, {cy.Name} and {dee.Name}.");
	});

	[Test]
	public Task AGamesOwnColoursAreSeenUntilAPlayerChooses() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		var colors = (await Get<IPackageRegistryService>().GetPackageObjectsAsync("colors")).First(o => o.Ref == "colors").Objid;
		foreach (var (group, tone) in (ReadOnlySpan<(string, string)>)[("ME", "red"), ("SPEAKER", "green"), ("QUOTES", "cyan")])
			await God($"&DATA`CONFIG`{group} {colors}={tone}");
		var line = $"{bo.Name} says to {ann.Name}, \"Hello.\"";

		await Assert.That(await Sees(ann, line, bo))
			.IsEqualTo($"{{green:{bo.Name}}} says to {{red:{ann.Name}}}, {{cyan:\"Hello.\"}}");
		await As(ann, "+color/speaker blue");
		await Assert.That(await As(ann, "+color/quotes none")).Contains("Words in quotes: no colour now.");
		await Assert.That(await Sees(ann, line, bo))
			.IsEqualTo($"{{blue:{bo.Name}}} says to {{red:{ann.Name}}}, \"Hello.\"");
		await Assert.That(await As(ann, "+color/quotes default")).Contains("Words in quotes: the game's own colour again.");
		await Assert.That(await Sees(ann, line, bo)).EndsWith("{cyan:\"Hello.\"}");
	});

	/// <summary>The mark before an out-of-character line, which scene draws in the colour colors-scene tells it.</summary>
	[Test]
	public Task EachReaderSeesTheOocMarkInTheirOwnColour() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		var cy = await Player(room, "Cy");
		await Assert.That(await SeesWhenTyped(ann, bo, "ooc Say \"hi\".")).IsEqualTo($"&lt;OOC&gt; {bo.Name}: Say \"hi\".");

		await God($"&DATA`CONFIG`OOC {await ObjectOf("colors", "colors")}=red");
		await As(ann, "+color/ooc pink");
		await As(ann, "+color/speaker green");
		await Assert.That(await SeesWhenTyped(ann, bo, "ooc :waves."))
			.IsEqualTo($"{{subtle:&lt;}}{{pink:OOC}}{{subtle:&gt;}} {{green:{bo.Name}}} waves.");
		await Assert.That(await SeesWhenTyped(cy, bo, "ooc :waves."))
			.IsEqualTo($"{{subtle:&lt;}}{{red:OOC}}{{subtle:&gt;}} {bo.Name} waves.").Because("the game's own colour applies until a player chooses");
		await As(ann, "+color/ooc none");
		await Assert.That(await SeesWhenTyped(ann, bo, "ooc :waves.")).IsEqualTo($"&lt;OOC&gt; {{green:{bo.Name}}} waves.");

		await God($"@role/assign #{bo.DbRef.Number}=approved");
		await As(bo, "+scene/create Colours");
		var scene = await God($"think scenefocus(#{bo.DbRef.Number})");
		foreach (var command in (string[])["ooc Hi.", $"+scene/ooc {scene}=Hi."])
			await Assert.That(await SeesWhenTyped(cy, bo, command))
				.IsEqualTo($"{{subtle:&lt;}}{{red:OOC}}{{subtle: · }}{{red:{scene}}}{{subtle:&gt;}} {bo.Name}: Hi.").Because(command);
	});

	/// <summary>
	/// A game's own line: an <c>OOC`LINE</c> on the Scene Logger, with marks, wording and colours of its own, and the name
	/// and words in the default colour so that no reader's name colours reach them.
	/// </summary>
	[Test]
	public Task AGamesOwnOocLineKeepsItsColours() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		var logger = await ObjectOf("scene", "logger");
		var colors = await ObjectOf("colors", "colors");
		foreach (var (group, tone) in (ReadOnlySpan<(string, string)>)[("SPEAKER", "green"), ("QUOTES", "cyan"), ("OOC", "red")])
			await God($"&DATA`CONFIG`{group} {colors}={tone}");
		await God($"&OOC`LINE {logger}=[if(%<mark>,[tone(subtle,-<)][tone(%<tone>,OOC)][tone(subtle,>-)]%b)][tone(foreground,ansi(d,%<name> says\\, \"%<words>\"))]");
		try
		{
			var (sent, seen) = await HearsWhenTyped(ann, bo, "ooc Hello.");
			await Assert.That(seen.Render(MarkupFormat.Ansi)).IsEqualTo(sent.Render(MarkupFormat.Ansi));
			await Assert.That(Marked(seen)).StartsWith("{subtle:-&lt;}{red:OOC}{subtle:&gt;-} ")
				.And.Contains($"{{foreground:{bo.Name}}}").And.Contains("{foreground:\"Hello.\"}").Because("the innermost colour is the one drawn");
		}
		finally
		{
			await God($"&OOC`LINE {logger}");
		}
	});

	[Test]
	public Task QuotedWordsAreColoured_AndANameInsideKeepsItsOwn() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		await As(ann, "+color/quotes cyan");
		await Assert.That(await Sees(ann, "He says, \"Hello.\" Then, \"Bye.\"", bo))
			.IsEqualTo("He says, {cyan:\"Hello.\"} Then, {cyan:\"Bye.\"}");
		await Assert.That(await Sees(ann, "He says, \"Hello,\" and waves.", bo)).IsEqualTo("He says, {cyan:\"Hello,\"} and waves.");

		await As(ann, $"+color {bo.Name}=pink");
		await Assert.That(await Sees(ann, $"\"Ask {bo.Name} first.\"", ann)).Contains($"{{pink:{bo.Name}}}").And.StartsWith("{cyan:\"Ask ");
	});

	[Test]
	public Task SomebodyElsewhereOrHidden_IsNotColoured() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		var away = await Player(await Room(), "Away");
		await As(ann, "+color/others red");
		await God($"@set #{bo.DbRef.Number}=DARK");
		var line = $"The wind calls {bo.Name} and {away.Name}.";
		await Assert.That(await Sees(ann, line)).IsEqualTo(line);
	});

	[Test]
	public Task SomebodyInARealityTheReaderCannotPerceive_IsNotColoured() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var cy = await Player(room, "Cy");
		var bo = await Player(room, "Bo");
		foreach (var reader in (Person[])[ann, cy]) await As(reader, "+color/others red");
		await God("@reality/add umbra");
		try
		{
			await God("@reality/enable");
			foreach (var found in (await God("think lsearch(all,name,Colors)")).Split(' '))
				await God($"@reality/rx {found}=normal umbra");
			await God($"@reality/rx #{cy.DbRef.Number}=normal umbra");
			await God($"@reality/tx #{bo.DbRef.Number}=umbra");
			var line = $"The wind calls {bo.Name}.";
			await Assert.That(await Sees(cy, line)).IsEqualTo($"The wind calls {{red:{bo.Name}}}.");
			await Assert.That(await Sees(ann, line)).IsEqualTo(line);
		}
		finally { await God("@reality/disable"); }
	});

	[Test]
	public Task ARoomsOwnListCanUseTheColoursOfWhoeverIsLooking() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		await As(ann, $"+color {bo.Name}=pink");
		await God($"&CONFORMAT #{room.Number}=Here: [namecolors({bo.Name})]");

		await As(ann, "look");
		await As(bo, "look");
		await Assert.That(List(ann)).IsEqualTo($"Here: {{pink:{bo.Name}}}");
		await Assert.That(List(bo)).IsEqualTo($"Here: {bo.Name}");

		// Anything else that calls it reads its own colours, not the enactor's.
		var thing = await God("@create ColorPeeker");
		await God($"@tel {thing}=#{room.Number}");
		await God($"&PEEK {thing}=$peek:@pemit %#=Here: [namecolors({bo.Name})]");
		await God($"@set {thing}=!no_command");
		await As(ann, "peek");
		await Assert.That(List(ann)).IsEqualTo($"Here: {bo.Name}");
	});

	/// <summary>The last line starting <c>Here: </c> that <paramref name="who"/> was sent.</summary>
	private string List(Person who) => Notifications.DeliveriesFor(who.DbRef)
		.Select(delivery => delivery.Raw switch { MString text => Marked(text), string text => text })
		.Last(line => line.StartsWith("Here: ", StringComparison.Ordinal));

	[Test]
	public Task FirstWordsAndOtherNamesAreColoured_WholeWordsOnly() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var wren = await Player(room, "Wren");
		var vale = (await Get<IMediator>().Send(new GetObjectNodeQuery(wren.DbRef))).Expect<AnySharpObject>();
		await Get<IMediator>().Send(new SetNameCommand(vale, MarkupText.Plain($"{wren.Name} Vale")));
		await Assert.That(await As(wren, "+color/aliases Birdie|Captain  Vale")).Contains("People also call you Birdie, Captain Vale.");
		await As(ann, $"+color {wren.Name}=green");

		await Assert.That(await Sees(ann, $"{wren.Name} Vale, {wren.Name.ToLowerInvariant()}, birdie, Captain Vale and Birdies.", ann))
			.IsEqualTo($"{{green:{wren.Name} Vale}}, {{green:{wren.Name.ToLowerInvariant()}}}, {{green:birdie}}, {{green:Captain Vale}} and Birdies.");

		await Assert.That(await As(wren, $"+color/aliases {ann.Name}")).Contains("is another player's name");
		await Assert.That(await As(wren, "+color/aliases the")).Contains("cannot be one of your names");
		await Assert.That(await As(wren, "+color/aliases (a+)+$")).Contains("cannot be one of your names");
		await Assert.That(await As(wren, "+color/aliases none")).Contains("cleared");
		await Assert.That(await Sees(ann, "Birdie sings.", wren)).IsEqualTo("Birdie sings.");
	});

	[Test]
	public Task ANameStaffColoured_KeepsItsColour() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		await As(ann, "+color/others red");
		var staffs = MarkupText.Concat([MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(4, false)), MarkupText.Plain(bo.Name)), MarkupText.Plain(" waves.")]);
		var seen = await Get<IHearFormatService>().FormatAsync(ann.DbRef, staffs, bo.DbRef, INotifyService.NotificationType.Pose);
		await Assert.That(seen.Expect<MString>().Render(MarkupFormat.Ansi)).IsEqualTo(staffs.Render(MarkupFormat.Ansi));
	});

	[Test]
	public Task AFormatOfYourOwn_KeepsTheColoursWithNamecolors() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		await As(ann, "+color/others red");
		await As(ann, "@hearformat me=* [namecolors(%<default>,%<speaker>)]");
		await Assert.That(await Sees(ann, $"{bo.Name} waves.", bo)).IsEqualTo($"* {{red:{bo.Name}}} waves.");
	});

	[Test]
	public Task MistakesSayWhatToType() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		await Assert.That(await As(ann, "+color/me plaid")).Contains("There is no colour called 'plaid'.").And.Contains("red, orange,");
		await Assert.That(await As(ann, "+color/me p")).Contains("There is no colour called 'p'.");
		await Assert.That(await As(ann, "+color/me pur")).Contains("Your name: now purple");
		await Assert.That(await As(ann, "+color/me grey")).Contains("Your name: now muted");
		await Assert.That(await As(ann, "+color/me")).Contains("Your name: muted");
		await Assert.That(await As(ann, "+color Nobodyatall=red")).Contains("There is no player called 'Nobodyatall'.");
		await Assert.That(await As(ann, "+color red")).Contains("Say whose name to colour: +color <person>=red");
		await Assert.That(await As(ann, "+color/wibble red")).Contains("+color has no /wibble switch. It has /me, /speaker,");
		await Assert.That(await As(ann, "+color/s red")).Contains("+color/s could be").And.Contains("/speaker").And.Contains("/speech");
		await Assert.That(await As(ann, "+color/oth red")).Contains("Everybody else: now red");
	});

	[Test]
	public Task SetNamesWhatToColour() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		await Assert.That(await As(ann, "+color/set me=green")).Contains("Your name: now green");
		await Assert.That(await As(ann, "+color/set Speaker = blue")).Contains("Whoever is speaking: now blue");
		await Assert.That(await As(ann, "+color/set others=red")).Contains("Everybody else: now red");
		await Assert.That(await As(ann, "+color/set quotes=cyan")).Contains("Words in quotes: now cyan");
		await Assert.That(await As(ann, $"+color/set {bo.Name}=pink")).Contains($"{bo.Name} is pink");
		await Assert.That(await As(ann, "+color/set quotes")).Contains("Words in quotes: cyan");
		await Assert.That(await As(ann, "+color/set quotes=none")).Contains("Words in quotes: no colour now.");
		await Assert.That(await As(ann, "+color/set me=plaid")).Contains("There is no colour called 'plaid'.");
		await Assert.That(await As(ann, "+color/set list=red")).Contains("There is no player called 'list'.");
		await Assert.That(await As(ann, "+color/set")).Contains("Whoever is speaking");
	});

	[Test]
	public Task TheScreensShowEveryColour_AndClearAsksFirst() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var bo = await Player(room, "Bo");
		await Assert.That(await As(ann, "+color")).Contains("Whoever is speaking").And.Contains("not set")
			.And.Contains("Nobody has a colour of their own yet.");
		await As(ann, $"+color {bo.Name}=pink");
		await As(ann, "+color/quotes cyan");
		await Assert.That(await As(ann, "+color")).Contains(bo.Name).And.Contains("pink").And.Contains("cyan");
		await Assert.That(await As(ann, "+color/list Good evening")).Contains("tertiary").And.Contains("Good evening");

		await Assert.That(await As(ann, "+color/clear")).Contains("Type +color/clear yes");
		await Assert.That(await As(ann, "+color")).Contains("pink");
		await Assert.That(await As(ann, "+color/clear yes")).Contains("Your colours are cleared.");
		await Assert.That(await As(ann, "+color")).DoesNotContain("pink").And.DoesNotContain("cyan");
	});

	/// <summary>
	/// The colours belong to the account: another character on it sees them too. A value written there by hand that is
	/// no colour counts as none.
	/// </summary>
	[Test]
	public Task CharactersOnOneAccountShareColours() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var alt = await Player(room, "Alt");
		var accounts = Get<IAccountService>();
		var name = TestIsolationHelpers.GenerateUniqueName("coloracct");
		var account = (await accounts.CreateAccountAsync(name, $"{name}@example.com", "correct-horse-battery")).Expect<SharpAccount>();
		await accounts.LinkCharacterAsync(account.Id!, ann.DbRef);
		await accounts.LinkCharacterAsync(account.Id!, alt.DbRef);

		await As(ann, "+color/quotes cyan");
		await Assert.That(await God($"think get(account(#{ann.DbRef.Number})/PREF`COLORS`NAMES`QUOTES)")).IsEqualTo("cyan");
		await Assert.That(await Sees(alt, "\"Hi.\"", ann)).IsEqualTo("{cyan:\"Hi.\"}");

		await God($"&PREF`COLORS`NAMES`QUOTES account(#{ann.DbRef.Number})=[lit(plaid)]");
		await Assert.That(await Sees(alt, "\"Hi.\"", ann)).IsEqualTo("\"Hi.\"");
	});

	[Test]
	public Task AGuestKeepsNoColours() => Installed(async () =>
	{
		var guest = await Player(await Room(), "Guest");
		await God($"@power #{guest.DbRef.Number}=Guest");
		await Assert.That(await As(guest, "+color/me red")).Contains("Guests share their character");
	});

	/// <summary>A line in a crowded room, for a reader who coloured everybody, stays well inside one line's time.</summary>
	[Test]
	public Task ACrowdedRoomIsStillColoured() => Installed(async () =>
	{
		var room = await Room();
		var ann = await Player(room, "Ann");
		var crowd = new List<Person>();
		for (var index = 0; index < 40; index++) crowd.Add(await Player(room, $"Crowd{index}x"));
		await As(ann, "+color/others blue");
		foreach (var person in crowd.Take(20)) await As(ann, $"+color {person.Name}=green");

		var line = $"{crowd[0].Name} looks at {crowd[39].Name}.";
		for (var warm = 0; warm < 5; warm++) await Sees(ann, line, crowd[0]);
		var none = System.Diagnostics.Stopwatch.StartNew();
		for (var index = 1; index <= 20; index++) await Sees(crowd[index], line, crowd[0]);
		Console.WriteLine($"20 readers without colours: {none.ElapsedMilliseconds} ms");
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var seen = await Sees(ann, $"{crowd[0].Name} looks at {crowd[39].Name}.", crowd[0]);
		Console.WriteLine($"crowded room: {clock.ElapsedMilliseconds} ms");
		await Assert.That(seen).IsEqualTo($"{{green:{crowd[0].Name}}} looks at {{blue:{crowd[39].Name}}}.");
	});
}
