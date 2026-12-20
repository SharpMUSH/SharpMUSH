using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpMUSH.Library.Models.Portal;

/// <summary>
/// A theme's own stylesheet: CSS that staff write to change anything the colour and style choices do not reach. It is
/// laid after the theme's tokens, so it wins over them. Saving checks it (<see cref="Validate"/>): it may not load
/// anything from another site, run script, or close the <c>&lt;style&gt;</c> element it is written into. Colour tokens it
/// sets in <c>:root</c> count as the theme's own (<see cref="ColorOverrides"/>), so contrast is still checked.
/// </summary>
public static partial class ThemeStylesheet
{
	/// <summary>The longest stylesheet a theme may carry, in characters.</summary>
	public const int MaxLength = 64 * 1024;

	/// <summary>The image types a <c>data:</c> URL in a stylesheet may hold.</summary>
	public static readonly IReadOnlyList<string> DataImageTypes = ["png", "jpeg", "gif", "webp", "avif", "svg+xml"];

	/// <summary>A selector a stylesheet can rely on, the part of the portal it reaches, and the section it belongs in.</summary>
	public sealed record Hook(string Section, string Selector, string What);

	/// <summary>
	/// The parts of the portal a stylesheet can address, by section, in the order <see cref="Starter"/> writes them.
	/// Component classes are doubled (<c>.kit-card.kit-card</c>) because a component's own scoped rules carry an
	/// attribute as well as the class, and a rule here needs the same weight to win.
	/// </summary>
	public static readonly IReadOnlyList<Hook> Hooks =
	[
		new("Shell", ".phosphor-shell", "The whole page behind everything: background and texture."),
		new("Shell", ".phosphor-rail", "The icon rail on the far left."),
		new("Shell", ".phosphor-sidebar", "The main navigation sidebar."),
		new("Shell", ".phosphor-topbar", "The bar along the top of the page."),
		new("Shell", ".phosphor-pagebar", "A section's own sidebar (Wiki, Settings, Admin...)."),
		new("Shell", ".phosphor-main", "The page area to the right of the sidebars."),
		new("Shell", ".phosphor-bottomnav", "The tabs along the bottom on a phone."),
		new("Cards", ".kit-card.kit-card", "Every card: background, border, corners, shadow."),
		new("Cards", ".kit-card-head.kit-card-head", "A card's header row."),
		new("Cards", ".kit-card-title.kit-card-title", "A card's title."),
		new("Cards", ".kit-link-card.kit-link-card", "The linked cards on overview pages."),
		new("Page headers", ".kit-page-head.kit-page-head", "A page's header block."),
		new("Page headers", ".kit-page-kicker.kit-page-kicker", "The small line above a page title."),
		new("Page headers", ".kit-page-title.kit-page-title", "A page's title."),
		new("Page headers", ".kit-page-desc.kit-page-desc", "The line under a page title."),
		new("Content", ".wiki-content", "Rendered wiki pages."),
		new("Content", ".mush-help-md", "Rendered help."),
		new("Controls", ".mud-button-root", "Every button."),
		new("Controls", ".mud-input", "Text fields and selects."),
		new("Controls", ".mud-chip", "Chips and tags."),
		new("Controls", ".mud-table", "Tables."),
	];

	/// <summary>
	/// The custom properties <see cref="Starter"/> lists, by group, with what each does. A colour token's value comes
	/// from the theme; the rest come from it when it sets them and from <c>tokens.css</c> otherwise.
	/// </summary>
	public static readonly IReadOnlyList<(string Group, IReadOnlyList<(string Name, string What)> Properties)> Variables =
	[
		("Surfaces", [
			(ThemeTokens.Background, "The page."),
			(ThemeTokens.Surface, "Cards and panels."),
			(ThemeTokens.Surface2, "Raised rows and the current sidebar row."),
			(ThemeTokens.Surface3, "Sidebars and the top bar."),
			(ThemeTokens.Rail, "The icon rail."),
			("card-bg", "A card's background; may be a gradient or layered images."),
			(ThemeTokens.CardHead, "The band across the top of a card, behind its title. Optional; set, the title, text, links and buttons on it are worked out to read on it."),
			("card-head-bg", "The band's background layers; the card-head colour when that is set. May be a gradient or layered images over var(--card-head)."),
			("code-bg", "Code blocks, help examples and the softcode console."),
		]),
		("Text", [
			(ThemeTokens.Text, "Body text."),
			(ThemeTokens.TextDim, "Secondary text."),
			(ThemeTokens.TextFaint, "Hints and timestamps."),
			("rail-ink", "Icons on the icon rail; derived from secondary text so it reads on the rail."),
			("title-color", "Page and card titles."),
			("code-text", "Text in code blocks."),
			("card-title-ink", "A card's title; derived from body text so it reads on the card-head band when that is set."),
			("card-head-ink", "Secondary text and buttons on the card-head band; derived from secondary text."),
			("card-head-link", "Links on the card-head band; derived from the accent."),
			("kicker-ink", "The small line above a page title; hints' colour by default."),
		]),
		("Lines", [
			(ThemeTokens.Border, "Borders and table lines."),
			(ThemeTokens.BorderSoft, "Dividers."),
		]),
		("Accent", [
			(ThemeTokens.Accent, "Links, the current item, primary buttons. A character's own accent replaces it."),
			(ThemeTokens.Accent2, "The first decorative colour: drawings only, never text."),
			(ThemeTokens.Accent3, "The second decorative colour: drawings only, never text."),
			("accent-dim", "The accent's quieter shade."),
			("accent-on", "Text on an accent fill."),
			("rail-accent", "The accent on the icon rail; derived from the accent so it stands out from the rail."),
		]),
		("Status", [
			(ThemeTokens.Warn, "Unsaved and changed."),
			(ThemeTokens.LinkMissing, "Wiki links to pages that do not exist, and alerts."),
			("danger", "Deletes, denials and errors. Each status colour is optional; set in :root, it is where the portal's starts, moved until it reads."),
			("success", "Allows and results."),
			("info", "Notices."),
			("special", "Roles, forms and other marked kinds."),
			("secret", "Secret boxes on wiki pages."),
		]),
		("Syntax", [
			("syntax-command", "Softcode: $-command patterns."),
			("syntax-function", "Softcode: function names."),
			("syntax-substitution", "Softcode: %-substitutions."),
			("syntax-dbref", "Softcode: #dbrefs."),
			("syntax-reference", "Softcode: attribute references."),
			("syntax-at-command", "Softcode: @-commands."),
			("syntax-danger", "Softcode: risky code."),
			("syntax-string", "Help: inline code."),
			("syntax-link", "Help: links to other topics."),
			("syntax-heading", "Help: headings."),
			("syntax-emphasis", "Help: bold text."),
		]),
		("Shape", [
			("radius", "Small corners: buttons, inputs."),
			("radius-lg", "Large corners: menus, rail items."),
			("radius-card", "Cards and banners."),
			("radius-row", "Sidebar rows and tiles."),
			("card-border-style", "A card's border style."),
			("card-border-width", "A card's border width."),
			("card-shadow", "A card's shadow."),
			("button-fill", "Primary filled buttons' background, as a background value: a colour, gradients or pictures."),
			("button-ink", "The words on primary filled buttons."),
			("button-shadow", "Filled buttons' shadow and edge."),
			("elev-1", "The shadow a lifted card stands on."),
			("shadow", "The general raised shadow."),
		]),
		("Type", [
			("font-ui", "Body and controls."),
			("font-display", "Titles."),
			("font-mono", "The terminal and code."),
			("font-kicker", "The small uppercase labels over tiles, panels and fields."),
			("kicker-tracking", "Their letter spacing."),
			("font-title-weight", "Titles' weight."),
			("title-transform", "Titles' case: none or uppercase."),
			("title-tracking", "Titles' letter spacing."),
			("title-style", "Titles' style: normal or italic."),
		]),
		("Decoration", [
			("page-backdrop", "Background layers over the page, under everything (a scrim gradient over a picture, say); no colour."),
			("texture", "The page texture's gradient layers, over the background."),
			("texture-size", "Their background-size."),
			("texture-opacity", "How strongly the whole texture shows."),
			("texture-mask-text", "A drawing on the page filled with the text colour (a mask: url(/themes/drawings/...) and its size)."),
			("texture-mask-accent", "The same, filled with the accent. --texture-ink-accent is the colour, to make it fainter."),
			("texture-mask-accent-2", "The same, filled with the first decorative colour."),
			("texture-mask-accent-3", "The same, filled with the second decorative colour."),
			("texture-mask-border", "The same, filled with the border colour."),
			("letterbox-h", "The height of bars across the top and bottom of the page, which stay put while it scrolls; none by default. Wide screens only."),
			("letterbox-bg", "Background layers drawn in those bars, across the window right of the rail and under the section sidebar."),
			("rail-fill", "Background layers over the icon rail's colour (cloth, a picture); no colour. --rail-glass: a backdrop-filter behind it."),
			("topbar-fill", "Background layers over the top bar on phones; no colour. --topbar-glass: its backdrop-filter; --topbar-edge: its rule."),
			("sidebar-fill", "Background layers over the main navigation sidebar on phones; no colour. --sidebar-edge: its border."),
			("pagebar-bg", "The section sidebar's background; thinner for glass."),
			("pagebar-glass", "The backdrop-filter behind the section sidebar, such as blur(16px)."),
			("card-marks", "Gradient layers drawn on every card, over its surface."),
			("card-frame", "A picture framing every card: a border-image (url(...) slice / width / outset stretch)."),
			("page-emblem", "A picture at the right of every page title (url(...) right center / 64px no-repeat); phones leave it out. --page-emblem-room: the space kept clear for it."),
			("divider", "A drawing along dividers and wiki rules: a border-image, such as linear-gradient(...) 100% 0 0 (the gradient across the rule's thickness). --divider-width: how thick."),
			("card-mask-text", "A drawing on every card filled with the text colour; -accent, -accent-2, -accent-3, -border and -grain likewise."),
			("hero-marks", "Gradient layers drawn on the Home hero, over its card."),
			("logo-inner", "The SharpMUSH mark's two inner strokes; its body is the accent."),
			("ornament-before", "A glyph before page titles."),
			("ornament-after", "A glyph after page titles."),
			("title-underline", "The rule under page titles."),
			("title-shadow", "Titles' glow or emboss."),
			("image-filter", "The tone banners and covers take."),
		]),
	];

	// The properties nothing sets unless the theme does: the starter lists them as not set rather than as a part's.
	private static readonly HashSet<string> Unset =
	[
		ThemeTokens.CardHead, "card-head-link", "page-backdrop", "rail-fill", "topbar-fill", "sidebar-fill", "card-frame", "page-emblem", "divider",
	];

	// tokens.css's values for the properties a resolved theme does not set itself.
	private static readonly IReadOnlyDictionary<string, string> SheetDefaults = new Dictionary<string, string>
	{
		["radius-lg"] = "14px",
		["radius-card"] = "16px",
		["radius-row"] = "10px",
		["font-mono"] = "\"Cascadia Mono\", \"DejaVu Sans Mono\", monospace",
		["font-title-weight"] = "700",
		["font-kicker"] = "var(--font-ui)",
		["kicker-tracking"] = "0.12em",
		["kicker-ink"] = "var(--text-faint)",
		["elev-1"] = "inset 0 1px 0 rgba(255, 240, 220, 0.05), 0 1px 2px rgba(0, 0, 0, 0.5), 0 10px 28px -8px rgba(0, 0, 0, 0.6)",
		["logo-inner"] = "color-mix(in srgb, var(--accent) 70%, var(--text))",
	};

	// tokens.css's [data-scheme="light"] values, for a light theme.
	private static readonly IReadOnlyDictionary<string, string> LightSheetDefaults = new Dictionary<string, string>
	{
		["elev-1"] = "inset 0 1px 0 rgba(255, 255, 255, 0.8), 0 1px 2px rgba(60, 40, 20, 0.06), 0 8px 24px -10px rgba(60, 40, 20, 0.18)",
		["logo-inner"] = "color-mix(in srgb, var(--accent) 70%, #ffffff)",
	};

	/// <summary>
	/// Problems with <paramref name="css"/>: too long, holding HTML, loading from another site, running script, or with
	/// braces that do not balance. Empty when it can be saved. Escapes are read before checking, so a disguised
	/// <c>url(</c> or <c>@import</c> is found too.
	/// </summary>
	public static IReadOnlyList<string> Validate(string? css)
	{
		var problems = new List<string>();
		if (string.IsNullOrEmpty(css))
		{
			return problems;
		}

		if (css.Length > MaxLength)
		{
			problems.Add($"A stylesheet is at most {MaxLength} characters; this one is {css.Length}.");
			return problems;
		}

		if (!TryStripComments(css, out var bare))
		{
			problems.Add("A comment is not closed: every /* needs its */.");
			return problems;
		}

		var text = Unescape(bare).ToLowerInvariant();
		if (text.Contains('<'))
		{
			problems.Add("A stylesheet holds CSS only: '<' is not allowed, even in a string. In a data: URL, write it as %3C.");
		}

		problems.AddRange(((string[])["@import", "@charset", "@namespace"])
			.Where(rule => text.Contains(rule, StringComparison.Ordinal))
			.Select(rule => $"{rule} is not allowed: a theme's stylesheet is one sheet, read as written."));
		problems.AddRange(Forbidden.Where(f => f.Pattern.IsMatch(text)).Select(f => $"{f.What} is not allowed."));

		var urls = UrlPattern().Matches(text);
		if (urls.Count != Regex.Matches(text, @"\burl\(").Count)
		{
			problems.Add("A url( is not closed.");
		}

		problems.AddRange(urls
			.Select(url => url.Groups["target"].Value.Trim())
			.Where(target => !AllowedUrl(target))
			.Select(target => $"url({target}) loads from elsewhere. Use a path on this site (starting with /) or a data:image URL."));

		if (!Balanced(text))
		{
			problems.Add("Braces do not balance: every { needs its }.");
		}

		return problems;
	}

	/// <summary>
	/// What staff should know about <paramref name="css"/> that does not stop it being saved: a colour token set where
	/// the contrast report cannot read it (another selector, or a colour that is not <c>#rrggbb</c>). The page then
	/// wears that colour while the report, the derived shades and MudBlazor's palette use the theme's own.
	/// </summary>
	public static IReadOnlyList<string> Warnings(string? css)
	{
		if (string.IsNullOrEmpty(css) || css.Length > MaxLength || !TryStripComments(css, out var bare))
		{
			return [];
		}

		var declared = Unescape(bare);
		var readable = Readable(declared);
		// A status colour set outside :root (on body, say) is the stylesheet's own; one in a :root rule is meant for the
		// report, so it is counted like any other colour token.
		var inRoot = RootRulePattern().Matches(declared)
			.SelectMany(root => TokenDeclarationPattern().Matches(root.Groups["body"].Value))
			.Select(m => m.Groups["name"].Value)
			.Where(ThemeTokens.Status.Contains);
		var notChecked = TokenDeclarationPattern().Matches(declared)
			.Select(m => m.Groups["name"].Value)
			.Where(name => IsColorToken(name) && !ThemeTokens.Status.Contains(name))
			.Concat(inRoot)
			.GroupBy(name => name)
			.Where(g => g.Count() > readable.GetValueOrDefault(g.Key))
			.Select(g => $"--{g.Key}")
			.ToList();
		return notChecked is []
			? []
			: [$"The contrast report cannot check {string.Join(", ", notChecked)}: it reads a colour token only from a plain :root rule, as a #rrggbb colour."];
	}

	/// <summary>
	/// The colour tokens (<see cref="ThemeTokens.Editable"/>) that <paramref name="css"/> sets to a <c>#rrggbb</c> or
	/// <c>#rgb</c> colour in a <c>:root</c> rule, normalised to <c>#rrggbb</c>. The last one set wins.
	/// </summary>
	public static IReadOnlyDictionary<string, string> ColorOverrides(string? css)
	{
		var found = new Dictionary<string, string>(StringComparer.Ordinal);
		if (string.IsNullOrWhiteSpace(css) || !TryStripComments(css, out var bare))
		{
			return found;
		}

		foreach (var (name, value) in RootColors(Unescape(bare)))
		{
			found[name] = value;
		}

		return found;
	}

	/// <summary>Each colour token set to a <c>#rrggbb</c> or <c>#rgb</c> colour in a top-level <c>:root</c> rule, in order.</summary>
	private static IEnumerable<(string Name, string Hex)> RootColors(string bare)
	{
		// Only a top-level :root rule: one inside @media or @supports holds only when its condition does, and the report
		// cannot tell when that is.
		foreach (Match root in RootRulePattern().Matches(bare).Where(root => TopLevel(bare, root.Index)))
		{
			foreach (Match declaration in ColorDeclarationPattern().Matches(root.Groups["body"].Value))
			{
				var name = declaration.Groups["name"].Value;
				if (IsColorToken(name) && ThemeColor.TryParse(declaration.Groups["value"].Value, out var color))
				{
					yield return (name, color.Hex);
				}
			}
		}
	}

	/// <summary>Whether <paramref name="index"/> in <paramref name="bare"/> sits outside every block.</summary>
	private static bool TopLevel(string bare, int index)
	{
		var depth = 0;
		for (var i = 0; i < index; i++)
		{
			depth += bare[i] switch { '{' => 1, '}' => -1, _ => 0 };
		}

		return depth == 0;
	}

	/// <summary>A colour token the contrast report reads from a stylesheet: one of the theme's colours, grounds or status colours.</summary>
	private static bool IsColorToken(string name)
		=> ThemeTokens.Editable.Contains(name) || ThemeTokens.Grounds.Contains(name) || ThemeTokens.Status.Contains(name);

	/// <summary>How many times each colour token is set where <see cref="ColorOverrides"/> reads it.</summary>
	private static Dictionary<string, int> Readable(string bare)
		=> RootColors(bare).GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

	/// <summary><paramref name="tokens"/> with the colour tokens <paramref name="css"/> sets laid over them.</summary>
	public static IReadOnlyDictionary<string, string> WithColorOverrides(IReadOnlyDictionary<string, string> tokens, string? css)
	{
		var overrides = ColorOverrides(css);
		if (overrides.Count == 0)
		{
			return tokens;
		}

		var merged = new Dictionary<string, string>(tokens, StringComparer.Ordinal);
		foreach (var (name, value) in overrides)
		{
			merged[name] = value;
		}

		return merged;
	}

	/// <summary>
	/// A stylesheet to start from, which changes nothing until it is edited: what goes where, every variable the portal
	/// paints with at <paramref name="theme"/>'s value (commented out), and an empty rule for each of
	/// <see cref="Hooks"/> with what it reaches. Given the portal's parts CSS (<c>css/themes/</c>), it also lists the
	/// rules <paramref name="theme"/>'s parts apply, as <c>:root</c> rules to start from (<see cref="PartRules"/>).
	/// </summary>
	public static string Starter(ResolvedTheme theme, string? partsCss = null)
	{
		var css = new StringBuilder();
		css.Append(CultureInfo.InvariantCulture, $"/* {theme.Name.Replace("*/", "* /", StringComparison.Ordinal)}: the theme's own stylesheet.\n");
		css.Append("""

			   This loads after the theme's colours and style choices, so anything set here wins over them.

			   Where things belong:
			   1. Variables (:root, below). One change here reaches every page. Start here.
			      Each is listed with this theme's value, commented out: remove the comment marks
			      around a line to set it. A colour set here replaces the colour picker's, and the
			      contrast report checks it. A character's own accent still replaces --accent.
			   2. The shell: page background, rail, sidebars, top bar.
			   3. Cards and page headers.
			   4. Content: wiki pages and help.
			   5. Controls: buttons, fields, chips, tables.

			   Components keep their own scoped rules, so their classes below are doubled
			   (.kit-card.kit-card) to carry the same weight. Delete any rule you leave empty.

			   Not allowed, and refused on save: @import, url()s to other sites (use a path
			   on this site starting with /, or a data:image URL), HTML, and script. */


			""");

		css.Append("/* 1. Variables */\n:root {\n");
		foreach (var (group, properties) in Variables)
		{
			css.Append(CultureInfo.InvariantCulture, $"\t/* {group} */\n");
			foreach (var (name, what) in properties)
			{
				var value = theme.Tokens.TryGetValue(name, out var set) ? set
					: !theme.Dark && LightSheetDefaults.TryGetValue(name, out var light) ? light
					: SheetDefaults.GetValueOrDefault(name);
				css.Append(CultureInfo.InvariantCulture, $"\t/* {what} */\n");
				// A part's variables are set by the rules under the theme's parts, below; name them here.
				css.Append(value is null && Unset.Contains(name)
					? $"\t/* --{name}: (not set); */\n"
					: value is null || value.Length > 120 || value.Contains("*/", StringComparison.Ordinal)
					? $"\t/* --{name}: (set by the theme's parts); */\n"
					: $"\t/* --{name}: {value}; */\n");
			}
		}

		css.Append("}\n");

		if (PartRules(partsCss, theme.Parts) is { Count: > 0 } rules)
		{
			css.Append("""

				/* The rules this theme's parts apply, from css/themes/. Remove the comment marks around one to
				   make it the theme's own and change it; a later rule wins over an earlier one. Any drawing under
				   /themes/drawings/ can be used the same way. */

				""");
			foreach (var rule in rules)
			{
				css.Append("/* ").Append(rule).Append(" */\n");
			}
		}

		var number = 2;
		foreach (var section in Hooks.GroupBy(h => h.Section switch { "Page headers" => "Cards", var s => s }))
		{
			var title = section.Key == "Cards" ? "Cards and page headers" : section.Key;
			css.Append(CultureInfo.InvariantCulture, $"\n/* {number++}. {title} */\n");
			foreach (var hook in section)
			{
				css.Append(CultureInfo.InvariantCulture, $"/* {hook.What} */\n{hook.Selector} {{\n}}\n");
			}
		}

		return css.ToString();
	}

	/// <summary>
	/// The rules in <paramref name="partsCss"/> that apply to a page with <paramref name="parts"/> (its data attributes,
	/// without <c>data-</c>), in order, each written as a <c>:root</c> rule. A rule applies when one of its selectors is
	/// only attribute selectors on <c>data-</c> parts and every one of them matches.
	/// </summary>
	public static IReadOnlyList<string> PartRules(string? partsCss, IReadOnlyDictionary<string, string> parts)
	{
		if (string.IsNullOrWhiteSpace(partsCss) || !TryStripComments(partsCss, out var bare))
		{
			return [];
		}

		bool Applies(string selector)
		{
			var attributes = PartSelectorPattern().Matches(selector);
			return attributes.Count > 0
				&& string.IsNullOrWhiteSpace(PartSelectorPattern().Replace(selector, string.Empty))
				&& attributes.All(a => parts.TryGetValue(a.Groups["name"].Value, out var value) && value == a.Groups["value"].Value);
		}

		return RulePattern().Matches(bare)
			.Where(rule => rule.Groups["selector"].Value.Split(',').Any(Applies))
			.Select(rule => ":root {\n" + string.Concat(rule.Groups["body"].Value.Split(';')
				.Select(d => d.Trim())
				.Where(d => d.Length > 0)
				.Select(d => $"\t{d};\n")) + "}")
			.ToList();
	}

	private static readonly (Regex Pattern, string What)[] Forbidden =
	[
		(new Regex(@"expression\s*\(", RegexOptions.CultureInvariant), "expression()"),
		(new Regex(@"(java|vb)script\s*:", RegexOptions.CultureInvariant), "A script: URL"),
		(new Regex(@"-moz-binding", RegexOptions.CultureInvariant), "-moz-binding"),
		(new Regex(@"(^|[^-a-z])behavior\s*:", RegexOptions.CultureInvariant), "behavior:"),
		(new Regex(@"image-set\s*\(", RegexOptions.CultureInvariant), "image-set() (use url())"),
		(new Regex(@"(^|[^-a-z])src\s*\(", RegexOptions.CultureInvariant), "src() (use url())"),
	];

	/// <summary>
	/// <paramref name="css"/> with the target of each <c>url()</c> that <paramref name="replace"/> maps replaced by what
	/// it returns, quoted; a target it returns null for is left as written. The target is passed without its quotes.
	/// A packaged theme's stylesheet names its pictures by their path in the package, and this points them at where
	/// the game serves them.
	/// </summary>
	public static string RewriteUrls(string css, Func<string, string?> replace)
		=> UrlPattern().Replace(css, match =>
			replace(match.Groups["target"].Value.Trim().Trim('"', '\'').Trim()) is { } target
				? $"url(\"{target}\")"
				: match.Value);

	/// <summary>The target of each <c>url()</c> in <paramref name="css"/>, without its quotes.</summary>
	public static IReadOnlyList<string> UrlTargets(string css)
		=> UrlPattern().Matches(css).Select(match => match.Groups["target"].Value.Trim().Trim('"', '\'').Trim()).ToList();

	private static bool AllowedUrl(string target)
	{
		var unquoted = target.Trim('"', '\'').Trim();
		if (unquoted.StartsWith('#'))
		{
			return true;
		}

		if (unquoted.StartsWith('/') && !unquoted.StartsWith("//", StringComparison.Ordinal))
		{
			return true;
		}

		return DataImageTypes.Any(type => unquoted.StartsWith($"data:image/{type};", StringComparison.Ordinal)
			|| unquoted.StartsWith($"data:image/{type},", StringComparison.Ordinal));
	}

	/// <summary>The text with its comments taken out; false when a comment is never closed.</summary>
	private static bool TryStripComments(string css, out string bare)
	{
		var text = new StringBuilder(css.Length);
		var i = 0;
		char? quote = null;
		while (i < css.Length)
		{
			var c = css[i];
			if (quote is { } q)
			{
				text.Append(c);
				if (c == '\\' && i + 1 < css.Length)
				{
					text.Append(css[i + 1]);
					i += 2;
					continue;
				}

				if (c == q)
				{
					quote = null;
				}

				i++;
			}
			else if (c is '"' or '\'')
			{
				quote = c;
				text.Append(c);
				i++;
			}
			else if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
			{
				var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
				if (end < 0)
				{
					bare = string.Empty;
					return false;
				}

				// A comment separates tokens the way a space does.
				text.Append(' ');
				i = end + 2;
			}
			else
			{
				text.Append(c);
				i++;
			}
		}

		bare = text.ToString();
		return true;
	}

	/// <summary>CSS escapes read as the characters they stand for: <c>\75 rl(</c> is <c>url(</c>.</summary>
	private static string Unescape(string css)
		=> EscapePattern().Replace(css, m =>
		{
			if (m.Groups["hex"].Success)
			{
				var code = int.Parse(m.Groups["hex"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
				return code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF) ? char.ConvertFromUtf32(code) : "\uFFFD";
			}

			return m.Groups["char"].Value is "\n" ? string.Empty : m.Groups["char"].Value;
		});

	/// <summary>Whether every <c>{</c> outside a string has its <c>}</c>, and none closes before it opens.</summary>
	private static bool Balanced(string css)
	{
		var depth = 0;
		char? quote = null;
		for (var i = 0; i < css.Length; i++)
		{
			var c = css[i];
			if (quote is { } q)
			{
				if (c == '\\')
				{
					i++;
				}
				else if (c == q)
				{
					quote = null;
				}
			}
			else if (c is '"' or '\'')
			{
				quote = c;
			}
			else if (c == '{')
			{
				depth++;
			}
			else if (c == '}' && --depth < 0)
			{
				return false;
			}
		}

		return depth == 0 && quote is null;
	}

	[GeneratedRegex(@"\\(?:(?<hex>[0-9a-fA-F]{1,6})(?:\r\n|[ \t\r\n\f])?|(?<char>[\s\S]))")]
	private static partial Regex EscapePattern();

	[GeneratedRegex(@"\burl\(\s*(?<target>""[^""]*""|'[^']*'|[^)]*)\s*\)")]
	private static partial Regex UrlPattern();

	[GeneratedRegex(@"(?<selector>[^{}]+)\{(?<body>[^{}]*)\}")]
	private static partial Regex RulePattern();

	[GeneratedRegex(@"\[data-(?<name>[a-z0-9-]+)=""(?<value>[^""]*)""\]")]
	private static partial Regex PartSelectorPattern();

	[GeneratedRegex(@"(?<![\w-]):root\s*\{(?<body>[^{}]*)\}", RegexOptions.IgnoreCase)]
	private static partial Regex RootRulePattern();

	[GeneratedRegex(@"--(?<name>[a-z0-9-]+)\s*:\s*(?<value>#[0-9a-fA-F]{6}|#[0-9a-fA-F]{3})\s*(?:!important\s*)?(?:;|$)")]
	private static partial Regex ColorDeclarationPattern();

	[GeneratedRegex(@"--(?<name>[a-z0-9-]+)\s*:")]
	private static partial Regex TokenDeclarationPattern();
}
