using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MarkupString.Layout;
using SharpMUSH.SocketServer.Models;
using SharpMUSH.RenderingWorker.Services;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Utilities;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// Covers the wire-format rendering that moved out of NotifyService: serialized markup is rendered
/// to ANSI/Pueblo/MXP for terminal connections (per <see cref="ProtocolCapabilities.Format"/>) and
/// forwarded as a markup envelope for WebSocket (portal) connections.
/// </summary>
public partial class MarkupOutputRendererTests
{
	private const string Raw = "<send href=\"look\">Tom & \"Sue\"</send>";

	private static string StripAnsi(string text) => AnsiEscape().Replace(text, string.Empty);

	[GeneratedRegex("\u001b\\[[0-9;]*m")]
	private static partial Regex AnsiEscape();

	private static ConnectionServerService.ConnectionData Connection(
		OutputFormat format = OutputFormat.Ansi,
		string connectionType = "telnet",
		string? mxpSupported = null) =>
		new(
			Handle: 1,
			PlayerDbRef: null,
			State: ConnectionServerService.ConnectionState.Connected,
			OutputFunction: _ => ValueTask.CompletedTask,
			PromptOutputFunction: _ => ValueTask.CompletedTask,
			EncodingFunction: () => Encoding.UTF8,
			DisconnectFunction: () => { },
			GMCPFunction: null,
			Capabilities: new ProtocolCapabilities(Format: format, MxpSupported: mxpSupported),
			Preferences: null,
			ConnectionType: connectionType);

	// ── MXP: what the client said it can render ─────────────────────────────────

	/// <summary>
	/// MXP asks with <c>&lt;SUPPORT&gt;</c> for a reason: a client that cannot show a picture is better
	/// off without the tag, and one that cannot open a frame is better off with the text that would have
	/// gone in it.
	/// </summary>
	[Test]
	public async Task Mxp_WritesOnlyWhatTheClientAnsweredFor()
	{
		var line = MarkupText.Concat([
			MarkupText.Sound("door.wav"),
			MarkupText.Image("map.png", "A map"),
			MarkupText.Plain(" It creaks.")]);
		var markup = MarkupTextSerializer.Serialize(line);

		var rendered = Encoding.UTF8.GetString(
			new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp, mxpSupported: "SOUND")).Data);

		await Assert.That(rendered).Contains("<SOUND door.wav>");
		await Assert.That(rendered).DoesNotContain("<IMAGE");
		await Assert.That(rendered).Contains("A map")
			.Because("a picture the client cannot show still leaves its description");
		await Assert.That(rendered).Contains("It creaks.");
	}

	[Test]
	public async Task Mxp_KeepsThePaneTextWhenTheClientCannotOpenOne()
	{
		var markup = MarkupTextSerializer.Serialize(
			MarkupText.Pane(MarkupText.Plain("North: the gate"), "map"));

		var rendered = Encoding.UTF8.GetString(
			new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp, mxpSupported: "SOUND")).Data);

		await Assert.That(rendered).DoesNotContain("<FRAME");
		await Assert.That(rendered).Contains("North: the gate")
			.Because("a frame the client cannot open would otherwise take its text somewhere the player never sees");
	}

	/// <summary>A client that answered nothing gets nothing it did not answer for.</summary>
	[Test]
	public async Task Mxp_AnAnswerOfNothingGatesEverything()
	{
		var markup = MarkupTextSerializer.Serialize(
			MarkupText.Concat([MarkupText.Sound("door.wav"), MarkupText.Plain("It creaks.")]));

		var rendered = Encoding.UTF8.GetString(
			new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp, mxpSupported: "")).Data);

		await Assert.That(rendered).DoesNotContain("<SOUND");
		await Assert.That(rendered).Contains("It creaks.");
	}

	/// <summary>
	/// A connection that was never asked is not a connection that refused — an older one, or one
	/// negotiated before the question was put.
	/// </summary>
	[Test]
	public async Task Mxp_WithNoAnswerAtAllEverythingIsWritten()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Sound("door.wav"));

		var rendered = Encoding.UTF8.GetString(
			new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp)).Data);

		await Assert.That(rendered).Contains("<SOUND door.wav>");
	}

	[Test]
	public async Task Mxp_SecureLinesStillFrameTheOutput()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain("Hello"));

		var rendered = Encoding.UTF8.GetString(
			new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp, mxpSupported: "SOUND")).Data);

		await Assert.That(rendered).StartsWith("\u001b[1z")
			.Because("a gated registry is still the wire registry, and a tag is only read on a secure line");
	}

	/// <summary>
	/// A Pueblo client renders the stream as HTML, where the CRLF the telnet layer puts after each
	/// message is whitespace — so without a break of its own every message runs into the next. This is
	/// PennMUSH's <c>queue_eol</c> in HTML mode.
	/// </summary>
	[Test]
	public async Task Pueblo_EndsAMessageWithABreak()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain("You see nothing special."));

		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Pueblo));

		await Assert.That(Encoding.UTF8.GetString(result.Data)).IsEqualTo("You see nothing special.<BR>");
	}

	[Test]
	public async Task Pueblo_DoesNotEndAPrompt()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain("Password:"));

		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Pueblo), prompt: true);

		await Assert.That(Encoding.UTF8.GetString(result.Data)).IsEqualTo("Password:")
			.Because("what follows a prompt is the player's own typing, on the same line");
	}

	[Test]
	public async Task Pueblo_DoesNotDoubleABreakTheTextAlreadyEndsWith()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain("Look out!\n"));

		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Pueblo));
		var text = Encoding.UTF8.GetString(result.Data);

		await Assert.That(text.EndsWith("<BR>", StringComparison.Ordinal)).IsTrue();
		await Assert.That(text.EndsWith("<BR><BR>", StringComparison.Ordinal)).IsFalse();
	}

	[Test]
	[Arguments(OutputFormat.Ansi)]
	[Arguments(OutputFormat.Mxp)]
	public async Task EveryOtherFormatEndsAMessageWithTheWiresOwnEnding(OutputFormat format)
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain("You see nothing special."));

		var result = new MarkupOutputRenderer().Render(markup, Connection(format));

		await Assert.That(Encoding.UTF8.GetString(result.Data)).DoesNotContain("<BR>")
			.Because("a terminal and an MXP client both read the CRLF the telnet layer writes");
	}

	[Test]
	public async Task Pueblo_HtmlEncodesPlainText()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain(Raw));
		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Pueblo));
		var text = Encoding.UTF8.GetString(result.Data);

		await Assert.That(result.ApplyOutputTransform).IsTrue();
		// MarkupString 2.0 encodes only the characters that are markup in HTML text — < > & — and
		// leaves quotes alone. A quote is markup inside an attribute value, and this encoding is
		// never applied to one.
		await Assert.That(text).Contains("&lt;send href=\"look\"&gt;Tom &amp; \"Sue\"&lt;/send&gt;");
	}

	[Test]
	public async Task Mxp_PrefixesLinesAndHtmlEncodes()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain(Raw));
		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp));
		var text = Encoding.UTF8.GetString(result.Data);

		await Assert.That(result.ApplyOutputTransform).IsTrue();
		await Assert.That(text).Contains(
			$"{MxpSecureLineFramer.SecureLine}&lt;send href=\"look\"&gt;Tom &amp; \"Sue\"&lt;/send&gt;");
	}

	[Test]
	public async Task Mxp_HelpLinksUseSecureModeOnEveryLine()
	{
		var link = SharpMUSH.Documentation.MarkdownToAsciiRenderer.RecursiveMarkdownHelper.RenderMarkdown("[newbie]");
		var markup = MarkupTextSerializer.Serialize(MarkupText.Concat(MarkupText.Concat(link, MarkupText.Plain("\n")), link));
		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp));
		var lines = Encoding.UTF8.GetString(result.Data).Split("\r\n");

		await Assert.That(lines.Length).IsEqualTo(2);
		foreach (var line in lines)
		{
			await Assert.That(line.StartsWith(MxpSecureLineFramer.SecureLine)).IsTrue();
			await Assert.That(line).Contains("<SEND HREF=\"help newbie\">help newbie</SEND>");
		}
	}

	/// <summary>
	/// MXP line modes share CSI syntax with SGR, so a connection rendering no colour still needs them:
	/// without <c>ESC[1z</c> the client treats the SEND tag as text. Both ways of arriving at no colour are
	/// covered — a client that negotiated none, which renders attributes only, and a player who pinned
	/// <c>SOCKSET colorstyle plain</c>.
	/// </summary>
	[Test]
	[Arguments(true, ColorStyles.Plain)]
	[Arguments(false, null)]
	public async Task Mxp_ModeSurvivesDisablingAnsi(bool supportsAnsi, string? pin)
	{
		var link = AnsiMarkup.Create(linkUrl: "help newbie", linkKind: LinkKind.Command);
		var text = MarkupText.Wrap(link, MarkupText.Wrap(Red, "newbie"));

		var rendered = Render(text, new ProtocolCapabilities(SupportsAnsi: supportsAnsi, Format: OutputFormat.Mxp, ColorStylePin: pin),
			new PlayerOutputPreferences(AnsiEnabled: false, ColorEnabled: false));

		await Assert.That(rendered).IsEqualTo($"{MxpSecureLineFramer.SecureLine}<SEND HREF=\"help newbie\">newbie</SEND>");
	}

	[Test]
	public async Task Ansi_KeepsRawText()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain(Raw));
		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Ansi));
		var text = Encoding.UTF8.GetString(result.Data);

		await Assert.That(result.ApplyOutputTransform).IsTrue();
		await Assert.That(text).Contains(Raw);
	}

	/// <summary>
	/// An HtmlMarkup span (what <c>tagwrap()</c> returns) must not reach a client that negotiated no
	/// Pueblo/MXP: a plain telnet client has no idea what &lt;send&gt; is and prints the tag literally.
	/// Rendering an ANSI connection natively rather than as ANSI leaked the tags.
	/// </summary>
	[Test]
	public async Task Ansi_StripsHtmlMarkupTags()
	{
		var send = HtmlMarkup.Create("send", "href=\"north\" hint=\"Go north\"");
		var markup = MarkupTextSerializer.Serialize(MarkupText.Wrap(send, MarkupText.Plain("north")));

		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Ansi));
		var text = Encoding.UTF8.GetString(result.Data);

		await Assert.That(text).DoesNotContain("<send");
		await Assert.That(text).DoesNotContain("</send>");
		// The trailing ANSI reset the ANSI strategy appends to any markup-bearing string is expected.
		await Assert.That(StripAnsi(text)).IsEqualTo("north");
	}

	/// <summary>
	/// An unmarked label followed by a tag-wrapped name. The leading plain run means the first markup
	/// in the string is the HtmlMarkup, which is what selected the native (tag-emitting) render
	/// strategy.
	/// </summary>
	[Test]
	public async Task Ansi_StripsHtmlMarkupTagsInAMixedLine()
	{
		var send = HtmlMarkup.Create("send", "href=\"north\" hint=\"Go north\"");
		var line = MarkupText.Concat(
			MarkupText.Plain("Obvious exits:\n"),
			MarkupText.Wrap(send, MarkupText.Plain("north")));

		var result = new MarkupOutputRenderer().Render(MarkupTextSerializer.Serialize(line), Connection(OutputFormat.Ansi));
		var text = Encoding.UTF8.GetString(result.Data);

		await Assert.That(text).DoesNotContain("<send");
		await Assert.That(StripAnsi(text)).IsEqualTo("Obvious exits:\r\nnorth");
	}

	/// <summary>
	/// Colour must survive the ANSI render — the fix must not turn styled output into plain text.
	/// </summary>
	[Test]
	public async Task Ansi_KeepsAnsiMarkupAlongsideStrippedHtml()
	{
		var send = HtmlMarkup.Create("send", "href=\"north\"");
		var red = AnsiMarkup.Create(foreground: Color.Red.ToAnsiColor());
		var line = MarkupText.Wrap(MarkupSet.Of([red, send]), "north");

		var result = new MarkupOutputRenderer().Render(MarkupTextSerializer.Serialize(line), Connection(OutputFormat.Ansi));
		var text = Encoding.UTF8.GetString(result.Data);

		await Assert.That(text).DoesNotContain("<send");
		await Assert.That(text).Contains("\x1b[");
		await Assert.That(text).Contains("north");
	}

	[Test]
	public async Task WebSocket_WrapsMarkupEnvelopeWithoutTransform()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain(Raw));
		var result = new MarkupOutputRenderer().Render(markup, Connection(connectionType: "websocket"));
		var text = Encoding.UTF8.GetString(result.Data);

		// The envelope is JSON the browser renders itself, so the ANSI/charset transform must be skipped.
		await Assert.That(result.ApplyOutputTransform).IsFalse();

		using var doc = JsonDocument.Parse(text);
		var root = doc.RootElement;
		await Assert.That(root.GetProperty("type").GetString()).IsEqualTo("markup");

		// The markup is the frame's own object, not a string holding it, so it is parsed once.
		var data = root.GetProperty("data");
		await Assert.That(data.ValueKind).IsEqualTo(JsonValueKind.Object);
		await Assert.That(MarkupTextSerializer.Deserialize(data.GetRawText()).ToPlainText()).IsEqualTo(Raw);
	}

	/// <summary>
	/// Every line break goes out as CRLF exactly once: a bare LF grows a CR, an existing CRLF is not
	/// doubled, a CR that precedes anything but LF is text, and trailing breaks are trimmed away.
	/// </summary>
	[Test]
	[Arguments("one\ntwo", "one\r\ntwo")]
	[Arguments("one\r\ntwo", "one\r\ntwo")]
	[Arguments("one\r\r\ntwo", "one\r\r\ntwo")]
	[Arguments("one\n\rtwo", "one\r\n\rtwo")]
	[Arguments("one\rtwo", "one\rtwo")]
	[Arguments("one\n\n", "one")]
	[Arguments("one\r\n\r\n", "one")]
	[Arguments("\n\none", "\r\n\r\none")]
	[Arguments("one\n\ntwo", "one\r\n\r\ntwo")]
	[Arguments("one\r\n\r\ntwo", "one\r\n\r\ntwo")]
	[Arguments("\r\n", "")]
	public async Task Terminal_NormalisesLineEndings(string input, string expected)
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain(input));
		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Ansi));

		await Assert.That(Encoding.UTF8.GetString(result.Data)).IsEqualTo(expected);
	}

	/// <summary>
	/// MXP secure mode opens every line that has content, and only those: a blank line, or one that is
	/// nothing but the CR of a CRLF pair, gets no prefix, and the line breaks themselves are untouched.
	/// </summary>
	[Test]
	public async Task Mxp_PrefixesOnlyLinesWithContent()
	{
		var markup = MarkupTextSerializer.Serialize(MarkupText.Plain("one\n\ntwo\r\nthree"));
		var result = new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Mxp));

		var prefix = MxpSecureLineFramer.SecureLine;
		await Assert.That(Encoding.UTF8.GetString(result.Data))
			.IsEqualTo($"{prefix}one\r\n\r\n{prefix}two\r\n{prefix}three");
	}

	// ── Colour: what the connection can display ─────────────────────────────────

	private static readonly AnsiMarkup Red = AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false));
	private static readonly AnsiMarkup BoldRed = AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false), bold: true);
	private static readonly AnsiMarkup RgbRed = AnsiMarkup.Create(foreground: new AnsiColor.Rgb(255, 0, 0));
	private static readonly AnsiMarkup XtermRed = AnsiMarkup.Create(foreground: new AnsiColor.Xterm(196));

	private static readonly PlayerOutputPreferences AllColour = new(
		AnsiEnabled: true, ColorEnabled: true, Xterm256Enabled: true, TruecolorEnabled: true);

	private static string Render(MarkupText text, ProtocolCapabilities capabilities, PlayerOutputPreferences? preferences) =>
		Encoding.UTF8.GetString(new MarkupOutputRenderer().Render(MarkupTextSerializer.Serialize(text),
			new RenderContext("telnet", capabilities, preferences)).Data);

	/// <summary>A when() moment is written in the zone the reader set, in the text around a layout and inside one alike.</summary>
	[Test]
	public async Task Moment_IsWrittenInTheReadersZone()
	{
		// Christmas Eve 2026, 20:00 in Chicago, written by an author in UTC.
		var moment = MarkupText.When(1798164000000, "UTC", TimeStyle.Both, DateTimeOffset.UnixEpoch);
		var text = MarkupText.Concat(MarkupText.Plain("Party: "), moment);
		var preferences = new PlayerOutputPreferences(AnsiEnabled: false, ColorEnabled: false, TimeZone: "America/Chicago");

		await Assert.That(Render(text, new ProtocolCapabilities(), preferences)).IsEqualTo("Party: Thu 24 Dec 2026 20:00 UTC-6");
		await Assert.That(Render(text, new ProtocolCapabilities(), preferences with { TimeZone = null })).IsEqualTo("Party: Fri 25 Dec 2026 02:00 UTC");

		var laid = BlockLayout.Build(new Fields([new Field(MarkupText.Plain("Party"), new TextBlock(moment))]), 40, fluid: true);
		await Assert.That(Render(laid, new ProtocolCapabilities(), preferences)).Contains("Thu 24 Dec 2026 20:00 UTC-6");
	}

	/// <summary>
	/// The bug this ladder exists to prevent. Logging in publishes the character's colour flags, and a
	/// character with neither ANSI nor COLOR published <c>false</c> for both, which read as "this player
	/// refuses colour". The default <c>player_flags</c> grants <c>ansi</c> and never <c>color</c>, so no
	/// character could get colour without setting the flags by hand. An unset flag is not a refusal.
	/// </summary>
	[Test]
	public async Task Colour_IsKept_WhenFlagsAreUnsetButTerminalClaimsAnsi()
	{
		var rendered = Render(MarkupText.Wrap(Red, "Red text"), new ProtocolCapabilities(SupportsAnsi: true),
			new PlayerOutputPreferences(AnsiEnabled: false, ColorEnabled: false, Xterm256Enabled: false, TruecolorEnabled: false));

		await Assert.That(rendered).IsEqualTo("\x1b[31mRed text\x1b[0m");
	}

	/// <summary>The same fact one rung up: a terminal that claims 24-bit colour gets it, flags or no flags.</summary>
	[Test]
	public async Task Colour_TruecolorIsKept_WhenFlagIsUnsetButTerminalClaimsIt()
	{
		var rendered = Render(MarkupText.Wrap(RgbRed, "Red text"),
			new ProtocolCapabilities(SupportsAnsi: true, SupportsXterm256: true, SupportsTruecolor: true),
			new PlayerOutputPreferences(AnsiEnabled: true, ColorEnabled: true));

		await Assert.That(rendered).IsEqualTo("\x1b[38;2;255;0;0mRed text\x1b[0m");
	}

	/// <summary>
	/// Refusing colour is <c>SOCKSET colorstyle</c>'s job, not a flag's: only a pin renders below what the
	/// client and the flags between them claim.
	/// </summary>
	[Test]
	public async Task Colour_PinnedPlain_WritesNoSgr()
	{
		var text = MarkupText.Concat([MarkupText.Wrap(BoldRed, "Bold Red"), MarkupText.Plain(" "),
			MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(2, false), underlined: true), "Underline Green")]);

		var rendered = Render(text, new ProtocolCapabilities(SupportsAnsi: true, SupportsXterm256: true, ColorStylePin: ColorStyles.Plain), AllColour);

		await Assert.That(rendered).IsEqualTo("Bold Red Underline Green");
	}

	/// <summary>PennMUSH's middle rung: the attributes survive and the hues do not, extended colours included.</summary>
	[Test]
	public async Task Colour_PinnedHilite_KeepsAttributesAndDropsColour()
	{
		var text = MarkupText.Concat([
			MarkupText.Wrap(BoldRed, "Bold red"), MarkupText.Plain(" "),
			MarkupText.Wrap(AnsiMarkup.Create(underlined: true), "Underline"), MarkupText.Plain(" "),
			MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Xterm(196), bold: true), "Xterm"), MarkupText.Plain(" "),
			MarkupText.Wrap(AnsiMarkup.Create(background: new AnsiColor.Xterm(21)), "Background")]);

		var rendered = Render(text, new ProtocolCapabilities(SupportsAnsi: true, ColorStylePin: ColorStyles.Hilite), null);

		await Assert.That(rendered).IsEqualTo(
			"\x1b[1mBold red\x1b[0m \x1b[4mUnderline\x1b[0m \x1b[1mXterm\x1b[0m Background");
	}

	/// <summary>A pin renders below the terminal's own claim, which is the whole point of pinning one.</summary>
	[Test]
	public async Task Colour_PinnedSixteenColor_DowngradesATruecolorTerminal()
	{
		var rendered = Render(MarkupText.Wrap(RgbRed, "Red text"),
			new ProtocolCapabilities(SupportsAnsi: true, SupportsXterm256: true, SupportsTruecolor: true,
				ColorStylePin: ColorStyles.SixteenColor), AllColour);

		await Assert.That(rendered).IsEqualTo("\x1b[31mRed text\x1b[0m");
	}

	/// <summary>
	/// A pin is the player speaking for themselves, so it also overrides the screen-reader default — somebody
	/// running a screen reader alongside a colour-capable terminal can ask for the colour.
	/// </summary>
	[Test]
	public async Task Colour_PinOverridesScreenReaderDefault()
	{
		var rendered = Render(MarkupText.Wrap(Red, "Red text"),
			new ProtocolCapabilities(SupportsAnsi: false, ScreenReader: true, ColorStylePin: ColorStyles.SixteenColor), null);

		await Assert.That(rendered).IsEqualTo("\x1b[31mRed text\x1b[0m");
	}

	[Test]
	public async Task Colour_ScreenReaderOverridesPlayerColorFlags()
	{
		var rendered = Render(MarkupText.Wrap(BoldRed, "Red text"), new ProtocolCapabilities(SupportsAnsi: false, ScreenReader: true), AllColour);

		await Assert.That(rendered).IsEqualTo("Red text");
	}

	/// <summary>
	/// A SCREENREADER pin is what the output goes by: on for a client MTTS said nothing about, off for one it
	/// called a screen reader.
	/// </summary>
	[Test]
	public async Task Colour_FollowsTheScreenReaderPin()
	{
		var pinnedOn = Render(MarkupText.Wrap(Red, "Red text"),
			new ProtocolCapabilities(Pins: new TerminalPins(ScreenReader: true)), null);
		var pinnedOff = Render(MarkupText.Wrap(Red, "Red text"),
			new ProtocolCapabilities(ScreenReader: true, Pins: new TerminalPins(ScreenReader: false)), null);

		await Assert.That(pinnedOn).IsEqualTo("Red text");
		await Assert.That(pinnedOff).IsEqualTo("\x1b[31mRed text\x1b[0m");
	}

	/// <summary>
	/// sharpflag.md's split, honoured: ANSI is "this client can highlight", COLOR is "this client can colour".
	/// A player with only the first, on a terminal claiming nothing, gets the attributes; so does a terminal
	/// that named no colour before anyone logged in.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Colour_NoColourClaimed_RendersHilite(bool ansiFlag)
	{
		var text = MarkupText.Concat([MarkupText.Wrap(BoldRed, "Bold red"), MarkupText.Plain(" "), MarkupText.Wrap(Red, "red")]);

		var rendered = Render(text, new ProtocolCapabilities(SupportsAnsi: false),
			ansiFlag ? new PlayerOutputPreferences(AnsiEnabled: true, ColorEnabled: false) : null);

		await Assert.That(rendered).IsEqualTo("\x1b[1mBold red\x1b[0m red");
	}

	/// <summary>A flag that says yes is a claim like a terminal's, and the deeper claim wins.</summary>
	[Test]
	[Arguments(true, false, false, "\x1b[31mRed text\x1b[0m")]
	[Arguments(true, true, false, "\x1b[38;5;196mRed text\x1b[0m")]
	[Arguments(true, false, true, "\x1b[38;2;255;0;0mRed text\x1b[0m")]
	public async Task Colour_PlayerFlagsOverrideInferredCapability(bool color, bool xterm256, bool truecolor, string expected)
	{
		var rendered = Render(MarkupText.Wrap(RgbRed, "Red text"),
			new ProtocolCapabilities(SupportsAnsi: false, SupportsXterm256: false, SupportsTruecolor: false),
			new PlayerOutputPreferences(AnsiEnabled: true, ColorEnabled: color, Xterm256Enabled: xterm256, TruecolorEnabled: truecolor));

		await Assert.That(rendered).IsEqualTo(expected);
	}

	[Test]
	public async Task Colour_UsesInferredTruecolorCapabilityBeforeLogin()
	{
		var rendered = Render(MarkupText.Wrap(RgbRed, "Red text"),
			new ProtocolCapabilities(SupportsAnsi: true, SupportsXterm256: true, SupportsTruecolor: true), null);

		await Assert.That(rendered).IsEqualTo("\x1b[38;2;255;0;0mRed text\x1b[0m");
	}

	/// <summary>
	/// Colour depth is a ladder: 24-bit becomes the nearest palette entry for a 256-colour client, and a palette
	/// entry or 24-bit colour becomes the nearest of the sixteen for one that has only those. Background as
	/// well as foreground, and a colour sharing its sequence with attributes as well as one alone.
	/// </summary>
	[Test]
	[Arguments(true, "\x1b[1;4;38;5;196mText\x1b[0m \x1b[48;5;21mOn blue\x1b[0m \x1b[38;5;196mXterm\x1b[0m")]
	[Arguments(false, "\x1b[1;4;31mText\x1b[0m \x1b[44mOn blue\x1b[0m \x1b[31mXterm\x1b[0m")]
	public async Task Colour_DowngradesToWhatTheTerminalClaims(bool xterm256, string expected)
	{
		var text = MarkupText.Concat([
			MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Rgb(255, 0, 0), bold: true, underlined: true), "Text"),
			MarkupText.Plain(" "),
			MarkupText.Wrap(AnsiMarkup.Create(background: new AnsiColor.Rgb(0, 0, 255)), "On blue"),
			MarkupText.Plain(" "),
			MarkupText.Wrap(XtermRed, "Xterm")]);

		var rendered = Render(text, new ProtocolCapabilities(SupportsAnsi: true, SupportsXterm256: xterm256, SupportsTruecolor: false), null);

		await Assert.That(rendered).IsEqualTo(expected);
	}

	/// <summary>
	/// The first sixteen palette entries are the sixteen colours themselves; the bright half is written as
	/// bold and the base colour (PennMUSH's own form, which every client reads), and a bright background on
	/// the aixterm row.
	/// </summary>
	[Test]
	[Arguments(9, false, "\x1b[1;31mText\x1b[0m")]
	[Arguments(1, false, "\x1b[31mText\x1b[0m")]
	[Arguments(9, true, "\x1b[101mText\x1b[0m")]
	public async Task Colour_TheFirstSixteenPaletteEntriesAreTheSixteenColours(int index, bool background, string expected)
	{
		var colour = new AnsiColor.Xterm((byte)index);
		var style = background ? AnsiMarkup.Create(background: colour) : AnsiMarkup.Create(foreground: colour);

		var rendered = Render(MarkupText.Wrap(style, "Text"), new ProtocolCapabilities(SupportsAnsi: true), null);

		await Assert.That(rendered).IsEqualTo(expected);
	}

	/// <summary>Telnet clients do not read OSC 8: a link is its text, at every depth.</summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Colour_ALinkIsItsText(bool supportsAnsi)
	{
		var link = AnsiMarkup.Create(linkUrl: "https://example.com/help", linkKind: LinkKind.Url);
		var text = MarkupText.Concat([MarkupText.Plain("See "), MarkupText.Wrap(link, "newbie2"), MarkupText.Plain(" for more.")]);

		var rendered = Render(text, new ProtocolCapabilities(SupportsAnsi: supportsAnsi), AllColour);

		await Assert.That(rendered).IsEqualTo("See newbie2 for more.");
	}

	// ── Layouts: laid out again for the client ──────────────────────────────────

	private static string Box(bool fluid) => MarkupTextSerializer.Serialize(BlockLayout.Build(
		new Frame(new TextBlock(MarkupText.Plain("Hi"))) { Border = BorderStyle.Single, Title = MarkupText.Plain("T") }, 12, fluid));

	private static string RenderFor(string markup, ProtocolCapabilities capabilities) =>
		StripAnsi(Encoding.UTF8.GetString(new MarkupOutputRenderer().Render(markup, Connection() with { Capabilities = capabilities }).Data))
			.Replace("\r\n", "\n");

	/// <summary>
	/// A Pueblo client is not sent a form to draw: what it would send back is not a game command. It gets what every
	/// other client without the portal gets, the fields in words and how to fill it in.
	/// </summary>
	[Test]
	public async Task AForm_ReachesPuebloAsItsFillInText()
	{
		var form = new Fillable(new FormMarkup("e13fff11", "Send", [new FormField(FormFieldKind.Text, "Name")]))
		{
			Otherwise = new TextBlock(MarkupText.Plain("Type @fill e13fff11 to fill it in.")),
		};
		var markup = MarkupTextSerializer.Serialize(BlockLayout.Build(form, 40));

		var sent = Encoding.UTF8.GetString(new MarkupOutputRenderer().Render(markup, Connection(OutputFormat.Pueblo)).Data);

		await Assert.That(sent).Contains("Type @fill e13fff11 to fill it in.");
		await Assert.That(sent.Contains("<form", StringComparison.OrdinalIgnoreCase)).IsFalse();
	}

	/// <summary>A box drawn at the width of the connection that ran the command is sent to each reader at theirs.</summary>
	[Test]
	public async Task AFluidLayout_IsLaidOutAtTheClientsWidth()
	{
		var rendered = RenderFor(Box(fluid: true), new ProtocolCapabilities(Width: 20));

		await Assert.That(rendered.TrimEnd('\n')).IsEqualTo(
			"┌───────┤ T ├──────┐\n│ Hi               │\n└──────────────────┘");
	}

	[Test]
	public async Task AFixedLayout_KeepsItsWidth()
	{
		var rendered = RenderFor(Box(fluid: false), new ProtocolCapabilities(Width: 20));

		await Assert.That(rendered.Split('\n')[0].Length).IsEqualTo(12);
	}

	/// <summary>
	/// A listing laid out wider than it needs (WHO's 200 cells) reaches a terminal no wider than its widest line,
	/// not padded back out to the width it was laid out at.
	/// </summary>
	[Test]
	public async Task AFixedListing_IsSentWithoutTheSpacesAfterIt()
	{
		var listing = ServerLayout.Build(new Table(
			[new(MarkupText.Plain("Player Name")) { Min = 16, Wrap = false }, new(MarkupText.Plain("Doing")) { Max = 40, Wrap = false }],
			[[(Block)MarkupText.Plain("Wren"), (Block)MarkupText.Plain("")]])
		{ Gap = 1, HeaderRule = MarkupText.Empty }, 200, ServerLayout.DefaultLook, fluid: false);

		var rendered = RenderFor(MarkupTextSerializer.Serialize(listing), new ProtocolCapabilities(Width: 80, SupportsUtf8: false));

		var lines = rendered.TrimEnd('\n').Split('\n');
		var expected = listing.ToPlainText().Split('\n');
		await Assert.That(lines.Select(line => line.TrimEnd())).IsEquivalentTo(expected, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await Assert.That(lines.Max(line => line.Length)).IsEqualTo(expected.Max(line => line.Length));
	}

	[Test]
	public async Task AClientWithoutUtf8_GetsAsciiBorders()
	{
		var rendered = RenderFor(Box(fluid: false), new ProtocolCapabilities(SupportsUtf8: false));

		await Assert.That(rendered).DoesNotContain("─");
		await Assert.That(rendered).Contains("Hi");
	}

	[Test]
	public async Task AScreenReader_GetsTheContentWithoutBorders()
	{
		var rendered = RenderFor(Box(fluid: false), new ProtocolCapabilities(ScreenReader: true));

		await Assert.That(rendered).DoesNotContain("─");
		await Assert.That(rendered).DoesNotContain("│");
		await Assert.That(rendered).Contains("Hi");
	}

	// ── A player's theme ────────────────────────────────────────────────────────

	/// <summary>A box as a layout function leaves it: under the game's look, which a reader's theme sits over.</summary>
	private static MarkupText HouseBox(LayoutTheme? own = null)
	{
		var box = new TextBlock(MarkupText.Plain("hi")).Bordered();
		var block = own is null ? (Block)box : box.Themed(own);
		return BlockLayout.Build(block.ThemedUnder(new LayoutTheme { Border = BorderStyle.Mush }), 10);
	}

	[Test]
	public async Task APlayersTheme_RedrawsTheLayoutsTheyRead()
	{
		var themed = StripAnsi(Render(HouseBox(), new ProtocolCapabilities(), AllColour with { Theme = "fantasy" }));
		var plain = StripAnsi(Render(HouseBox(), new ProtocolCapabilities(), AllColour));

		await Assert.That(themed).StartsWith("\u2756\u2550");
		await Assert.That(plain).StartsWith("+=");
	}

	/// <summary>A server listing, laid out the way <c>@config</c> and the other listings are.</summary>
	private static MarkupText ServerPanel() =>
		ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("List"), new TextBlock(MarkupText.Plain("hi"))), 20, ServerLayout.DefaultLook);

	[Test]
	public async Task APlayersTheme_DrawsServerListingsInItsLook()
	{
		var themed = StripAnsi(Render(ServerPanel(), new ProtocolCapabilities(), AllColour with { Theme = "fantasy" }));
		var plain = StripAnsi(Render(ServerPanel(), new ProtocolCapabilities(), AllColour));
		var coloured = StripAnsi(Render(ServerPanel(), new ProtocolCapabilities(), AllColour with { Theme = "{\"seed\":\"#7aa2f7\"}" }));

		await Assert.That(themed).StartsWith("\u2756\u2550");
		await Assert.That(plain).StartsWith("\u2554");
		await Assert.That(coloured).StartsWith("\u2554");
	}

	[Test]
	public async Task APlayersTheme_KeepsToASCIIForAClientWithoutUtf8()
		=> await Assert.That(StripAnsi(Render(HouseBox(), new ProtocolCapabilities(SupportsUtf8: false), AllColour with { Theme = "fantasy" })))
			.StartsWith("+==");

	[Test]
	public async Task ALayoutsOwnTheme_WinsOverThePlayers()
		=> await Assert.That(StripAnsi(Render(HouseBox(new LayoutTheme { Border = BorderStyle.Rounded }), new ProtocolCapabilities(), AllColour with { Theme = "fantasy" })))
			.StartsWith("\u256d");

	[Test]
	public async Task AThemeThatNoLongerReads_LeavesTheLayoutAlone()
		=> await Assert.That(StripAnsi(Render(HouseBox(), new ProtocolCapabilities(), AllColour with { Theme = "nowhere" })))
			.StartsWith("+=");

	[Test]
	public async Task AThemeThatCannotBeText_LeavesTheLayoutAlone()
		=> await Assert.That(StripAnsi(Render(HouseBox(), new ProtocolCapabilities(), AllColour with { Theme = "{\"look\":{\"bullet\":\"\\ud800\"}}" })))
			.StartsWith("+=");

	/// <summary>
	/// A tone() reaches the worker as a span naming a theme colour. Each reader gets it in their own theme's
	/// colour; one without a theme gets the colour written with it; no client is sent the span.
	/// </summary>
	[Test]
	public async Task ATone_IsDrawnInTheReadersThemeOrTheColourWrittenWithIt()
	{
		var tone = ToneMarkup.Build(ThemeRole.Info, MarkupText.Plain("Calls"), ThemeColor.Standard(14));
		if (!ThemePalette.TryParse("fantasy", out var fantasy, out _)) throw new InvalidOperationException("fantasy does not read");

		await Assert.That(Render(tone, new ProtocolCapabilities(SupportsAnsi: true), AllColour with { Theme = "fantasy" }))
			.IsEqualTo(Render(MarkupText.Wrap(AnsiTheme.Paint(fantasy![ThemeRole.Info]!.Value), "Calls"), new ProtocolCapabilities(SupportsAnsi: true), AllColour));
		await Assert.That(Render(tone, new ProtocolCapabilities(SupportsAnsi: true), AllColour))
			.IsEqualTo(Render(MarkupText.Wrap(AnsiTheme.Paint(ThemeColor.Standard(14)), "Calls"), new ProtocolCapabilities(SupportsAnsi: true), AllColour));
	}

	/// <summary>A box laid out again under a reader's theme is drawn from its own copy of the text, tone and all.</summary>
	[Test]
	public async Task AToneInsideALayout_IsDrawnInTheReadersTheme()
	{
		var tone = ToneMarkup.Build(ThemeRole.Error, MarkupText.Plain("Failed"), ThemeColor.Standard(9));
		var box = BlockLayout.Build(new TextBlock(tone).Bordered().ThemedUnder(new LayoutTheme { Border = BorderStyle.Mush }), 20);
		if (!ThemePalette.TryParse("nord", out var nord, out _)) throw new InvalidOperationException("nord does not read");
		var red = Render(MarkupText.Wrap(AnsiTheme.Paint(nord![ThemeRole.Error]!.Value), "Failed"), new ProtocolCapabilities(SupportsAnsi: true), AllColour);

		await Assert.That(Render(box, new ProtocolCapabilities(SupportsAnsi: true), AllColour with { Theme = "nord" }))
			.Contains(red.TrimEnd('\r', '\n'));
	}

	/// <summary>
	/// gradient()'s tone stops are written in the game's colours (here pink and cyan); a reader with a theme of
	/// their own gets that theme's colours for them instead, and one without keeps the game's.
	/// </summary>
	[Test]
	[Arguments("nord")]
	[Arguments("terminal")]
	public async Task AGradientsToneStops_AreDrawnInTheReadersTheme(string theme)
	{
		IColorMarkup Rgb(byte r, byte g, byte b) => AnsiMarkup.Create(foreground: new AnsiColor.Rgb(r, g, b));
		var gradient = new ColorGradient([Rgb(0xff, 0x2b, 0xd6), Rgb(0x05, 0xd9, 0xe8)]) { Roles = [ThemeRole.Primary, ThemeRole.Secondary] };
		var shaded = new Shaded(new TextBlock(MarkupText.Plain("Room Zero")).Bordered(), gradient) { Flow = GradientFlow.Diagonal, Target = GradientTarget.Borders };
		var box = BlockLayout.Build(shaded, 20);
		if (!ThemePalette.TryParse(theme, out var palette, out _)) throw new InvalidOperationException($"{theme} does not read");
		var primary = palette![ThemeRole.Primary]!.Value.Resolved;

		var themed = Render(box, new ProtocolCapabilities(SupportsAnsi: true), AllColour with { Theme = theme });
		var unthemed = Render(box, new ProtocolCapabilities(SupportsAnsi: true), AllColour);

		await Assert.That(themed).Contains($"38;2;{primary.R};{primary.G};{primary.B}m").And.DoesNotContain("38;2;255;43;214m");
		await Assert.That(unthemed).Contains("38;2;255;43;214m");
	}

	/// <summary>gradient() on text that is not a layout: its tone stops follow the reader's theme too.</summary>
	[Test]
	[Arguments("nord")]
	[Arguments("terminal")]
	public async Task AGradientsToneStops_OnPlainText_AreDrawnInTheReadersTheme(string theme)
	{
		IColorMarkup Rgb(byte r, byte g, byte b) => AnsiMarkup.Create(foreground: new AnsiColor.Rgb(r, g, b));
		var gradient = new ColorGradient([Rgb(0xff, 0x2b, 0xd6), Rgb(0x05, 0xd9, 0xe8)]) { Roles = [ThemeRole.Primary, ThemeRole.Error] };
		var text = gradient.Shade(MarkupText.Plain("The quick brown fox"));
		if (!ThemePalette.TryParse(theme, out var palette, out _)) throw new InvalidOperationException($"{theme} does not read");
		var (primary, error) = (palette![ThemeRole.Primary]!.Value.Resolved, palette[ThemeRole.Error]!.Value.Resolved);

		var themed = Render(text, new ProtocolCapabilities(SupportsAnsi: true), AllColour with { Theme = theme });
		var unthemed = Render(text, new ProtocolCapabilities(SupportsAnsi: true), AllColour);

		await Assert.That(themed).Contains($"38;2;{primary.R};{primary.G};{primary.B}mT").And.Contains($"38;2;{error.R};{error.G};{error.B}mx");
		await Assert.That(unthemed).Contains("38;2;255;43;214mT").And.Contains("38;2;5;217;232mx");
	}

	[Test]
	[Arguments(OutputFormat.Ansi)]
	[Arguments(OutputFormat.Pueblo)]
	[Arguments(OutputFormat.Mxp)]
	public async Task ATone_SendsNoTag(OutputFormat format)
	{
		var rendered = Render(ToneMarkup.Build(ThemeRole.Muted, MarkupText.Plain("<OOC> brb"), ThemeColor.Standard(8)),
			new ProtocolCapabilities(SupportsAnsi: true, Format: format), AllColour);

		await Assert.That(rendered).DoesNotContain("span").And.DoesNotContain("tone-");
		await Assert.That(StripAnsi(rendered)).Contains("brb");
	}

	/// <summary>A notice() as it reaches the renderer: its lead, then the message.</summary>
	private static MarkupText Notice(string? word, string message) =>
		MarkupText.Concat([NoticeMarkup.Build(MarkupText.Plain("JOBS"), word, BoldRed), MarkupText.Space, MarkupText.Plain(message)]);

	[Test]
	[Arguments("Error", "There is no job 12.", "JOBS error: There is no job 12.")]
	[Arguments(null, "Job 12 is due Friday.", "JOBS: Job 12 is due Friday.")]
	public async Task ANotice_ReadsWithoutBracketsForAScreenReader(string? word, string message, string spoken)
		=> await Assert.That(StripAnsi(Render(Notice(word, message), new ProtocolCapabilities(ScreenReader: true), null))).IsEqualTo(spoken);

	[Test]
	[Arguments(OutputFormat.Ansi)]
	[Arguments(OutputFormat.Pueblo)]
	[Arguments(OutputFormat.Mxp)]
	public async Task ANotice_KeepsItsBracketsAndDropsItsTags(OutputFormat format)
	{
		var rendered = StripAnsi(Render(Notice("Error", "There is no job 12."), new ProtocolCapabilities(SupportsAnsi: true, Format: format), AllColour));

		await Assert.That(rendered).Contains("[JOBS] Error: There is no job 12.");
		await Assert.That(rendered).DoesNotContain("span").And.DoesNotContain("aria-hidden");
	}

	/// <summary>A callout() as it reaches the renderer: laid out, its icon beside its kind.</summary>
	private static MarkupText ACallout() =>
		BlockLayout.Build(CalloutMarkup.Build(SharpMUSH.Library.Services.WikiCalloutKind.Warning, MarkupText.Plain("Combat zone"), new TextBlock(MarkupText.Plain("Poses are logged.")), null), 40);

	/// <summary>A card() with a background, as it reaches the renderer.</summary>
	private static MarkupText ATintedCard()
	{
		ToneMarkup.TryParse("info", out var tone);
		return BlockLayout.Build(new Card(MarkupText.Plain("Hi")) { Background = ToneMarkup.Tint(tone, new ThemeColor(new RgbColor(40, 120, 220), null)) }, 30);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ACardsTint_ReachesA256ColourClientWithOrWithoutUtf8(bool utf8)
	{
		var sent = Render(ATintedCard(), new ProtocolCapabilities(SupportsAnsi: true, SupportsXterm256: true, SupportsUtf8: utf8, ColorStylePin: ColorStyles.Xterm256), AllColour);

		await Assert.That(sent).Contains("\e[48;5;");
	}

	[Test]
	public async Task ACardsTint_ReachesATruecolourClient()
	{
		var sent = Render(ATintedCard(), new ProtocolCapabilities(SupportsAnsi: true, SupportsXterm256: true, ColorStylePin: ColorStyles.Truecolor), AllColour);

		await Assert.That(sent).Contains("\e[48;2;");
	}

	[Test]
	public async Task ACardsTint_IsLeftOffForASixteenColourClient()
	{
		var sent = Render(ATintedCard(), new ProtocolCapabilities(SupportsAnsi: true, ColorStylePin: ColorStyles.SixteenColor), AllColour);

		await Assert.That(sent).DoesNotMatch(new Regex(@"\e\[[0-9;]*(4[0-7]|10[0-7])m"));
		await Assert.That(StripAnsi(sent)).Contains("Hi");
	}

	[Test]
	public async Task ACallout_ReadsWithoutItsIconForAScreenReader()
	{
		var heard = StripAnsi(Render(ACallout(), new ProtocolCapabilities(ScreenReader: true, Width: 78), null));

		var warning = heard.Split('\n').Single(line => line.Contains("Combat zone", StringComparison.Ordinal));

		await Assert.That(warning.Trim()).StartsWith("Warning: Combat zone");
		await Assert.That(heard).DoesNotContain("\u26a0");
		await Assert.That(heard).DoesNotContain("\u2503");
	}

	[Test]
	[Arguments(OutputFormat.Ansi)]
	[Arguments(OutputFormat.Pueblo)]
	[Arguments(OutputFormat.Mxp)]
	public async Task ACallout_KeepsItsIconOnTelnetAndDropsItsTags(OutputFormat format)
	{
		var rendered = StripAnsi(Render(ACallout(), new ProtocolCapabilities(SupportsAnsi: true, Format: format), AllColour));

		await Assert.That(rendered).Contains("\u26a0 Warning: Combat zone");
		await Assert.That(rendered).DoesNotContain("span").And.DoesNotContain("aria-hidden");
	}

	/// <summary>A badge() in a table, as it reaches the renderer: the table laid out with the badge in a cell.</summary>
	private static MarkupText BadgeInATable() =>
		BlockLayout.Build(new Table([new TableColumn(MarkupText.Plain("Name")), new TableColumn(MarkupText.Plain("Status"))],
			[[new TextBlock(MarkupText.Plain("Raya")), new TextBlock(NoticeMarkup.BuildBadge(MarkupText.Plain("Online"), BoldRed))]]), 30, fluid: true);

	[Test]
	[Arguments(OutputFormat.Ansi, true)]
	[Arguments(OutputFormat.Pueblo, true)]
	[Arguments(OutputFormat.Mxp, true)]
	[Arguments(OutputFormat.Ansi, false)]
	[Arguments(OutputFormat.Pueblo, false)]
	public async Task ABadgeInALayout_KeepsItsBracketsAndDropsItsTags(OutputFormat format, bool utf8)
	{
		var rendered = StripAnsi(Render(BadgeInATable(), new ProtocolCapabilities(SupportsAnsi: true, SupportsUtf8: utf8, Format: format), AllColour));

		await Assert.That(rendered).Contains("[Online]");
		await Assert.That(rendered).DoesNotContain("span").And.DoesNotContain("badge");
	}

	[Test]
	public async Task ABadgeInALayout_ReadsWithoutBracketsForAScreenReader()
	{
		var heard = StripAnsi(Render(BadgeInATable(), new ProtocolCapabilities(ScreenReader: true, Width: 78), null));

		await Assert.That(heard).Contains("Status: Online").And.DoesNotContain("[Online]").And.DoesNotContain("\u2500");
	}

	[Test]
	public async Task ANotice_KeepsItsColourForAScreenReaderThatAsksForIt()
		=> await Assert.That(Render(Notice("Error", "x"), new ProtocolCapabilities(ScreenReader: true, ColorStylePin: ColorStyles.SixteenColor), null))
			.StartsWith("\u001b[");

	/// <summary>
	/// A notice written in C# (the scene plugin's) reads as notice()'s does, and its lead is a tone, so each
	/// reader gets it in their own theme's warning colour.
	/// </summary>
	[Test]
	public async Task ANoticeWrittenInCSharp_ReadsLikeNoticeAndTakesTheReadersTheme()
	{
		var notice = NoticeMarkup.Message("SCENE", "No scene '9'.", NoticeKind.Warn);
		var plain = Render(notice, new ProtocolCapabilities(SupportsAnsi: true), AllColour);
		var themed = Render(notice, new ProtocolCapabilities(SupportsAnsi: true), AllColour with { Theme = "fantasy" });

		await Assert.That(StripAnsi(plain)).IsEqualTo("[SCENE] Warning: No scene '9'.");
		await Assert.That(StripAnsi(themed)).IsEqualTo("[SCENE] Warning: No scene '9'.");
		await Assert.That(themed).IsNotEqualTo(plain);
		await Assert.That(plain).DoesNotContain("span");
		await Assert.That(StripAnsi(Render(notice, new ProtocolCapabilities(ScreenReader: true), null)))
			.IsEqualTo("SCENE warning: No scene '9'.");
	}

	[Test]
	public async Task ThePortal_KeepsANoticesBracketsFromItsScreenReader()
		=> await Assert.That(TagwrapPolicy.Portal.TryCreate("span", "aria-hidden=\"true\"", out var tag) ? tag.Attributes : null)
			.IsEqualTo("aria-hidden=\"true\"");

	[Test]
	public async Task ThePortal_KeepsACommandMenusChoices()
	{
		var portal = MarkupRegistry.Empty.WithAnsi().WithHtml(TagwrapPolicy.Portal);
		var menu = MarkupText.Wrap(
			new CommandMenuMarkup([new("Look at Wren", "look Wren"), new("Page Wren", "page Wren=Evening!")]),
			MarkupText.Plain("Wren"));

		var html = menu.Render(MarkupFormat.Html, portal);

		await Assert.That(html).Contains("class=\"ms-menu\"");
		await Assert.That(html).Contains("data-commands=");
		await Assert.That(html).Contains("look Wren");
		await Assert.That(html).Contains("tabindex=\"0\"");
	}

	[Test]
	public async Task ThePortal_KeepsAnAlignedPicturesAddress()
	{
		var portal = MarkupRegistry.Empty.WithAnsi().WithHtml(TagwrapPolicy.Portal);
		var picture = MarkupText.Image("https://example.com/map.png", "A map", align: ImageAlign.Left);

		var html = picture.Render(MarkupFormat.Html, portal);

		await Assert.That(html).Contains("src=\"https://example.com/map.png\"");
		await Assert.That(html).Contains("data-align=\"left\"");
	}

	[Test]
	public async Task Tagwrap_StillRefusesTheMenusAttributes()
		=> await Assert.That(TagwrapPolicy.Wrap("span", "data-commands=\"[]\"")?.Attributes).IsNull();
}
