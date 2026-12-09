using System.Text;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A package's stylesheets (<c>styles:</c>, format 1.28): the manifest lists them, the checks keep their CSS inside the
/// package's own content, and the served sheet scopes each package to it.
/// </summary>
public class PackageStylesTests
{
	private static PackageManifestResult<ParsedPackageManifest> Parse(string yaml) => new PackageManifestService().ParseManifest(yaml);

	private static string Manifest(string styles, string format = "1.28", string kind = "") => $"""
		format: "{format}"
		package: styled
		title: Styled
		version: "1.0.0"
		{kind}
		objects:
		  - ref: thing
		    type: thing
		    name: Styled Thing
		{styles}
		""";

	private sealed class Files(Dictionary<string, string> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> Task.FromResult(files.TryGetValue(path, out var text) ? Encoding.UTF8.GetBytes(text) : null);
	}

	private static IReadOnlyList<string> Errors(string yaml)
		=> Parse(yaml) is PackageManifestFailure failure
			? failure.Issues.Where(i => i.Severity == PackageManifestIssueSeverity.Error).Select(i => $"{i.Path}: {i.Message}").ToList()
			: [];

	// ── The manifest ────────────────────────────────────────────────────────

	[Test]
	public async Task AManifestListsItsStylesheets()
	{
		var manifest = Parse(Manifest("styles:\n  - css/card.css\n  - css/list.css")).Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(manifest.StyleFiles.Select(style => style.File)).IsEquivalentTo(["css/card.css", "css/list.css"]);
		await Assert.That(manifest.StyleSheet).IsNull();
	}

	[Test]
	public async Task AManifestListsGlobalStylesheetsApart()
	{
		var manifest = Parse(Manifest("styles:\n  - card.css\nglobal_styles:\n  - site.css")).Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(manifest.StyleFiles.Select(style => (style.File, style.Global))).IsEquivalentTo([("card.css", false), ("site.css", true)]);
		var again = Parse(PackageManifestWriter.Write(manifest)).Expect<ParsedPackageManifest>().Manifest;
		await Assert.That(again.StyleFiles.Select(style => (style.File, style.Global))).IsEquivalentTo([("card.css", false), ("site.css", true)]);
	}

	[Test]
	public async Task AFileListedAsScopedAndGlobalIsRefused()
	{
		await Assert.That(Errors(Manifest("styles:\n  - card.css\nglobal_styles:\n  - card.css")))
			.Contains("global_styles[0]: 'card.css' is listed twice.");
	}

	[Test]
	public async Task AGlobalSheetLoadsWithAWarningAndKeepsItsOwnSheet()
	{
		var manifest = Parse(Manifest("styles:\n  - card.css\nglobal_styles:\n  - site.css")).Expect<ParsedPackageManifest>().Manifest;
		var loaded = (await PackageStyleFiles.LoadAsync(manifest, new Files(new()
		{
			["card.css"] = ".card { gap: 1px; }",
			["site.css"] = "@keyframes glow { from { opacity: 0; } }\nbody { color: red; }"
		}))).Expect<PackageStyleLoad>();

		await Assert.That(loaded.Manifest.StyleSheet).IsEqualTo(".card { gap: 1px; }");
		await Assert.That(loaded.Manifest.GlobalStyleSheet).IsEqualTo("@keyframes glow { from { opacity: 0; } }\nbody { color: red; }");
		await Assert.That(loaded.Warnings).IsEquivalentTo([$"site.css: {PackageStyles.GlobalWarning}"]);
	}

	[Test]
	public async Task AGlobalSheetMustStillBalance()
	{
		await Assert.That(PackageStyles.Check(".a { x: 1; } }", global: true).Errors.Single()).Contains("closes nothing");
	}

	[Test]
	public async Task BeforeFormat128StylesAreIgnoredWithAWarning()
	{
		var parsed = Parse(Manifest("styles:\n  - card.css", format: "1.27")).Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Manifest.StyleFiles).IsEmpty();
		await Assert.That(parsed.Warnings.Select(w => w.Path)).Contains("styles");
	}

	[Test]
	[Arguments("styles:\n  - card.txt", "styles[0]")]
	[Arguments("styles:\n  - ../card.css", "styles[0]")]
	[Arguments("styles:\n  - /card.css", "styles[0]")]
	[Arguments("styles:\n  - card.css\n  - card.css", "styles[1]")]
	[Arguments("styles: card.css", "styles")]
	public async Task AStylesheetThatIsNotACssFileInThePackageIsRefused(string styles, string path)
	{
		await Assert.That(Errors(Manifest(styles)).Any(error => error.StartsWith(path + ":", StringComparison.Ordinal))).IsTrue();
	}

	[Test]
	public async Task AThemePackageCannotListStyles()
	{
		var yaml = """
			format: "1.28"
			package: styled-theme
			title: Styled theme
			version: "1.0.0"
			kind: theme
			themes:
			  - id: dusk
			    name: Dusk
			    dark: true
			    tokens: {}
			styles:
			  - card.css
			""";

		await Assert.That(Errors(yaml).Any(error => error.StartsWith("styles:", StringComparison.Ordinal))).IsTrue();
	}

	[Test]
	public async Task TheWriterKeepsTheStylesheets()
	{
		var manifest = Parse(Manifest("styles:\n  - css/card.css")).Expect<ParsedPackageManifest>().Manifest;

		var written = PackageManifestWriter.Write(manifest);
		var again = Parse(written).Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(again.StyleFiles.Select(style => style.File)).IsEquivalentTo(["css/card.css"]);
	}

	// ── Reading the files ───────────────────────────────────────────────────

	[Test]
	public async Task LoadingReadsEachFileInOrder()
	{
		var manifest = Parse(Manifest("styles:\n  - a.css\n  - b.css")).Expect<ParsedPackageManifest>().Manifest;

		var loaded = (await PackageStyleFiles.LoadAsync(manifest, new Files(new()
		{
			["a.css"] = ".card { padding: var(--space-4); }",
			["b.css"] = ".list { gap: var(--space-2); }"
		}))).Expect<PackageStyleLoad>().Manifest;

		await Assert.That(loaded.StyleSheet).IsEqualTo(".card { padding: var(--space-4); }\n.list { gap: var(--space-2); }");
		await Assert.That(PackageStyleFiles.NeedsFiles(loaded)).IsFalse();
	}

	[Test]
	public async Task LoadingNamesAMissingFileAndAFileThatFailsTheChecks()
	{
		var manifest = Parse(Manifest("styles:\n  - a.css\n  - gone.css")).Expect<ParsedPackageManifest>().Manifest;

		var error = (await PackageStyleFiles.LoadAsync(manifest, new Files(new() { ["a.css"] = ".a { x: 1; } }" })))
			.Expect<Error<string>>().Value;

		await Assert.That(error).Contains("gone.css is not in the package.");
		await Assert.That(error).Contains("a.css: Brackets do not balance: a } closes nothing.");
	}

	[Test]
	public async Task LoadingKeepsAFileWithWarnings_AndNamesThemByFile()
	{
		var manifest = Parse(Manifest("styles:\n  - a.css")).Expect<ParsedPackageManifest>().Manifest;

		var loaded = (await PackageStyleFiles.LoadAsync(manifest, new Files(new()
		{
			["a.css"] = ".a { color: red !important; background: url(x.png); }"
		}))).Expect<PackageStyleLoad>();

		await Assert.That(loaded.Manifest.StyleSheet).Contains("!important");
		await Assert.That(loaded.Warnings.Count).IsEqualTo(2);
		await Assert.That(loaded.Warnings.All(warning => warning.StartsWith("a.css: ", StringComparison.Ordinal))).IsTrue();
	}

	// ── The checks ──────────────────────────────────────────────────────────

	[Test]
	public async Task OrdinaryComponentCssPasses()
	{
		const string css = """
			/* The card: a { in a comment is not a brace. */
			:scope { display: block; }
			.card.card { padding: var(--space-4); color: var(--text); border-radius: var(--radius); }
			.card::before { content: "} not a brace {"; }
			.card .\31 0 { width: calc(100% - 2rem); }
			@media (max-width: 600px) { .card { padding: var(--space-2); } }
			@supports (display: grid) { .grid { display: grid; } }
			@container (min-width: 20rem) { .row { display: flex; } }
			.row { & .cell { flex: 1; } }
			.card[data-state="open)"] :is(.a, .b) { color: var(--text); }
			""";

		var check = PackageStyles.Check(css);
		await Assert.That(check.Errors).IsEmpty();
		await Assert.That(check.Warnings).IsEmpty();
	}

	[Test]
	[Arguments("@layer x { .a { color: red; } }", "@layer")]
	[Arguments("@scope (body) { .a { color: red; } }", "@scope")]
	[Arguments("@import \"x.css\";", "@import")]
	[Arguments("@keyframes spin { to { rotate: 1turn; } }", "@keyframes")]
	[Arguments("@font-face { font-family: x; }", "@font-face")]
	[Arguments("@property --x { syntax: '*'; inherits: false; }", "@property")]
	[Arguments("@\\6c ayer x { }", "@layer")]
	[Arguments(".a { color: red !important; }", "!important")]
	[Arguments(".a { color: red ! IMPORTANT; }", "!important")]
	[Arguments(".a { color: red !/* */important; }", "!important")]
	[Arguments(".a { background: url(x.png); }", "url()")]
	[Arguments(".a { background: URL(\"x.png\"); }", "url()")]
	[Arguments(".a { background: u\\72l(x.png); }", "url()")]
	[Arguments(".a { background: image-set(\"x.png\" 1x); }", "image-set()")]
	[Arguments(".a { background: image(\"x.png\"); }", "image()")]
	[Arguments(".a { width: expression(alert(1)); }", "expression()")]
	[Arguments(".a { content: attr(data-x url); }", "attr()")]
	[Arguments(".a { behavior: x; }", "behavior")]
	[Arguments(".a { -moz-binding: x; }", "-moz-binding")]
	public async Task WhatReachesPastThePackageIsAWarning(string css, string named)
	{
		var check = PackageStyles.Check(css);

		await Assert.That(check.Errors).IsEmpty();
		await Assert.That(check.Warnings.Any(warning => warning.Contains(named, StringComparison.Ordinal))).IsTrue();
	}

	/// <summary>
	/// Each would close the package's <c>@scope</c> early in a browser, which reads strings, comments and escapes
	/// differently from a count of braces, and put the rest on the whole page.
	/// </summary>
	[Test]
	[Arguments(".a { x: 1; } } body { color: red; } .b {")]
	[Arguments(".a { content: \"x\n}} body { color: red } .b { y: \"; }")]
	[Arguments(".a { x: \\22 } } body { color: red } .b { y: \\22 }")]
	[Arguments(".a { content: \"/*\" } } body { color: red } /* \"*/")]
	[Arguments(".a { content: \"x\" ")]
	[Arguments(".a { x: 1; } /* never closed")]
	[Arguments(".a { x: 1; }\n.b { y: 2;")]
	[Arguments(".a { x: 1; } \\")]
	[Arguments(".a { x: 1; } [")]
	[Arguments(".a { width: calc(1px + 2px; }")]
	[Arguments(".a[data-x { x: 1; }")]
	[Arguments(".a { x: 1; ) }")]
	public async Task CssThatCouldLeaveItsScopeIsRefused(string css)
	{
		await Assert.That(PackageStyles.Check(css).Errors).IsNotEmpty();
	}

	[Test]
	public async Task MarkupIsAWarning()
	{
		var check = PackageStyles.Check(".a { x: 1; } </style><script>");

		await Assert.That(check.Errors).IsEmpty();
		await Assert.That(check.Warnings).IsNotEmpty();
	}

	[Test]
	public async Task TooMuchCssIsRefused()
	{
		var css = new string(' ', PackageStyles.MaxLength + 1);

		await Assert.That(PackageStyles.Check(css).Errors.Single()).Contains($"at most {PackageStyles.MaxLength} characters");
	}

	// ── The served sheet ────────────────────────────────────────────────────

	[Test]
	public async Task TheSheetScopesEachPackageToItsOwnContentInTheOrderGiven()
	{
		var sheet = PackageStyles.Compose([("base-kit", ".card { padding: 1rem; }\n"), ("scene", ".pose { gap: 0; }")]);

		await Assert.That(sheet).IsEqualTo("""
			/* base-kit */
			@scope ([data-package="base-kit"]) to (:scope [data-package]) {
			.card { padding: 1rem; }
			}
			/* scene */
			@scope ([data-package="scene"]) to (:scope [data-package]) {
			.pose { gap: 0; }
			}

			""".ReplaceLineEndings("\n"));
	}

	[Test]
	public async Task GlobalSheetsComeFirstWithNoScope()
	{
		var sheet = PackageStyles.Compose([("scene", ".pose { gap: 0; }")], [("site-look", "body { color: red; }\n")]);

		await Assert.That(sheet).IsEqualTo("""
			/* site-look (global) */
			body { color: red; }
			/* scene */
			@scope ([data-package="scene"]) to (:scope [data-package]) {
			.pose { gap: 0; }
			}

			""".ReplaceLineEndings("\n"));
	}

	[Test]
	public async Task WithNoStylesTheSheetIsOnlyAComment()
	{
		await Assert.That(PackageStyles.Compose([])).IsEqualTo("/* No installed package ships a stylesheet. */\n");
	}
}
