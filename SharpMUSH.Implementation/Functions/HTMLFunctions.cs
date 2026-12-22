using SharpMUSH.Library.Authorization;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	/// <summary>
	/// PennMUSH's html(), tag() and endtag() write one end of a tag each. Markup here is a span over the
	/// text it covers, which has no half-open form, and a tag written into the text as characters is
	/// escaped like any other &lt; — so all three point at <c>tagwrap()</c>.
	/// </summary>
	[SharpFunction(Name = "html", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly, ParameterNames = ["tag", "text..."])]
	public ValueTask<CallState> HTML(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult<CallState>(ErrorMessages.Returns.UseTagwrapInstead);

	[SharpFunction(Name = "tag", MinArgs = 1, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular, ParameterNames = ["tagname", "content", "attributes"])]
	public ValueTask<CallState> Tag(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult<CallState>(ErrorMessages.Returns.UseTagwrapInstead);

	[SharpFunction(Name = "endtag", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular, ParameterNames = ["tagname"])]
	public ValueTask<CallState> EndTag(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult<CallState>(ErrorMessages.Returns.UseTagwrapInstead);

	/// <summary>
	/// <c>tagwrap(&lt;name&gt;[, &lt;parameters&gt;], &lt;string&gt;)</c> — the wrapped STRING is the last
	/// argument, with the optional tag parameters in the middle (<c>help tagwrap</c>, and PennMUSH).
	///
	/// <para>The tag is markup on the string, not text in it, as PennMUSH's is (<c>safe_tag_wrap</c>,
	/// <c>src/markup.c</c>): a Pueblo, MXP or portal client receives it as a tag, every other client the
	/// string alone, and <c>strlen()</c> counts only the string. Written into the text instead, the
	/// renderer escapes it like any other &lt; and every client shows it literally.</para>
	///
	/// <para><see cref="TagwrapPolicy"/> is the gate: without Send_OOB, only PennMUSH's tags and only
	/// parameters a browser cannot be made to run.</para>
	/// </summary>
	[SharpFunction(Name = "tagwrap", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["tag", "parameters", "content"])]
	public async ValueTask<CallState> TagWrap(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var tagName = args["0"].Message.ToPlainText().Trim();
		var hasParameters = args.Count > 2;
		var content = args[hasParameters ? "2" : "1"].Message;
		var parameters = hasParameters ? args["1"].Message.ToPlainText().Trim() : string.Empty;

		if (!HtmlMarkup.IsValidTagName(tagName))
		{
			return new CallState(ErrorMessages.Returns.InvalidTagName);
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await CanSendOob(executor))
		{
			return new CallState(MarkupText.Wrap(
				HtmlMarkup.Create(tagName, parameters.Length == 0 ? null : parameters), content));
		}

		return TagwrapPolicy.Wrap(tagName, parameters) is { } markup
			? new CallState(MarkupText.Wrap(markup, content))
			: PermissionRefusal.Tag(tagName).Return;
	}

	/// <summary>
	/// <c>cmdlink(&lt;string&gt;, &lt;command&gt;[, &lt;hint&gt;])</c> — SharpMUSH's own: &lt;string&gt;
	/// as a link that runs &lt;command&gt; when clicked. Pueblo and MXP write a command link differently
	/// (<c>&lt;A XCH_CMD&gt;</c> against <c>&lt;SEND HREF&gt;</c>), so softcode cannot write one with
	/// <c>tagwrap()</c> that serves both; this names the link and each client's renderer writes it in
	/// that client's dialect, or as the bare string for a client with none. The hint, the command when
	/// not given, is the tooltip. Open to everyone, unlike PennMUSH's <c>XCH_CMD</c> and <c>tagwrap()</c>'s
	/// SEND and XCH_CMD parameters, which need Send_OOB: a click only sends what the reader could type.
	/// <c>@function/restrict</c> can close it.
	/// </summary>
	[SharpFunction(Name = "cmdlink", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["string", "command", "hint"])]
	public async ValueTask<CallState> CmdLink(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var text = args["0"].Message;
		var command = args["1"].Message.ToPlainText();
		var hint = ArgHelpers.NoParseDefaultNoParseArgument(args, 2, string.Empty).ToPlainText();

		if (string.IsNullOrWhiteSpace(command))
		{
			return new CallState(text);
		}

		// A client sends the command as it stands, and a line break in it would send a second line.
		if (command.Any(char.IsControl))
		{
			return new CallState(ErrorMessages.Returns.InvalidArgument);
		}

		return new CallState(MarkupText.Wrap(
			Ansi.Create(linkUrl: command, linkKind: LinkKind.Command, linkText: hint.Length > 0 ? hint : command),
			text));
	}

	/// <summary>
	/// <c>cmdmenu(&lt;string&gt;, &lt;command&gt;, &lt;label&gt;[, &lt;command&gt;, &lt;label&gt;...])</c> — SharpMUSH's own:
	/// &lt;string&gt; as a menu of commands, each followed by its label. A click runs the first; a client with menus
	/// (MXP's right-click, the web portal) offers each by its label, the command when there is none. Pueblo, which has
	/// no menus, gets a link to the first. Open to everyone, as <c>cmdlink()</c> is: a choice only sends what the
	/// reader could type.
	/// </summary>
	[SharpFunction(Name = "cmdmenu", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular,
		ParameterNames = ["string", "command...|label..."])]
	public ValueTask<CallState> CmdMenu(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var pairs = args.Values.Skip(1).Select(arg => arg.Message.ToPlainText()).ToArray();
		var commands = pairs.Where((_, index) => index % 2 == 0).ToArray();
		var labels = pairs.Where((_, index) => index % 2 == 1).ToArray();
		return ValueTask.FromResult(Menu(args["0"].Message, commands, labels, string.Empty));
	}

	/// <summary>
	/// <c>lcmdmenu(&lt;string&gt;, &lt;commands&gt;[, &lt;labels&gt;[, &lt;hint&gt;]])</c> — <c>cmdmenu()</c> from two
	/// lists, <c>|</c>-separated, a label at each command's place, and a tooltip.
	/// </summary>
	[SharpFunction(Name = "lcmdmenu", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular,
		ParameterNames = ["string", "commands", "labels", "hint"])]
	public ValueTask<CallState> LCmdMenu(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var commands = args["1"].Message.ToPlainText().Split('|');
		var labels = ArgHelpers.NoParseDefaultNoParseArgument(args, 2, string.Empty).ToPlainText().Split('|');
		var hint = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, string.Empty).ToPlainText();
		return ValueTask.FromResult(Menu(args["0"].Message, commands, labels, hint));
	}

	private static CallState Menu(MString text, string[] commands, string[] labels, string hint) =>
		MenuChoices.From(commands, labels) switch
		{
			[] => new CallState(text),
			{ Length: > MenuChoices.Limit } => new CallState(ErrorMessages.Returns.TooManyChoices),
			var choices when choices.Any(choice => choice.Command.Any(char.IsControl)) => new CallState(ErrorMessages.Returns.InvalidArgument),
			var choices => new CallState(MarkupText.Wrap(new CommandMenuMarkup(choices, hint.Length > 0 ? hint : null), text))
		};

	/// <summary>
	/// The Send_OOB power's permission. The functions that only send markup a client acts on declare it with
	/// <see cref="PortalPermission.GameWizard"/> as their <see cref="SharpFunctionAttribute.Restrict"/> grants, so
	/// <c>@function/restrict</c> can change who may call them.
	/// </summary>
	private const string SendOob = "game.send_oob";

	/// <summary>The Send_Image power's permission, which <c>image()</c> also takes.</summary>
	private const string SendImage = "game.send_image";

	private static readonly string[] OobScopes = [PortalPermission.GameWizard, SendOob];

	/// <summary>PennMUSH's <c>Can_Send_OOB</c> (<c>hdrs/mushdb.h</c>).</summary>
	private static async ValueTask<bool> CanSendOob(AnySharpObject executor)
		=> await executor.IsWizard() || await executor.HasPower("Send_OOB");

	/// <summary>
	/// Whether <paramref name="executor"/> may show a picture (<c>image()</c>, <c>figure()</c>, a Markdown
	/// image): <see cref="CanSendOob"/>, or the Send_Image power on its own, which the approved role holds.
	/// </summary>
	private static async ValueTask<bool> CanSendImage(AnySharpObject executor)
		=> await CanSendOob(executor) || await executor.HasPower("Send_Image");

	/// <summary>
	/// <c>wshtml(&lt;html&gt;)</c> — an HTML fragment as markup (<see cref="HtmlFragment"/>): text nodes
	/// become the text, each element a layer over what it encloses. It sends nothing; the value is for
	/// whatever emits it, and every client reads it the way it reads <c>tagwrap()</c> output. Each element
	/// is held to the same gate: anything well-formed with Send_OOB, <see cref="TagwrapPolicy"/> without.
	///
	/// <para>What is malformed is repaired the way a browser repairs it, not refused.</para>
	///
	/// <para>PennMUSH's <c>wshtml(&lt;html&gt;, &lt;default&gt;)</c> carries a second, plain-text reading
	/// because its buffer holds raw bytes and cannot degrade a tag on its own. Markup can, so the second
	/// argument has no counterpart: the fragment's own text is what a client without HTML sees. It is
	/// still accepted (PennMUSH's arity, <c>src/function.c</c>) so imported softcode that passes one runs
	/// instead of erroring, and is evaluated like any other argument but not used (#1282).</para>
	/// </summary>
	[SharpFunction(Name = "wshtml", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, ParameterNames = ["html", "default"])]
	public async ValueTask<CallState> WsHtml(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var html = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var privileged = await CanSendOob(await parser.CurrentState.KnownExecutorObject(Mediator));

		return HtmlFragment.Parse(html, privileged ? AnyElement : TagwrapPolicy.Wrap) switch
		{
			MString markup => new CallState(markup),
			Error<string> error => new CallState(error.Value),
		};
	}

	/// <summary>
	/// <c>wsjson(&lt;json&gt;[, &lt;default&gt;])</c> — PennMUSH's: embeds <paramref name="json"/> in the text for a
	/// WebSocket connection, and <c>&lt;default&gt;</c> for every other reader (<see cref="WebSocketData"/>). It
	/// sends nothing itself; whatever emits the value splits it per connection, and a WebSocket connection is sent
	/// the JSON on the path <c>oob()</c> uses, as <c>{"type":"json","data":…}</c>: PennMUSH's JSON channel. The JSON is not checked, as
	/// PennMUSH does not check it; text that does not parse arrives as a JSON string. Gated as PennMUSH gates it,
	/// by Pueblo_Send, which is Send_OOB here.
	/// </summary>
	[SharpFunction(Name = "wsjson", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob], ParameterNames = ["json", "default"])]
	public ValueTask<CallState> WsJson(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var json = args["0"].Message.ToPlainText();
		var fallback = args.TryGetValue("1", out var alt) ? alt.Message : MarkupText.Empty;
		return ValueTask.FromResult(new CallState(WebSocketData.Build(json, fallback)));
	}

	/// <summary>
	/// The Send_OOB reading of an element: any tag, every attribute, re-encoded the way
	/// <see cref="TagwrapPolicy.Wrap(string, IReadOnlyList{HtmlAttribute})"/> re-encodes the ones it keeps.
	/// </summary>
	private static HtmlMarkup AnyElement(string tagName, IReadOnlyList<HtmlAttribute> attributes)
		=> HtmlMarkup.Tag(tagName, [.. attributes]);

	/// <summary>
	/// <c>sound(&lt;file&gt;[, &lt;volume&gt;[, &lt;repeats&gt;]])</c> — plays a sound effect. The file is
	/// one the client resolves against the game's own sound directory, or an absolute address.
	///
	/// <para>It is one object, and every client is told about it in its own way: MXP gets
	/// <c>&lt;SOUND&gt;</c>, Pueblo <c>&lt;img xch_sound&gt;</c>, the portal an <c>&lt;audio&gt;</c> the page
	/// decides whether to play, and a terminal nothing at all. Nothing is left in the plain text either,
	/// so a listen pattern never sees it.</para>
	///
	/// <para><paramref name="volume"/> is 0 to 100, and <c>repeats</c> is how many times to play it or
	/// <c>-1</c> for until it is stopped. Gated as <c>tagwrap()</c> is: a sound makes a client fetch and
	/// play a file.</para>
	/// </summary>
	[SharpFunction(Name = "sound", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob], ParameterNames = ["file", "volume", "repeats"])]
	public ValueTask<CallState> Sound(IMUSHCodeParser parser, SharpFunctionAttribute _2) => PlayAsync(parser, music: false);

	/// <summary>
	/// <c>music(&lt;file&gt;[, &lt;volume&gt;[, &lt;repeats&gt;]])</c> — as <c>sound()</c>, for background
	/// music: one piece plays at a time, and MXP has a channel of its own for it.
	/// </summary>
	[SharpFunction(Name = "music", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob], ParameterNames = ["file", "volume", "repeats"])]
	public ValueTask<CallState> Music(IMUSHCodeParser parser, SharpFunctionAttribute _2) => PlayAsync(parser, music: true);

	private async ValueTask<CallState> PlayAsync(IMUSHCodeParser parser, bool music)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var file = args["0"].Message.ToPlainText().Trim();

		if (file.Length == 0 || file.Any(char.IsControl))
		{
			return new CallState(ErrorMessages.Returns.InvalidArgument);
		}

		int? volume = null;
		if (args.TryGetValue("1", out var volumeArg) && volumeArg.Message.ToPlainText().Trim() is { Length: > 0 } volumeText)
		{
			if (!int.TryParse(volumeText, out var parsed) || parsed is < 0 or > 100)
			{
				return new CallState(ErrorMessages.Returns.OutOfRange);
			}

			volume = parsed;
		}

		int? repeats = null;
		if (args.TryGetValue("2", out var repeatsArg) && repeatsArg.Message.ToPlainText().Trim() is { Length: > 0 } repeatsText)
		{
			if (!int.TryParse(repeatsText, out var parsed) || parsed == 0 || parsed < MarkupString.SoundMarkup.Forever)
			{
				return new CallState(ErrorMessages.Returns.OutOfRange);
			}

			repeats = parsed;
		}

		return new CallState(music
			? MarkupText.Music(file, volume, repeats)
			: MarkupText.Sound(file, volume, repeats));
	}

	/// <summary>
	/// <c>stopsound([&lt;channel&gt;])</c> — silences what is playing: <c>effects</c>, <c>music</c>, or
	/// both when no channel is named.
	/// </summary>
	[SharpFunction(Name = "stopsound", MinArgs = 0, MaxArgs = 1, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob], ParameterNames = ["channel"])]
	public async ValueTask<CallState> StopSound(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var channel = args.TryGetValue("0", out var arg) ? arg.Message.ToPlainText().Trim() : string.Empty;

		return channel.ToLowerInvariant() switch
		{
			"" => new CallState(MarkupText.StopSound()),
			"effects" => new CallState(MarkupText.StopSound(SoundChannel.Effects)),
			"music" => new CallState(MarkupText.StopSound(SoundChannel.Music)),
			_ => new CallState(ErrorMessages.Returns.InvalidArgument),
		};
	}

	/// <summary>
	/// <c>image(&lt;address&gt;[, &lt;description&gt;[, &lt;width&gt;[, &lt;height&gt;[, &lt;align&gt;]]]])</c> — a picture,
	/// standing in its description for a client that shows none, or the address when no description is
	/// given. MXP gets <c>&lt;IMAGE&gt;</c>, Pueblo and the portal <c>&lt;img&gt;</c>, and a terminal the
	/// words — which is why the description is worth writing.
	///
	/// <para>Put it inside <c>cmdlink()</c> to make it a picture that runs a command. <c>&lt;align&gt;</c> is <c>left</c> or
	/// <c>right</c> to float it with the text after it beside it, or <c>top</c>, <c>middle</c> or <c>bottom</c> to set it in
	/// its line at that height. &lt;options&gt; takes <c>class</c> and <c>id</c>, names the portal's stylesheet finds it by.</para>
	/// </summary>
	[SharpFunction(Name = "image", MinArgs = 1, MaxArgs = 6, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob, SendImage], ParameterNames = ["address", "description", "width", "height", "align", "options"])]
	public async ValueTask<CallState> Image(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var address = args["0"].Message.ToPlainText().Trim();
		if (address.Length == 0 || address.Any(char.IsControl))
		{
			return new CallState(ErrorMessages.Returns.InvalidArgument);
		}

		var description = args.TryGetValue("1", out var descriptionArg) ? descriptionArg.Message.ToPlainText() : null;

		if (!TryPixels(args, "2", out var width) || !TryPixels(args, "3", out var height))
		{
			return new CallState(ErrorMessages.Returns.OutOfRange);
		}

		var alignName = args.TryGetValue("4", out var alignArg) ? alignArg.Message.ToPlainText().Trim() : string.Empty;
		ImageAlign? align = null;
		if (alignName.Length > 0)
		{
			if (!ImageAligns.TryGetValue(alignName, out var named)) return new CallState("#-1 INVALID ALIGNMENT");
			align = named;
		}

		if (ImageNamesSchema.Apply(args.TryGetValue("5", out var optionsArg) ? optionsArg.Message ?? MarkupText.Empty : MarkupText.Empty, PageName.None) is not PageName names)
		{
			return new CallState(ErrorMessages.Returns.InvalidArgument);
		}

		// A host image_hosts refuses is written as a client with no pictures shows it: the words.
		if (!ImageAllowed(address))
		{
			return new CallState(description is { Length: > 0 } ? description : address);
		}

		var picture = new ImageMarkup(address, description, width, height, align)
		{
			Classes = names.Classes.IsDefaultOrEmpty ? null : string.Join(' ', names.Classes),
			Id = names.Id,
		};
		return new CallState(MarkupText.Wrap(picture, MarkupText.Plain(description is { Length: > 0 } ? description : address)));
	}

	/// <summary>image()'s options: the <c>class</c> and <c>id</c> a page's stylesheet finds the picture by.</summary>
	private static OptionSchema<PageName> ImageNamesSchema { get; } = Naming(OptionSchema<PageName>.Empty, names => names, (_, names) => names);

	/// <summary>image()'s alignments by name.</summary>
	private static readonly IReadOnlyDictionary<string, ImageAlign> ImageAligns = new Dictionary<string, ImageAlign>(StringComparer.OrdinalIgnoreCase)
	{
		["left"] = ImageAlign.Left,
		["right"] = ImageAlign.Right,
		["top"] = ImageAlign.Top,
		["middle"] = ImageAlign.Middle,
		["bottom"] = ImageAlign.Bottom,
	};

	private static bool TryPixels(IReadOnlyDictionary<string, CallState> args, string key, out int? pixels)
	{
		pixels = null;
		if (!args.TryGetValue(key, out var arg) || arg.Message.ToPlainText().Trim() is not { Length: > 0 } text) return true;
		if (!int.TryParse(text, out var parsed) || parsed <= 0) return false;

		pixels = parsed;
		return true;
	}

	/// <summary>
	/// <c>pane(&lt;text&gt;, &lt;name&gt;[, &lt;title&gt;])</c> — sends the text to a pane of its own,
	/// opening it if the client has none by that name. A client with no panes shows the text where it
	/// is, which is why the text travels inside the markup rather than after it.
	/// </summary>
	[SharpFunction(Name = "pane", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob], ParameterNames = ["text", "name", "title"])]
	public async ValueTask<CallState> Pane(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var text = args["0"].Message;
		var name = args["1"].Message.ToPlainText().Trim();
		var title = args.TryGetValue("2", out var titleArg) ? titleArg.Message.ToPlainText().Trim() : null;

		if (name.Length == 0 || name.Any(char.IsControl))
		{
			return new CallState(ErrorMessages.Returns.InvalidArgument);
		}

		return new CallState(MarkupText.Pane(text, name, string.IsNullOrEmpty(title) ? null : title));
	}

	/// <summary>
	/// <c>preformat(&lt;text&gt;)</c> — says the text is laid out by its own spacing: a table, a map, a
	/// listing. A client reading the stream as HTML collapses runs of spaces and ignores every column
	/// width unless it is told, so anything drawn with <c>align()</c> or spaces of your own wants this
	/// around it. <c>align()</c>, <c>lalign()</c> and <c>table()</c> already say it for themselves.
	///
	/// <para>No permission gate: it changes how the text is laid out, not what the client fetches.</para>
	/// </summary>
	[SharpFunction(Name = "preformat", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular, ParameterNames = ["text"])]
	public ValueTask<CallState> Preformat(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult(new CallState(MarkupText.Preformatted(parser.CurrentState.ArgumentList[0].Message)));

	/// <summary>
	/// <c>clearscreen()</c> — clears what the player has been shown: <c>ESC[H ESC[2J</c> for a terminal,
	/// <c>&lt;xch_page clear&gt;</c> for Pueblo, and an element the portal acts on. MXP has no such
	/// instruction and is sent nothing.
	/// </summary>
	[SharpFunction(Name = "clearscreen", MinArgs = 0, MaxArgs = 0, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob])]
	public ValueTask<CallState> ClearScreen(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult(new CallState(MarkupText.ClearScreen()));

	/// <summary>
	/// <c>prefetch(&lt;address&gt;)</c> — asks the client to fetch something now that it will want soon.
	/// Pueblo and the portal act on it; every other client is sent nothing.
	/// </summary>
	[SharpFunction(Name = "prefetch", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob], ParameterNames = ["address"])]
	public async ValueTask<CallState> Prefetch(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var address = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();

		return address.Length == 0 || address.Any(char.IsControl)
			? new CallState(ErrorMessages.Returns.InvalidArgument)
			: new CallState(MarkupText.Prefetch(address));
	}

	/// <summary>
	/// <c>expirelinks([&lt;group&gt;])</c> — makes links already on the player's screen stop working:
	/// those in a named group, or every one. MXP acts on it; the portal is told, and a client with
	/// neither leaves its old links working.
	/// </summary>
	[SharpFunction(Name = "expirelinks", MinArgs = 0, MaxArgs = 1, Flags = FunctionFlags.Regular, Restrict = [PortalPermission.GameWizard, SendOob], ParameterNames = ["group"])]
	public async ValueTask<CallState> ExpireLinks(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var group = args.TryGetValue("0", out var arg) ? arg.Message.ToPlainText().Trim() : string.Empty;

		// A line break inside the group would end the <EXPIRE> tag early and leave the links working.
		if (group.Any(char.IsControl))
		{
			return new CallState(ErrorMessages.Returns.InvalidArgument);
		}

		return new CallState(MarkupText.ExpireLinks(group.Length == 0 ? null : group));
	}
}

/// <summary>
/// The choices <c>cmdmenu()</c> and <c>lcmdmenu()</c> make: one a non-empty command, each with the label at its place. Only spaces are
/// trimmed from a command, so a control character in one is still there for <c>cmdmenu()</c> to refuse.
/// </summary>
internal static class MenuChoices
{
	/// <summary>The most choices a menu carries; a client's popup is no place for more.</summary>
	public const int Limit = 20;

	public static CommandChoice[] From(string[] commands, string[] labels) =>
		commands
			.Select((command, index) => (Command: command.Trim(' '), Label: index < labels.Length ? labels[index].Trim() : string.Empty))
			.Where(choice => choice.Command.Length > 0)
			.Select(choice => new CommandChoice(choice.Label.Length > 0 ? choice.Label : choice.Command, choice.Command))
			.ToArray();
}

