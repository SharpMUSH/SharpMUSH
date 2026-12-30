using System.Collections.Frozen;
using MarkupString;
using MarkupString.Ansi;
using MarkupString.Html;

namespace SharpMUSH.Library.Markup;

/// <summary>
/// Text coloured by a theme colour's name (<c>tone()</c>) rather than by a colour, so each reader sees it in
/// their own theme: a telnet reader in their <c>@theme</c>, a portal reader in their portal theme.
/// </summary>
/// <remarks>
/// The text is marked with a <c>span</c> whose class names the tone, <c>tone tone-info</c>, which the portal
/// colours from its theme. Its <c>color</c> attribute holds what a reader without a theme is sent: the game's
/// <c>layout_theme</c> colour when it was written, or a standard colour. The rendering worker swaps the span for
/// the colour (<see cref="ForTelnet"/>), so a Pueblo or MXP client is never sent the tag.
/// </remarks>
public static class ToneMarkup
{
	private const string Prefix = "tone-";

	/// <summary>
	/// The tones by name: every theme colour that is painted on text under its own name, <c>highlight</c> painted
	/// behind the text, and <c>strong</c>, the foreground in bold.
	/// </summary>
	public static readonly FrozenDictionary<string, Tone> Tones = new Tone[]
	{
		new("foreground", ThemeRole.Foreground), new("strong", ThemeRole.Foreground, ThemePaint.Bold),
		new("primary", ThemeRole.Primary), new("secondary", ThemeRole.Secondary), new("tertiary", ThemeRole.Tertiary),
		new("muted", ThemeRole.Muted), new("subtle", ThemeRole.Subtle), new("link", ThemeRole.Link),
		new("highlight", ThemeRole.Highlight, ThemePaint.Background),
		new("success", ThemeRole.Success), new("warning", ThemeRole.Warning), new("error", ThemeRole.Error), new("info", ThemeRole.Info),
		new("red", ThemeRole.Red), new("orange", ThemeRole.Orange), new("yellow", ThemeRole.Yellow), new("green", ThemeRole.Green),
		new("cyan", ThemeRole.Cyan), new("blue", ThemeRole.Blue), new("purple", ThemeRole.Purple), new("pink", ThemeRole.Pink),
	}.ToFrozenDictionary(tone => tone.Name, StringComparer.OrdinalIgnoreCase);

	/// <summary>The tone <paramref name="name"/> names, ignoring case and surrounding spaces.</summary>
	public static bool TryParse(string name, out Tone tone) => Tones.TryGetValue(name.Trim(), out tone);

	/// <summary>The tone that paints <paramref name="role"/> on text under the role's own name.</summary>
	public static Tone Of(ThemeRole role) => Tones[ThemePalette.RoleName(role)];

	/// <summary>The standard colour a reader with no theme, in a game with none, is sent for <paramref name="role"/>.</summary>
	public static ThemeColor? Standard(ThemeRole role) => role switch
	{
		ThemeRole.Primary => ThemeColor.Standard(12),
		ThemeRole.Secondary => ThemeColor.Standard(13),
		ThemeRole.Tertiary => ThemeColor.Standard(3),
		ThemeRole.Muted or ThemeRole.Subtle or ThemeRole.Highlight => ThemeColor.Standard(8),
		ThemeRole.Success => ThemeColor.Standard(10),
		ThemeRole.Warning => ThemeColor.Standard(11),
		ThemeRole.Error => ThemeColor.Standard(9),
		ThemeRole.Info or ThemeRole.Cyan => ThemeColor.Standard(14),
		ThemeRole.Link => ThemeColor.Standard(6),
		ThemeRole.Red => ThemeColor.Standard(9),
		ThemeRole.Orange => ThemeColor.Standard(3),
		ThemeRole.Yellow => ThemeColor.Standard(11),
		ThemeRole.Green => ThemeColor.Standard(10),
		ThemeRole.Blue => ThemeColor.Standard(12),
		ThemeRole.Purple => ThemeColor.Standard(5),
		ThemeRole.Pink => ThemeColor.Standard(13),
		_ => null,
	};

	/// <summary><paramref name="text"/> in <paramref name="role"/>, sent as <paramref name="fallback"/> to a reader without a theme.</summary>
	public static MarkupText Build(ThemeRole role, MarkupText text, ThemeColor? fallback) => Build(Of(role), text, fallback);

	/// <summary><paramref name="text"/> in <paramref name="tone"/>, sent as <paramref name="fallback"/> to a reader without a theme.</summary>
	public static MarkupText Build(Tone tone, MarkupText text, ThemeColor? fallback) => MarkupText.Wrap(Colour(tone, fallback), text);

	/// <summary>The layer that paints what it covers in <paramref name="tone"/>, sent as <paramref name="fallback"/> to a reader without a theme.</summary>
	public static IMarkup Colour(Tone tone, ThemeColor? fallback) => fallback is { } colour
		? HtmlMarkup.Tag("span", new HtmlAttribute("class", $"tone {Prefix}{tone.Name}"), new HtmlAttribute("color", Write(colour)))
		: HtmlMarkup.Tag("span", new HtmlAttribute("class", $"tone {Prefix}{tone.Name}"));

	/// <summary>The class that marks a <c>strong</c> tone in a table's heading (<see cref="InHeading"/>).</summary>
	private const string HeadingClass = "tone-heading";

	/// <summary>
	/// <paramref name="heading"/>, a table's heading, with each <c>strong</c> tone in it marked as a heading's: a theme
	/// that gives headings a colour of their own (<see cref="ThemeRole.Heading"/>) paints it in that, any other as it
	/// paints <c>strong</c>. A reader without a theme is sent <paramref name="fallback"/>, the game's own heading colour,
	/// or the tone's where there is none. The portal's stylesheets see the class <c>tone-heading</c>.
	/// </summary>
	public static MarkupText InHeading(MarkupText heading, ThemeColor? fallback)
	{
		if (heading.Runs.IsDefaultOrEmpty || !heading.Runs.Any(run => run.Markups.Any(IsStrong))) return heading;
		return Rerun(heading, run => MarkupText.Wrap(
			MarkupSet.Of(run.Markups.Select(markup => markup is HtmlMarkup span && IsStrong(span) ? AsHeading(span, fallback) : markup)),
			heading.Text.Substring(run.Start, run.Length)));
	}

	private static bool IsStrong(IMarkup markup) => markup is HtmlMarkup { TagName: "span" } span && ToneOf(span) is { Name: "strong" };

	private static HtmlMarkup AsHeading(HtmlMarkup span, ThemeColor? fallback) => (fallback is { } own ? Write(own) : Attribute(span, "color")) is { } colour
		? HtmlMarkup.Tag("span", new HtmlAttribute("class", $"tone {Prefix}strong {HeadingClass}"), new HtmlAttribute("color", colour))
		: HtmlMarkup.Tag("span", new HtmlAttribute("class", $"tone {Prefix}strong {HeadingClass}"));

	/// <summary>The class that marks a tone painted as a soft tint behind a whole block (<see cref="Tint"/>).</summary>
	private const string TintClass = "tone-tint";

	/// <summary>How much of a tint is the tone's colour; the rest is the reader's background.</summary>
	private const double TintStrength = 0.22;

	/// <summary>
	/// A layer that paints <paramref name="tone"/>'s colour as a soft tint behind what it covers, as <c>card()</c>'s
	/// <c>background</c> does: the colour mixed into the reader's background, sent as <paramref name="fallback"/> to a
	/// reader without a theme. The portal tints the panel it wraps from the tone's colour.
	/// </summary>
	public static IMarkup Tint(Tone tone, ThemeColor? fallback) => fallback is { } colour
		? HtmlMarkup.Tag("span", new HtmlAttribute("class", $"tone {Prefix}{tone.Name} {TintClass}"), new HtmlAttribute("color", Write(colour)))
		: HtmlMarkup.Tag("span", new HtmlAttribute("class", $"tone {Prefix}{tone.Name} {TintClass}"));

	/// <summary>
	/// <paramref name="colour"/> mixed into the reader's theme's <paramref name="background"/>, or into black for a
	/// reader without one, the background a telnet client most often has.
	/// </summary>
	private static ThemeColor Tinted(ThemeColor colour, RgbColor? background)
	{
		var over = colour.Resolved;
		var under = background ?? new RgbColor(0, 0, 0);
		static byte Mix(byte top, byte bottom) => (byte)Math.Round(bottom + (top - bottom) * TintStrength);
		return new ThemeColor(new RgbColor(Mix(over.R, under.R), Mix(over.G, under.G), Mix(over.B, under.B)), null);
	}

	/// <summary>
	/// <paramref name="text"/> for a telnet client: each tone in <paramref name="palette"/>'s colour for it, or the
	/// colour written with it when the reader has no theme or the theme leaves that colour out; the span dropped
	/// either way. <c>strong</c> stays bold when there is no colour to send.
	/// </summary>
	public static MarkupText ForTelnet(MarkupText text, ThemePalette? palette) => ForTelnet(text, palette, tints: true);

	/// <summary>
	/// <see cref="ForTelnet(MarkupText, ThemePalette?)"/>, with each <see cref="Tint"/> dropped when
	/// <paramref name="tints"/> is false: a client with only the sixteen colours would get the nearest of them, too
	/// strong a colour to read text over.
	/// </summary>
	public static MarkupText ForTelnet(MarkupText text, ThemePalette? palette, bool tints)
	{
		if (text.Runs.IsDefaultOrEmpty || !text.Runs.Any(run => run.Markups.Any(IsTone))) return text;

		return Rerun(text, run => Rewrap(run.Markups, text.Text.Substring(run.Start, run.Length), palette, tints));
	}

	/// <summary><paramref name="text"/> with each of its runs drawn anew by <paramref name="draw"/>, and the plain text between them as it was.</summary>
	private static MarkupText Rerun(MarkupText text, Func<Run, MarkupText> draw)
	{
		var parts = new List<MarkupText>();
		var position = 0;
		foreach (var run in text.Runs)
		{
			if (run.Start > position) parts.Add(MarkupText.Plain(text.Text[position..run.Start]));
			parts.Add(draw(run));
			position = run.End;
		}
		if (position < text.Length) parts.Add(MarkupText.Plain(text.Text[position..]));
		return MarkupText.Concat(parts);
	}

	private static bool IsTone(IMarkup markup) => markup is HtmlMarkup { TagName: "span" } span && ToneOf(span) is not null;

	/// <summary>The name of the tone <paramref name="markup"/> paints, a tint or a colour; null for any other markup.</summary>
	public static string? NameOf(IMarkup? markup) => markup is HtmlMarkup { TagName: "span" } span ? ToneOf(span)?.Name : null;

	/// <summary>Whether <paramref name="span"/> is a <see cref="Tint"/>.</summary>
	private static bool IsTint(HtmlMarkup span) => HasClass(span, TintClass);

	private static bool HasClass(HtmlMarkup span, string name) =>
		Attribute(span, "class") is { } classes && classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(name);

	/// <summary>The tone a tone span names, or null for any other span.</summary>
	private static Tone? ToneOf(HtmlMarkup span) =>
		Attribute(span, "class") is { } classes
		&& classes.Split(' ', StringSplitOptions.RemoveEmptyEntries) is var names
		&& names.Contains("tone")
		&& names.FirstOrDefault(n => n.StartsWith(Prefix, StringComparison.Ordinal)) is { } named
		&& TryParse(named[Prefix.Length..], out var tone)
			? tone
			: null;

	private static string? Attribute(HtmlMarkup span, string name) =>
		HtmlMarkup.TryParseAttributes(span.Attributes, out var attributes)
			? attributes.Where(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)).Select(a => a.Value).FirstOrDefault()
			: null;

	/// <summary><paramref name="text"/> under a run's markups, each tone span replaced by its colour.</summary>
	private static MarkupText Rewrap(MarkupSet markups, string text, ThemePalette? palette, bool tints)
	{
		var kept = new List<IMarkup>();
		foreach (var markup in markups)
		{
			if (markup is HtmlMarkup { TagName: "span" } span && ToneOf(span) is { } tone)
			{
				var colour = (HasClass(span, HeadingClass) ? palette?[ThemeRole.Heading] : null) ?? palette?[tone.Role] ?? Read(Attribute(span, "color"));
				if (IsTint(span))
				{
					if (tints && colour is { } tint) kept.Add(AnsiTheme.Paint(Tinted(tint, palette?.BackgroundColor), ThemePaint.Background));
					continue;
				}
				if (colour is { } painted) kept.Add(AnsiTheme.Paint(painted, tone.Paint));
				else if (tone.Paint == ThemePaint.Bold) kept.Add(AnsiMarkup.Create(bold: true));
				continue;
			}
			kept.Add(markup);
		}
		return kept.Count == 0 ? MarkupText.Plain(text) : MarkupText.Wrap(MarkupSet.Of(kept), text);
	}

	/// <summary>A colour as the <c>color</c> attribute keeps it: <c>#rrggbb</c>, or a standard colour's number.</summary>
	private static string Write(ThemeColor colour) =>
		colour.Rgb is { } rgb ? rgb.ToHex() : (colour.Slot ?? 7).ToString(System.Globalization.CultureInfo.InvariantCulture);

	private static ThemeColor? Read(string? written) =>
		written is null ? null
		: ColorMath.TryParseHex(written, out var rgb) ? ThemeColor.Of(rgb)
		: int.TryParse(written, out var slot) && slot is >= 0 and <= 15 ? ThemeColor.Standard(slot)
		: null;
}

/// <summary>A name <c>tone()</c> takes: the theme colour it paints and how, on the text, in bold or behind it.</summary>
/// <param name="Name">The name, as <c>tone()</c> and the portal's <c>tone-*</c> class write it.</param>
/// <param name="Role">The theme colour.</param>
/// <param name="Paint">How it is painted.</param>
public readonly record struct Tone(string Name, ThemeRole Role, ThemePaint Paint = ThemePaint.Text);
