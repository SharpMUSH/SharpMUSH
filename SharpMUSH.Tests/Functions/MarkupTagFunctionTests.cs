using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.NATS;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// <c>tagwrap()</c> and <c>cmdlink()</c> put markup on a string for the renderer to write per client.
/// Written into the text instead, a tag is escaped like any other &lt; and every client shows it
/// literally — which is how <c>+help</c> came to print <c>&lt;a xch_cmd=…&gt;</c> at an MXP client.
/// </summary>
public class MarkupTagFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;
	private IMUSHCodeParser CommandParser => WebAppFactoryArg.CommandParser;
	private Mediator.IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<Mediator.IMediator>();

	private async Task<MString> Eval(string code) =>
		await FunctionParser.EvaluateAsync(MarkupText.Plain(code));

	/// <summary>
	/// The output of <paramref name="who"/>'s own <c>think</c>, in the form it was sent in.
	/// </summary>
	/// <remarks>
	/// Chosen by sender and recipient, never by position (#1247). Test players share a room, so
	/// another test's player leaving broadcasts "<c>X has left.</c>" into the same bucket while the
	/// command runs, and under load that broadcast can arrive after the think's own output. The
	/// last message to reach the mortal is therefore not necessarily the think's.
	/// <para>
	/// <c>think</c> notifies its own executor, so the one notification this test is entitled to read
	/// is the one the mortal sent to itself. Only
	/// <see cref="TestHelpers.NotificationRecorder.DeliveriesFor"/> can answer that — the raw index
	/// carries no sender — and the two indexes are not positionally aligned, because a localized
	/// notification is recorded as a delivery and not as a raw message. So the sender decides which
	/// messages are ours and the raw form is matched back to them by its text.
	/// </para>
	/// </remarks>
	private async Task<MString> ThinkAs(TestIsolationHelpers.TestPlayer who, string code)
	{
		var window = OpenWindow(who);
		await CommandParser.CommandParse(who.Handle, ConnectionService, MarkupText.Plain($"think {code}"));
		return OwnOutput(who, window);
	}

	/// <summary>Where <paramref name="who"/>'s two notification indexes stand before a command runs.</summary>
	private (int Raw, int Delivered) OpenWindow(TestIsolationHelpers.TestPlayer who)
		=> (WebAppFactoryArg.Notifications.RawCountFor(who.DbRef),
			WebAppFactoryArg.Notifications.DeliveryCountFor(who.DbRef));

	/// <summary>
	/// The one message <paramref name="who"/> sent to itself since <paramref name="window"/>, read
	/// back in the form it was sent in. Anything another object put in the bucket is skipped.
	/// </summary>
	private MString OwnOutput(TestIsolationHelpers.TestPlayer who, (int Raw, int Delivered) window)
	{
		var fromSelf = WebAppFactoryArg.Notifications.DeliveriesFor(who.DbRef).Skip(window.Delivered)
			.Where(delivery => delivery.Sender == who.DbRef)
			.Select(delivery => delivery.Message)
			.ToHashSet(StringComparer.Ordinal);

		return WebAppFactoryArg.Notifications.RawFor(who.DbRef).Skip(window.Raw)
			.Select(message => message switch
			{
				MString markup => markup,
				string text => MarkupText.Plain(text),
			})
			.Single(message => fromSelf.Contains(message.ToPlainText()));
	}

	/// <summary>
	/// A marker unique to one test, so the content a test matches on can only be its own output
	/// (#1247). "Click" and "Hi" are the kind of text another test can plausibly also produce.
	/// </summary>
	private static string Marker() => $"Mk{Guid.NewGuid():N}"[..10];

	private Task<TestIsolationHelpers.TestPlayer> MortalAsync(string name) =>
		TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator, ConnectionService, name);

	[Test]
	public async Task Tagwrap_IsMarkupOnTheString_NotTextInIt()
	{
		var wrapped = await Eval("tagwrap(b,text)");

		await Assert.That(wrapped.ToPlainText()).IsEqualTo("text")
			.Because("a client that renders no tags reads the string alone");
		await Assert.That(wrapped.Render(MarkupFormat.Pueblo)).IsEqualTo("<b>text</b>")
			.Because("a Pueblo client receives the tag as a tag, not as escaped &lt;b&gt;");
		await Assert.That((await Eval("strlen(tagwrap(b,text))")).ToPlainText()).IsEqualTo("4")
			.Because("PennMUSH's ansi_strlen skips the tag, so strlen() counts only the string");
	}

	[Test]
	public async Task Tagwrap_AroundSeveralColours_IsOneElement()
	{
		var rendered = (await Eval("tagwrap(pre,[ansi(r,red)][ansi(b,blue)])")).Render(MarkupFormat.Pueblo);

		await Assert.That(rendered.Split("<pre>").Length - 1).IsEqualTo(1)
			.Because("a tag over text with several colour runs opens once, not once per run");
		await Assert.That(rendered.Split("</pre>").Length - 1).IsEqualTo(1);
		var open = rendered.IndexOf("<pre>", StringComparison.Ordinal);
		var red = rendered.IndexOf("red", StringComparison.Ordinal);
		var blue = rendered.IndexOf("blue", StringComparison.Ordinal);
		var close = rendered.IndexOf("</pre>", StringComparison.Ordinal);
		await Assert.That(open).IsGreaterThanOrEqualTo(0);
		await Assert.That(red).IsGreaterThan(open);
		await Assert.That(blue).IsGreaterThan(red);
		await Assert.That(close).IsGreaterThan(blue);
	}

	[Test]
	[Arguments("tagwrap(img src=x onerror=alert%(1%),x)")]
	[Arguments("tagwrap(b>,x)")]
	[Arguments("tagwrap(,x)")]
	public async Task Tagwrap_RefusesANameThatIsNotATagName(string code)
	{
		await Assert.That((await Eval(code)).ToPlainText()).IsEqualTo(ErrorMessages.Returns.InvalidTagName)
			.Because("a name carrying a space or > would smuggle attributes into the tag, even for a wizard");
	}

	[Test]
	public async Task Tagwrap_ForAMortal_RefusesATagOffPennMUSHsList()
	{
		var mortal = await MortalAsync("TagScriptMortal");

		var said = await ThinkAs(mortal, "tagwrap(script,alert(1))");

		await Assert.That(said.ToPlainText()).IsEqualTo("#-1 PERMISSION DENIED: TAG NOT ALLOWED");
	}

	/// <summary>
	/// <c>MARK</c> stands in for a per-run marker in both the code and the expected HTML, so the
	/// wrapped text is unique to this test and the helper's content match can only find its own
	/// output (#1247). The attribute values are the subject of these cases and stay literal.
	/// </summary>
	[Test]
	// PennMUSH's ok_tag_attribute: XCH_CMD and SEND belong to Send_OOB.
	[Arguments("tagwrap(a,xch_cmd=\"@destroy me\",MARK)", "<a>MARK</a>")]
	[Arguments("tagwrap(a,send=\"@destroy me\",MARK)", "<a>MARK</a>")]
	// The portal renders this in a browser: no script-bearing scheme, handler or style.
	[Arguments("tagwrap(a,href=\"javascript:alert%(1%)\",MARK)", "<a>MARK</a>")]
	[Arguments("tagwrap(a,href=\"java\tscript:alert%(1%)\",MARK)", "<a>MARK</a>")]
	[Arguments("tagwrap(a,href=\"https://example.test/\" onclick=\"alert%(1%)\",MARK)", "<a>MARK</a>")]
	[Arguments("tagwrap(span,style=\"position:fixed\",MARK)", "<span>MARK</span>")]
	// A value is written back quoted and encoded, so it cannot close the tag.
	[Arguments("tagwrap(font,color=red\"><b,MARK)", "<font color=\"red&quot;&gt;&lt;b\">MARK</font>")]
	[Arguments("tagwrap(font,color=\"red\",MARK)", "<font color=\"red\">MARK</font>")]
	[Arguments("tagwrap(a,href='https://example.test/' title=\"Go\",MARK)", "<a href=\"https://example.test/\" title=\"Go\">MARK</a>")]
	public async Task Tagwrap_ForAMortal_KeepsOnlyParametersABrowserCannotRun(string code, string html)
	{
		var marker = Marker();
		var mortal = await MortalAsync("TagParamMortal");

		var said = await ThinkAs(mortal, code.Replace("MARK", marker, StringComparison.Ordinal));

		await Assert.That(said.Render(MarkupFormat.Html))
			.IsEqualTo(html.Replace("MARK", marker, StringComparison.Ordinal));
	}

	/// <summary>
	/// The race #1247 is about, made deterministic: a foreign broadcast lands in the mortal's bucket
	/// <em>after</em> its own think output, and the helper still answers the think output.
	/// </summary>
	/// <remarks>
	/// A race cannot be written as a test that fails first, so this drives the losing interleaving
	/// directly. The injected notification is what another test's player leaving the shared room
	/// really sends — the leaver's name and "has left.", from the leaver — and against the old
	/// <c>.Last()</c> helper it is exactly the value that came back and failed the assertion.
	/// </remarks>
	[Test]
	public async Task ThinkAs_IgnoresAForeignBroadcastThatLandsAfterTheThink()
	{
		var marker = Marker();
		var mortal = await MortalAsync("TagOwnOutputMortal");
		var intruder = await MortalAsync("TagIntruderMortal");
		var intruderObject = (await Mediator.Send(new GetObjectNodeQuery(intruder.DbRef))).Expect<AnySharpObject>();

		var window = OpenWindow(mortal);
		await CommandParser.CommandParse(mortal.Handle, ConnectionService,
			MarkupText.Plain($"think tagwrap(b,{marker})"));
		await WebAppFactoryArg.Services.GetRequiredService<INotifyService>().Notify(
			mortal.DbRef,
			MarkupText.Plain($"{intruderObject.Object().Name} has left."),
			intruderObject);

		await Assert.That(WebAppFactoryArg.Notifications.RawFor(mortal.DbRef).Skip(window.Raw).Count())
			.IsGreaterThan(1)
			.Because("the foreign broadcast has to really be inside the window, or this proves nothing");

		await Assert.That(OwnOutput(mortal, window).Render(MarkupFormat.Html)).IsEqualTo($"<b>{marker}</b>")
			.Because("the think output is the mortal's own notification; the broadcast is the intruder's, "
							 + "and it is the last thing in the bucket");
	}

	[Test]
	public async Task Tagwrap_ForAWizard_KeepsTheParametersAsWritten()
	{
		var wrapped = await Eval("tagwrap(a,xch_cmd=\"+help scene\",Read it)");

		await Assert.That(wrapped.Render(MarkupFormat.Pueblo)).IsEqualTo("<a xch_cmd=\"+help scene\">Read it</a>");
	}

	[Test]
	public async Task Cmdlink_IsWrittenInEachClientsOwnDialect()
	{
		var link = await Eval("cmdlink(Read it,+help scene)");

		await Assert.That(link.Render(MarkupFormat.Pueblo)).IsEqualTo("<A XCH_CMD=\"+help scene\" XCH_HINT=\"+help scene\"><SEND HREF=\"+help scene\" HINT=\"+help scene\">Read it</SEND></A>");
		await Assert.That(link.Render(MarkupFormat.Mxp)).IsEqualTo("<SEND HREF=\"+help scene\" HINT=\"+help scene\">Read it</SEND>");
		await Assert.That(link.Render(MarkupFormat.Html)).Contains("xch_cmd=\"+help scene\"")
			.Because("the portal's terminal runs an anchor carrying xch_cmd");
		await Assert.That(link.ToPlainText()).IsEqualTo("Read it");
		await Assert.That((await Eval("strlen(cmdlink(Read it,+help scene))")).ToPlainText()).IsEqualTo("7");
	}

	/// <summary>
	/// The whole string is the link, so a column is padded outside it (#2873): ljust() lays its fill after the
	/// link, unlinked, and the next column still starts in the same place.
	/// </summary>
	[Test]
	public async Task Cmdlink_PaddedOutsideTheLink_LinksOnlyTheLabel()
	{
		var padded = await Eval("[ljust(cmdlink(Look,look),20)]|Next field");

		await Assert.That(padded.ToPlainText()).IsEqualTo("Look                |Next field");
		await Assert.That(padded.Render(MarkupFormat.Pueblo))
			.IsEqualTo("<A XCH_CMD=\"look\" XCH_HINT=\"look\"><SEND HREF=\"look\" HINT=\"look\">Look</SEND></A>                |Next field");
	}

	[Test]
	public async Task Cmdlink_EncodesTheCommandAndTheHint()
	{
		var link = await Eval("cmdlink(Say it,say \"hi\" & bye,A \"quoted\" hint)");

		await Assert.That(link.Render(MarkupFormat.Pueblo))
			.IsEqualTo("<A XCH_CMD=\"say &quot;hi&quot; &amp; bye\" XCH_HINT=\"A &quot;quoted&quot; hint\"><SEND HREF=\"say &quot;hi&quot; &amp; bye\" HINT=\"A &quot;quoted&quot; hint\">Say it</SEND></A>");
	}

	[Test]
	public async Task Cmdmenu_CarriesEveryChoiceWithItsLabel()
	{
		var menu = await Eval("cmdmenu(Wren,look Wren,Look,+finger Wren,Finger,  ,Nothing,inventory)");

		var html = menu.Render(MarkupFormat.Html);
		await Assert.That(html).Contains("ms-menu");
		await Assert.That(html).Contains(
			"[{&quot;label&quot;:&quot;Look&quot;,&quot;command&quot;:&quot;look Wren&quot;},"
			+ "{&quot;label&quot;:&quot;Finger&quot;,&quot;command&quot;:&quot;\\u002Bfinger Wren&quot;},"
			+ "{&quot;label&quot;:&quot;inventory&quot;,&quot;command&quot;:&quot;inventory&quot;}]")
			.Because("an empty command is left out, and a command with no label is shown as itself");
		await Assert.That(html).DoesNotContain("title=").Because("no hint was given");
		await Assert.That(menu.ToPlainText()).IsEqualTo("Wren");
	}

	[Test]
	public async Task Lcmdmenu_TakesListsAndAHint()
	{
		var menu = await Eval("lcmdmenu(Wren,look Wren|+finger Wren|  |inventory,Look|Finger,Wren of the Marsh)");

		var html = menu.Render(MarkupFormat.Html);
		await Assert.That(html).Contains(
			"[{&quot;label&quot;:&quot;Look&quot;,&quot;command&quot;:&quot;look Wren&quot;},"
			+ "{&quot;label&quot;:&quot;Finger&quot;,&quot;command&quot;:&quot;\\u002Bfinger Wren&quot;},"
			+ "{&quot;label&quot;:&quot;inventory&quot;,&quot;command&quot;:&quot;inventory&quot;}]");

		await Assert.That(menu.Render(MarkupFormat.Html)).Contains("title=\"Wren of the Marsh\"");
	}

	[Test]
	public async Task Cmdmenu_WithNoCommand_IsTheText()
	{
		var menu = await Eval("cmdmenu(Wren,)");

		await Assert.That(menu.Render(MarkupFormat.Html)).IsEqualTo("Wren");
	}

	[Test]
	public async Task Cmdmenu_RefusesAControlCharacterAndTooManyChoices()
	{
		await Assert.That((await Eval("cmdmenu(Click,look,Look,look%r@destroy me,Oops)")).ToPlainText())
			.IsEqualTo(ErrorMessages.Returns.InvalidArgument);
		await Assert.That((await Eval("cmdmenu(Click,look%r)")).ToPlainText())
			.IsEqualTo(ErrorMessages.Returns.InvalidArgument);
		await Assert.That((await Eval("lcmdmenu(Click,look|look%r@destroy me)")).ToPlainText())
			.IsEqualTo(ErrorMessages.Returns.InvalidArgument);
		await Assert.That((await Eval("lcmdmenu(Click,[iter(lnum(21),look,%b,|)])")).ToPlainText())
			.IsEqualTo(ErrorMessages.Returns.TooManyChoices);
		await Assert.That((await Eval($"cmdmenu(Click,{string.Join(",", Enumerable.Repeat("look,Look", 21))})")).ToPlainText())
			.IsEqualTo(ErrorMessages.Returns.TooManyChoices);
	}

	[Test]
	public async Task Cmdmenu_ForAMortal_IsAllowed()
	{
		var mortal = await MortalAsync("CmdmenuMortal");
		var marker = Marker();

		var said = await ThinkAs(mortal, $"cmdmenu({marker},look,Look,inventory,Inventory)");

		await Assert.That(said.Render(MarkupFormat.Html)).Contains("ms-menu");
		await Assert.That(said.ToPlainText()).IsEqualTo(marker);
	}

	[Test]
	public async Task Cmdlink_RefusesALineBreakInTheCommand()
	{
		await Assert.That((await Eval("cmdlink(Click,look%r@destroy me)")).ToPlainText())
			.IsEqualTo(ErrorMessages.Returns.InvalidArgument)
			.Because("the client would send the text after the break as a second command");
	}

	[Test]
	public async Task Cmdlink_ForAMortal_IsAllowed()
	{
		var mortal = await MortalAsync("CmdlinkMortal");
		var marker = Marker();

		var said = await ThinkAs(mortal, $"cmdlink({marker},look)");

		await Assert.That(said.Render(MarkupFormat.Mxp)).Contains("<SEND HREF=\"look\"")
			.Because("cmdlink() needs no power, unlike tagwrap()'s SEND and XCH_CMD parameters");
		await Assert.That(said.ToPlainText()).IsEqualTo(marker)
			.Because("the label is unique to this run, so the helper cannot have matched another test's output");
	}

	/// <summary>
	/// <c>cmdlink()</c> declares no grants, so <c>@function/restrict</c> can close it: here on a clone, which is
	/// restricted apart from <c>cmdlink()</c> itself, first to a role and then open again.
	/// </summary>
	[Test]
	public async Task Cmdlink_Restricted_ClosesIt()
	{
		var clone = $"cl{Guid.NewGuid():N}"[..14];
		var role = $"r{Guid.NewGuid():N}"[..13];
		var mortal = await MortalAsync("CmdlinkOpenMortal");
		var member = await MortalAsync("CmdlinkRoleMortal");
		await God($"@function/clone {clone}=cmdlink");
		await God($"@role/create {role}=Staff");
		await God($"@role/assign {member.DbRef}={role}");
		try
		{
			// The Functions power manages @functions, not a built-in's own restriction.
			await God($"@power {mortal.DbRef}=Functions");
			await CommandParser.CommandParse(mortal.Handle, ConnectionService, MarkupText.Plain($"@function/restrict {clone}=role^{role}"));
			await God($"@power {mortal.DbRef}=!Functions");
			var marker = Marker();
			await Assert.That((await ThinkAs(mortal, $"{clone}({marker},look)")).Render(MarkupFormat.Mxp)).Contains("<SEND HREF=\"look\"");

			await God($"@function/restrict {clone}=role^{role}");
			await Assert.That((await ThinkAs(mortal, $"{clone}(Click,look)")).ToPlainText())
				.IsEqualTo($"#-1 PERMISSION DENIED: NEEDS ROLE^{role.ToUpperInvariant()}");
			marker = Marker();
			await Assert.That((await ThinkAs(member, $"{clone}({marker},look)")).Render(MarkupFormat.Mxp)).Contains("<SEND HREF=\"look\"");

			marker = Marker();
			await Assert.That((await ThinkAs(mortal, $"cmdlink({marker},look)")).Render(MarkupFormat.Mxp)).Contains("<SEND HREF=\"look\"")
				.Because("the clone's restriction is its own");

			await God($"@function/restrict {clone}=");
			marker = Marker();
			await Assert.That((await ThinkAs(mortal, $"{clone}({marker},look)")).Render(MarkupFormat.Mxp)).Contains("<SEND HREF=\"look\"");
		}
		finally
		{
			await God($"@function/delete {clone}");
			await God($"@role/delete {role}");
		}
	}

	/// <summary>A <c>!</c> word clears one of a built-in's own restrictions, as <c>apply_restrictions</c> does: <c>html()</c> is wizard-only.</summary>
	[Test]
	public async Task Restrict_NotWizard_OpensAWizardOnlyBuiltin()
	{
		var clone = $"ht{Guid.NewGuid():N}"[..14];
		var mortal = await MortalAsync("HtmlOpenMortal");
		await God($"@function/clone {clone}=html");
		try
		{
			await Assert.That((await ThinkAs(mortal, $"{clone}(b)")).ToPlainText()).IsEqualTo(ErrorMessages.Returns.PermissionDenied);

			await God($"@function/restrict {clone}=!wizard");

			await Assert.That((await ThinkAs(mortal, $"{clone}(b)")).ToPlainText()).IsEqualTo(ErrorMessages.Returns.UseTagwrapInstead);
		}
		finally
		{
			await God($"@function/delete {clone}");
		}
	}

	private Task God(string command) => CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain(command)).AsTask();

	// ── The shared vocabulary from softcode ──────────────────────────────────────

	/// <summary>
	/// One object, written for each client the way that client has it. A terminal is sent nothing at
	/// all, and nothing is left in the plain text for a listen pattern to match either.
	/// </summary>
	[Test]
	public async Task Sound_IsWrittenForEachClientInItsOwnWay()
	{
		var result = await Eval("sound(door.wav,80)");

		await Assert.That(result.Render(MarkupFormat.Mxp)).IsEqualTo("<SOUND door.wav V=80>");
		await Assert.That(result.Render(MarkupFormat.Pueblo))
			.IsEqualTo("<img xch_sound=\"play\" href=\"door.wav\" xch_volume=\"80\">");
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEmpty();
		await Assert.That(result.ToPlainText()).IsEmpty();
	}

	[Test]
	public async Task Music_PlaysOnItsOwnChannel()
	{
		var result = await Eval("music(theme.mid,,-1)");

		await Assert.That(result.Render(MarkupFormat.Mxp)).IsEqualTo("<MUSIC theme.mid L=-1>");
		await Assert.That(result.Render(MarkupFormat.Pueblo)).Contains("xch_sound=\"loop\"");
	}

	[Test]
	public async Task StopSound_SilencesTheChannelAskedFor()
	{
		await Assert.That((await Eval("stopsound(music)")).Render(MarkupFormat.Mxp)).IsEqualTo("<MUSIC Off>");
		await Assert.That((await Eval("stopsound()")).Render(MarkupFormat.Mxp)).IsEqualTo("<SOUND Off><MUSIC Off>");
		await Assert.That((await Eval("stopsound(sideways)")).ToPlainText()).IsEqualTo(ErrorMessages.Returns.InvalidArgument);
	}

	/// <summary>A picture stands in its description for a client that shows none, which is the point of writing one.</summary>
	[Test]
	public async Task Image_LeavesItsDescriptionForAClientWithNoPictures()
	{
		var result = await Eval("image(map.png,A map of the city,200)");

		await Assert.That(result.Render(MarkupFormat.Mxp)).IsEqualTo("<IMAGE map.png W=200>");
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo("A map of the city");
		await Assert.That(result.ToPlainText()).IsEqualTo("A map of the city");
	}

	/// <summary>A picture can sit at either side; every dialect that places pictures is told which.</summary>
	[Test]
	public async Task Image_TakesTheSideItSitsOn()
	{
		var result = await Eval("image(map.png,A map,160,,RIGHT)");

		await Assert.That(result.Render(MarkupFormat.Mxp)).IsEqualTo("<IMAGE map.png W=160 ALIGN=RIGHT>");
		await Assert.That(result.Render(MarkupFormat.Pueblo)).Contains("align=\"right\"");
		await Assert.That(result.Render(MarkupFormat.Html)).Contains("data-align=\"right\"");
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo("A map");
		await Assert.That((await Eval("image(map.png,A map,,,center)")).ToPlainText()).IsEqualTo(ErrorMessages.Returns.InvalidArgument);
	}

	[Test]
	public async Task Image_WithNoDescriptionLeavesItsAddress()
		=> await Assert.That((await Eval("image(map.png)")).Render(MarkupFormat.Ansi)).IsEqualTo("map.png");

	/// <summary>A picture inside a command link is a picture that runs a command, in every dialect.</summary>
	[Test]
	public async Task Image_InsideCmdlink_IsALink()
	{
		var result = await Eval("cmdlink(image(map.png,A map),look map)");

		await Assert.That(result.Render(MarkupFormat.Pueblo))
			.IsEqualTo("<A XCH_CMD=\"look map\" XCH_HINT=\"look map\"><SEND HREF=\"look map\" HINT=\"look map\"><img src=\"map.png\" alt=\"A map\"></SEND></A>");
	}

	[Test]
	public async Task Pane_KeepsItsTextForAClientWithNoPanes()
	{
		var result = await Eval("pane(North: the gate,map,The Map)");

		await Assert.That(result.Render(MarkupFormat.Mxp))
			.IsEqualTo("<FRAME map TITLE=\"The Map\"><DEST map>North: the gate</DEST>");
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo("North: the gate");
	}

	/// <summary>
	/// Softcode that draws its own columns can say so, the way align() and table() already do for
	/// themselves.
	/// </summary>
	[Test]
	public async Task Preformat_SaysTheSpacingIsTheLayout()
	{
		var result = await Eval("preformat(a%b%b1%rb%b%b2)");

		await Assert.That(result.Render(MarkupFormat.Pueblo)).IsEqualTo("a  1<BR>\nb  2");
		await Assert.That(result.Render(MarkupFormat.Html)).StartsWith("<pre");
		await Assert.That(result.Render(MarkupFormat.Ansi)).IsEqualTo("a  1\nb  2");
	}

	[Test]
	public async Task ClearScreenAndPrefetchAndExpire_AreWrittenWhereTheyAreUnderstood()
	{
		await Assert.That((await Eval("clearscreen()")).Render(MarkupFormat.Pueblo)).IsEqualTo("<xch_page clear=\"text\">");
		await Assert.That((await Eval("clearscreen()")).Render(MarkupFormat.Mxp)).IsEqualTo("\u001b[H\u001b[2J");
		await Assert.That((await Eval("prefetch(https://example.test/map.png)")).Render(MarkupFormat.Pueblo))
			.Contains("<xch_prefetch href=\"https://example.test/map.png\"");
		await Assert.That((await Eval("expirelinks(exits)")).Render(MarkupFormat.Mxp)).IsEqualTo("<EXPIRE exits>");
	}

	[Test]
	[Arguments("expirelinks(exits%rmore)")]
	[Arguments("expirelinks(exits%tmore)")]
	public async Task AnExpireGroupWithAControlCharacterIsRefused(string code)
		=> await Assert.That((await Eval(code)).ToPlainText()).IsEqualTo(ErrorMessages.Returns.InvalidArgument);

	[Test]
	[Arguments("sound(a.wav,101)")]
	[Arguments("sound(a.wav,,0)")]
	[Arguments("image(a.png,alt,0)")]
	public async Task AnArgumentOutOfRangeIsRefused(string code)
		=> await Assert.That((await Eval(code)).ToPlainText()).IsEqualTo(ErrorMessages.Returns.OutOfRange);

	/// <summary>
	/// Gated where <c>tagwrap()</c> is gated: these make a client fetch a file, play it, or wipe the
	/// screen. Laying text out does not, so <c>preformat()</c> is not gated.
	/// </summary>
	[Test]
	[Arguments("sound(door.wav)", "#-1 PERMISSION DENIED: NEEDS GAME.WIZARD OR GAME.SEND_OOB")]
	[Arguments("image(map.png,A map)", "#-1 PERMISSION DENIED: NEEDS GAME.WIZARD OR GAME.SEND_OOB OR GAME.SEND_IMAGE")]
	[Arguments("clearscreen()", "#-1 PERMISSION DENIED: NEEDS GAME.WIZARD OR GAME.SEND_OOB")]
	[Arguments("prefetch(https://example.test/x.png)", "#-1 PERMISSION DENIED: NEEDS GAME.WIZARD OR GAME.SEND_OOB")]
	public async Task AMortalIsRefusedWhatMakesAClientFetchOrPlay(string code, string refusal)
	{
		var mortal = await MortalAsync("VocabularyMortal");

		var said = await ThinkAs(mortal, code);

		await Assert.That(said.ToPlainText()).IsEqualTo(refusal);
	}

	/// <summary>
	/// A markdown image is a picture for whoever may call <c>image()</c>, and only the placeholder for
	/// anyone else, so <c>rendermarkdown()</c> is no way around the gate.
	/// </summary>
	[Test]
	public async Task RenderMarkdown_ShowsAPictureOnlyForWhoeverMaySendOne()
	{
		var wizard = await Eval("rendermarkdown(!%[A map%]%(/assets/map.png%))");
		var mortal = await MortalAsync("MarkdownImageMortal");
		var said = await ThinkAs(mortal, "rendermarkdown(!%[A map%]%(/assets/map.png%))");

		await Assert.That(wizard.Render(MarkupFormat.Html)).Contains("src=\"/assets/map.png\"");
		await Assert.That(wizard.ToPlainText()).Contains("[A map]");
		await Assert.That(said.Render(MarkupFormat.Html)).DoesNotContain("<img");
		await Assert.That(said.ToPlainText()).Contains("[image: A map]");
	}

	/// <summary>
	/// Send_Image is pictures and nothing else: <c>image()</c>, <c>figure()</c> and a Markdown image show
	/// one, and the rest of what Send_OOB gates stays shut. The approved role holds it, which is how an
	/// approved character's <c>box(figure())</c> pose keeps its picture.
	/// </summary>
	[Test]
	public async Task TheSendImagePower_ShowsPicturesAndNothingElse()
	{
		var mortal = await MortalAsync("SendImageMortal");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@power {mortal.DbRef}=Send_Image"));

		var image = await ThinkAs(mortal, "image(map.png,A map)");
		var figure = await ThinkAs(mortal, "figure(https://example.com/cat.png,A cat)");
		var markdown = await ThinkAs(mortal, "rendermarkdown(!%[A map%]%(/assets/map.png%))");
		var sound = await ThinkAs(mortal, "sound(door.wav)");

		await Assert.That(image.Render(MarkupFormat.Html)).Contains("src=\"map.png\"");
		await Assert.That(figure.Render(MarkupFormat.Html)).Contains("src=\"https://example.com/cat.png\"");
		await Assert.That(markdown.Render(MarkupFormat.Html)).Contains("src=\"/assets/map.png\"");
		await Assert.That(sound.ToPlainText()).IsEqualTo("#-1 PERMISSION DENIED: NEEDS GAME.WIZARD OR GAME.SEND_OOB")
			.Because("Send_Image allows pictures, not the rest of Send_OOB");
	}

	/// <summary>A wizard other than God shows pictures, as it sends any other out-of-band markup.</summary>
	[Test]
	public async Task AWizardsFigureIsAPicture()
	{
		var wizard = await MortalAsync("FigureWizard");
		await CommandParser.CommandParse(1, ConnectionService, MarkupText.Plain($"@set {wizard.DbRef}=WIZARD"));

		var figure = await ThinkAs(wizard, "figure(https://example.com/cat.png,A cat)");
		var boxed = await ThinkAs(wizard, "box(figure(https://example.com/cat.png,A cat))");

		await Assert.That(figure.Render(MarkupFormat.Html)).Contains("src=\"https://example.com/cat.png\"");
		await Assert.That(boxed.Render(MarkupFormat.Html)).Contains("src=\"https://example.com/cat.png\"");
	}

	/// <summary>Without Send_Image or Send_OOB a figure is its art or description, never a picture.</summary>
	[Test]
	public async Task AMortalsFigureIsItsDescription()
	{
		var mortal = await MortalAsync("FigureMortal");

		var figure = await ThinkAs(mortal, "figure(https://example.com/cat.png,A cat)");

		await Assert.That(figure.Render(MarkupFormat.Html)).DoesNotContain("example.com/cat.png");
	}

	/// <summary><c>+wiki</c> draws its article in a <c>box()</c>; the picture has to come out the other side.</summary>
	[Test]
	public async Task RenderMarkdown_PictureSurvivesABox()
	{
		var boxed = await Eval("box(rendermarkdown(!%[A map%]%(/assets/map.png%)),Title)");

		await Assert.That(boxed.Render(MarkupFormat.Html)).Contains("src=\"/assets/map.png\"");
		await Assert.That(boxed.Render(MarkupFormat.Ansi)).Contains("[A map]");
	}

	[Test]
	public async Task AMortalMayStillSayHowTextIsLaidOut()
	{
		var mortal = await MortalAsync("PreformatMortal");

		var said = await ThinkAs(mortal, "preformat(a%b%b1)");

		await Assert.That(said.ToPlainText()).IsEqualTo("a  1");
		await Assert.That(said.Render(MarkupFormat.Html)).StartsWith("<pre");
	}

	/// <summary>
	/// <c>wshtml()</c> returns markup and sends nothing itself; whatever emits it decides what each client
	/// reads (#1120). The message is composed with the text around it and reaches the recipient as one
	/// value that still carries the element, so the HTML, Pueblo and MXP renderers write it as a tag and a
	/// plain client gets the text — the mixed-client behaviour PennMUSH's second argument was for.
	/// </summary>
	[Test]
	[Arguments("think ")]
	[Arguments("@pemit %#=")]
	public async Task Wshtml_IsComposedIntoTheEmissionAndRenderedPerClient(string emitter)
	{
		var marker = Marker();
		var mortal = await MortalAsync("WshtmlEmitMortal");

		var window = OpenWindow(mortal);
		await CommandParser.CommandParse(mortal.Handle, ConnectionService,
			MarkupText.Plain($"{emitter}[wshtml(<b>{marker}</b>)] and more"));
		var said = OwnOutput(mortal, window);

		await Assert.That(said.Render(MarkupFormat.Html)).IsEqualTo($"<b>{marker}</b> and more");
		await Assert.That(said.Render(MarkupFormat.Pueblo)).IsEqualTo($"<b>{marker}</b> and more");
		await Assert.That(said.Render(MarkupFormat.Ansi)).IsEqualTo($"\u001b[1m{marker}\u001b[0m and more");
		await Assert.That(said.Render(MarkupFormat.Plain)).IsEqualTo($"{marker} and more")
			.Because("a client that negotiated neither HTML nor Pueblo reads the text and never a literal tag");
	}

	/// <summary>
	/// PennMUSH's two-argument form, as imported softcode writes it (#1282), is emitted like the one-argument
	/// form rather than as an arity error in front of the rest of the line.
	/// </summary>
	[Test]
	[Arguments("think ")]
	[Arguments("@pemit %#=")]
	public async Task Wshtml_WithPennMUSHsDefaultArgumentIsEmittedAsTheFragment(string emitter)
	{
		var marker = Marker();
		var mortal = await MortalAsync("WshtmlDefaultMortal");

		var window = OpenWindow(mortal);
		await CommandParser.CommandParse(mortal.Handle, ConnectionService,
			MarkupText.Plain($"{emitter}[wshtml(<b>{marker}</b>,{marker})] and more"));
		var said = OwnOutput(mortal, window);

		await Assert.That(said.Render(MarkupFormat.Html)).IsEqualTo($"<b>{marker}</b> and more");
		await Assert.That(said.Render(MarkupFormat.Plain)).IsEqualTo($"{marker} and more");
	}

	/// <summary>
	/// PennMUSH's <c>wsjson()</c>: the value reads as its <c>&lt;default&gt;</c> to <c>think</c> and every reader
	/// without a WebSocket, and carries the JSON for a WebSocket connection, at the point it was written.
	/// </summary>
	[Test]
	public async Task Wsjson_ReadsAsItsDefault_AndCarriesTheJson()
	{
		var marker = Marker();

		var value = await Eval($"before [wsjson(json(object,m,json(string,{marker})),{marker})] after");

		await Assert.That(value.ToPlainText()).IsEqualTo($"before {marker} after");
		var (shown, json) = WebSocketData.ForWebSocket(value);
		await Assert.That(shown.ToPlainText()).IsEqualTo("before  after")
			.Because("a WebSocket connection is sent the JSON instead of the default");
		await Assert.That(json).IsEquivalentTo([(await Eval($"json(object,m,json(string,{marker}))")).ToPlainText()]);
		await Assert.That(WebSocketData.ForTerminal(value).Render(MarkupFormat.Ansi)).IsEqualTo($"before {marker} after");
	}

	[Test]
	public async Task Wsjson_SurvivesStorage()
	{
		var marker = Marker();

		var value = await Eval($"wsjson(json(object,m,1),{marker})");

		var stored = MarkupTextSerializer.Deserialize(MarkupTextSerializer.Serialize(value));
		await Assert.That(WebSocketData.ForWebSocket(stored).Json).IsEquivalentTo([(await Eval("json(object,m,1)")).ToPlainText()])
			.Because("a value stored in an attribute keeps its JSON");
	}

	[Test]
	public async Task Wsjson_WithoutADefault_IsNothingToAReaderWithoutAWebSocket()
	{
		var value = await Eval("wsjson(json(array,1,2))");

		await Assert.That(value.ToPlainText()).IsEqualTo(string.Empty);
		await Assert.That(WebSocketData.ForTerminal(value).Length).IsEqualTo(0);
		await Assert.That(WebSocketData.ForWebSocket(value).Json).IsEquivalentTo([(await Eval("json(array,1,2)")).ToPlainText()]);
	}

	[Test]
	[Arguments("left(wsjson(json(array,1),abc),1)", "a")]
	[Arguments("mid(wsjson(json(array,1),abc),1,1)", "b")]
	[Arguments("strlen(wsjson(json(array,1),abc))", "3")]
	public async Task Wsjson_StringFunctionsCountTheDefault(string code, string expected)
	{
		await Assert.That((await Eval(code)).ToPlainText()).IsEqualTo(expected);
	}

	[Test]
	public async Task Wsjson_ForAMortal_IsDenied()
	{
		var mortal = await MortalAsync("WsjsonMortal");

		var said = await ThinkAs(mortal, "wsjson(json(array,1),x)");

		await Assert.That(said.ToPlainText()).IsEqualTo("#-1 PERMISSION DENIED: NEEDS GAME.WIZARD OR GAME.SEND_OOB")
			.Because("PennMUSH gives wsjson() only to Pueblo_Send, which is Send_OOB here");
	}

	/// <summary>
	/// Nothing reaches the player's notifications or their websocket (portal) connection, the channel
	/// out-of-band functions such as <c>oob()</c> write to. An <c>oob()</c> probe sent afterwards on the
	/// same connection shows the socket was being watched: everything published before it has arrived.
	/// </summary>
	[Test]
	public async Task Wshtml_SendsNothingByItself()
	{
		var marker = Marker();
		var probe = Marker();
		var mortal = await MortalAsync("WshtmlQuietMortal");
		var socket = TestIsolationHelpers.GenerateUniqueHandle();
		await ConnectionService.Register(socket, "localhost", "localhost", "websocket",
			_ => ValueTask.CompletedTask, _ => ValueTask.CompletedTask, () => Encoding.UTF8);
		await ConnectionService.Bind(socket, mortal.DbRef);

		await using var nats = new NatsConnection(new NatsOpts
		{
			Url = $"nats://localhost:{WebAppFactoryArg.NatsTestServer.Instance.GetMappedPublicPort(4222)}"
		});
		var subject = NatsSubjects.For(typeof(WebSocketOutputMessage),
			WebAppFactoryArg.Services.GetRequiredService<NatsOptions>().SubjectPrefix);
		await using var published = await nats.SubscribeCoreAsync(subject,
			serializer: CompressingNatsSerializer<WebSocketOutputMessage>.Default);
		// The subscription is in place on the server before anything is published.
		await nats.PingAsync();

		var window = OpenWindow(mortal);
		await CommandParser.CommandParse(socket, ConnectionService,
			MarkupText.Plain($"think [null(wshtml(<b>{marker}</b>))]"));
		await CommandParser.CommandParse(socket, ConnectionService, MarkupText.Plain($"think [oob(%#,{probe})]"));

		var toSocket = new List<string>();
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		await foreach (var message in published.Msgs.ReadAllAsync(timeout.Token))
		{
			if (message.Data is not { } output || output.Handle != socket) continue;
			if (output.Data.Contains(probe, StringComparison.Ordinal)) break;
			toSocket.Add(output.Data);
		}

		await Assert.That(toSocket).IsEmpty()
			.Because("the value is for whatever emits it; the function itself publishes nothing out of band");
		await Assert.That(WebAppFactoryArg.Notifications.RawFor(mortal.DbRef).Skip(window.Raw)
				.Any(message => TestHelpers.MessagePlainTextContains(message, marker)))
			.IsFalse().Because("the value is for whatever emits it; the function itself notifies nobody");
	}
}
