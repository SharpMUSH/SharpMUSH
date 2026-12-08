using MarkupString;
using MarkupString.Ansi;
using MarkupString.Layout;

namespace SharpMUSH.Library.Markup;

/// <summary>The kinds of callout <c>callout()</c> draws.</summary>
public enum CalloutKind
{
	/// <summary>Something worth knowing, in the info colour.</summary>
	Note,
	/// <summary>A suggestion, in the success colour.</summary>
	Tip,
	/// <summary>Something not to miss, in purple.</summary>
	Important,
	/// <summary>A risk, in the warning colour.</summary>
	Warning,
	/// <summary>Harm or loss, in the error colour.</summary>
	Danger,
	/// <summary>Something kept between those who can read it, in pink.</summary>
	Secret,
}

/// <summary>
/// A callout: a title led by its kind's icon and word, and its contents, beside a bar in its kind's colour. A page
/// draws the bar as a coloured strip (a borderless <see cref="Frame"/> with a left side); a terminal draws it as
/// <c>┃</c> down the left, and a client without UTF-8 as <c>|</c>.
/// </summary>
public static class CalloutMarkup
{
	/// <summary>The bar down the left of a callout.</summary>
	public const string Bar = "┃";

	private static readonly AnsiMarkup Bold = AnsiMarkup.Create(bold: true);

	/// <summary>The kind <paramref name="name"/> names, ignoring case; <c>info</c> and <c>caution</c> are other names for note and warning.</summary>
	public static CalloutKind? Kind(string name) => name.Trim().ToLowerInvariant() switch
	{
		"note" or "info" => CalloutKind.Note,
		"tip" => CalloutKind.Tip,
		"important" => CalloutKind.Important,
		"warning" or "caution" => CalloutKind.Warning,
		"danger" => CalloutKind.Danger,
		"secret" => CalloutKind.Secret,
		_ => null,
	};

	/// <summary>The theme colour <paramref name="kind"/> is drawn in.</summary>
	public static ThemeRole Role(CalloutKind kind) => kind switch
	{
		CalloutKind.Tip => ThemeRole.Success,
		CalloutKind.Important => ThemeRole.Purple,
		CalloutKind.Warning => ThemeRole.Warning,
		CalloutKind.Danger => ThemeRole.Error,
		CalloutKind.Secret => ThemeRole.Pink,
		_ => ThemeRole.Info,
	};

	/// <summary>The icon <paramref name="kind"/>'s title starts with, and the character a client without UTF-8 is sent for it.</summary>
	public static (string Icon, string Ascii) Icon(CalloutKind kind) => kind switch
	{
		CalloutKind.Tip => ("✦", "*"),
		CalloutKind.Important => ("★", "!"),
		CalloutKind.Warning => ("⚠", "!"),
		CalloutKind.Danger => ("✖", "X"),
		CalloutKind.Secret => ("※", "#"),
		_ => ("ⓘ", "i"),
	};

	/// <summary>
	/// A callout of <paramref name="kind"/>: <c>⚠ Warning: Title</c> and <paramref name="body"/> beside the bar, in the
	/// kind's colour, sent as <paramref name="fallback"/> to a reader without a theme. The kind's word always leads the
	/// title, so a reader without colour still knows what it is. The icon is hidden from a screen reader, which hears
	/// the words alone.
	/// </summary>
	public static Block Build(CalloutKind kind, MarkupText title, Block? body, ThemeColor? fallback)
	{
		var (icon, ascii) = Icon(kind);
		var words = title.ToPlainText().Trim().Length == 0
			? MarkupText.Plain(kind.ToString())
			: MarkupText.Concat([MarkupText.Plain(kind + ": "), title]);
		var head = ToneMarkup.Build(Role(kind), MarkupText.Concat([
			MarkupText.Wrap(NoticeMarkup.Hidden, MarkupText.Concat([MarkupText.StandIn(MarkupText.Plain(icon), ascii), MarkupText.Space])),
			MarkupText.Wrap(Bold, words)]), fallback);
		var bar = ToneMarkup.Build(Role(kind), MarkupText.Plain(Bar), fallback);
		Block content = body is null ? new TextBlock(head) : new Stack([new TextBlock(head), body]);
		return new Frame(content) { Border = BorderStyle.None with { Left = bar } };
	}

	/// <summary>
	/// The kind, title and body of a callout <see cref="Build"/> made, for <c>decompose()</c>; null for any other
	/// frame. The title is read as plain text.
	/// </summary>
	public static CalloutParts? Read(Frame frame)
	{
		if (frame.Border is not { } border || border.Name != BorderStyle.None.Name || border.Left.ToPlainText() != Bar) return null;
		var (head, body) = frame.Body switch
		{
			TextBlock text => (text, (Block?)null),
			Stack { Children: [TextBlock text, var rest] } => (text, rest),
			_ => (null, null),
		};
		if (head is null) return null;

		var line = head.Content.ToPlainText();
		foreach (var kind in Enum.GetValues<CalloutKind>())
		{
			var lead = $"{Icon(kind).Icon} {kind}";
			if (line == lead) return new CalloutParts(kind, string.Empty, body);
			if (line.StartsWith(lead + ": ", StringComparison.Ordinal)) return new CalloutParts(kind, line[(lead.Length + 2)..], body);
		}
		return null;
	}
}

/// <summary>A callout's kind, title and body, as <see cref="CalloutMarkup.Read"/> finds them.</summary>
public sealed record CalloutParts(CalloutKind Kind, string Title, Block? Body);
