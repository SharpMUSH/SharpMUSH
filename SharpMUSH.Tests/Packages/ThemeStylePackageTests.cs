using NSubstitute;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Packages;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;
using System.Text;
using System.Text.Json;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Theme style packages (<c>kind: theme_style</c>, format 1.32): the manifest's <c>theme_styles:</c>, the stylesheets
/// and pictures read from the package, installing, upgrading and removing the choices, and the themes that use them.
/// </summary>
public class ThemeStylePackageTests
{
	private const string Sway = ":scope { --select-mark-motion: sway-mark 2.4s ease-in-out infinite; }\n"
		+ "@keyframes sway-mark { 0%, 100% { rotate: 0deg; } 50% { rotate: -6deg; } }";

	private const string Glyph = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\"><circle cx=\"4\" cy=\"4\" r=\"3\"/></svg>";

	private const string Sparks = ":scope { --select-mark-mask: url(images/spark.svg); }";

	private static string Manifest(string version = "1.0.0", string format = "\"1.32\"", string? choices = null, string extra = "")
		=> $"""
			format: {format}
			package: gentle-motion
			title: Gentle motion
			version: {version}
			kind: theme_style
			category: Themes
			license: MIT
			{extra}
			theme_styles:
			{choices ?? Choice("motion", "sway", "Sway", "styles/sway.css", description: "The current line's marker rocks gently.")}
			""";

	private static string Choice(string setting, string name, string label, string stylesheet, string? description = null, string? images = null)
		=> $"""
			  - setting: {setting}
			    name: {name}
			    label: {label}
			    stylesheet: {stylesheet}
			{(description is null ? "" : $"    description: {description}\n")}{(images is null ? "" : $"    images: [{images}]\n")}
			""";

	private static PackageManifestResult<ParsedPackageManifest> Parse(string yaml) => new PackageManifestService().ParseManifest(yaml);

	private static IReadOnlyList<string> Errors(string yaml)
		=> Parse(yaml) is PackageManifestFailure failure
			? failure.Issues.Where(i => i.Severity == PackageManifestIssueSeverity.Error).Select(i => $"{i.Path}: {i.Message}").ToList()
			: [];

	private sealed class Files(Dictionary<string, byte[]> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> Task.FromResult(files.TryGetValue(path, out var bytes) ? bytes : null);
	}

	private static Files Source(string? sway = null) => new(new Dictionary<string, byte[]>
	{
		["styles/sway.css"] = Encoding.UTF8.GetBytes(sway ?? Sway),
		["styles/sparks.css"] = Encoding.UTF8.GetBytes(Sparks),
		["images/spark.svg"] = Encoding.UTF8.GetBytes(Glyph)
	});

	// ── The manifest ────────────────────────────────────────────────────────

	[Test]
	public async Task AThemeStylePackageReadsItsChoices()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(manifest.Kind).IsEqualTo(PackageKind.ThemeStyle);
		await Assert.That(manifest.Contents).IsEqualTo(PackageContents.ThemeStyle);
		var choice = manifest.PackagedStyleChoices.Single();
		await Assert.That((choice.Setting, choice.Name, choice.Label, choice.StylesheetFile)).IsEqualTo(("motion", "sway", "Sway", "styles/sway.css"));
		await Assert.That(choice.Description).IsEqualTo("The current line's marker rocks gently.");
		await Assert.That(choice.Loaded).IsFalse();
	}

	[Test]
	public async Task AThemeStylePackageReadsWithoutWarnings()
		=> await Assert.That(Parse(Manifest()).Expect<ParsedPackageManifest>().Warnings.Select(i => $"{i.Path}: {i.Message}")).IsEmpty();

	[Test]
	public async Task TheKindIsWrittenThemeStyle()
		=> await Assert.That(PackageKindNames.Text(PackageKind.ThemeStyle)).IsEqualTo("theme_style");

	[Test]
	public async Task ThemeStyleKindNeedsFormat132()
		=> await Assert.That(Errors(Manifest(format: "\"1.31\""))).Contains("kind: 'kind: theme_style' needs format 1.32 or later; set format: \"1.32\".");

	[Test]
	public async Task ASoftcodePackageCannotAddChoices()
	{
		var yaml = Manifest().Replace("kind: theme_style\n", "") + "\nobjects:\n  - ref: core\n    type: thing\n    name: Core\n";

		await Assert.That(Errors(yaml)).Contains("theme_styles: 'theme_styles' is only valid when 'kind: theme_style'.");
	}

	[Test]
	public async Task AThemeStylePackageShipsChoicesOnly()
		=> await Assert.That(Errors(Manifest(extra: "settings:\n  money_name: Coin")))
			.Contains("settings: A style pack ships style choices only. Remove 'settings'.");

	[Test]
	public async Task OnlyAOnePartSettingTakesAChoice()
		=> await Assert.That(Errors(Manifest(choices: Choice("frame", "rope", "Rope", "styles/sway.css"))).Single())
			.StartsWith("theme_styles[0].setting: 'frame' is not a setting a package can add to: one of corners, texture,");

	[Test]
	public async Task AChoiceMayShareABuiltInChoicesName()
		=> await Assert.That(Errors(Manifest(choices: Choice("motion", "bob", "My bob", "styles/sway.css"))))
			.IsEmpty().Because("themes name it gentle-motion/bob, which no built-in choice is");

	[Test]
	public async Task AChoiceNameIsLowerCase()
		=> await Assert.That(Errors(Manifest(choices: Choice("motion", "Sway", "Sway", "styles/sway.css"))).Single())
			.StartsWith("theme_styles[0].name: 'Sway' is not a choice name");

	[Test]
	public async Task AChoiceNeedsAStylesheet()
		=> await Assert.That(Errors(Manifest(choices: Choice("motion", "sway", "Sway", "styles/sway.txt"))).Single())
			.StartsWith("theme_styles[0].stylesheet: 'stylesheet' is required: a .css file in the package");

	[Test]
	public async Task TwoChoicesOfOneSettingCannotShareAName()
		=> await Assert.That(Errors(Manifest(choices: Choice("motion", "sway", "Sway", "styles/sway.css") + "\n"
			+ Choice("motion", "sway", "Again", "styles/sway.css")))).Contains("theme_styles[1].name: The motion choice 'sway' is listed twice.");

	[Test]
	public async Task TheSameNameMayServeTwoSettings()
		=> await Assert.That(Errors(Manifest(choices: Choice("motion", "sway", "Sway", "styles/sway.css") + "\n"
			+ Choice("selection", "sway", "Sway", "styles/sway.css")))).IsEmpty();

	[Test]
	public async Task AThemePackageMayNameAChoiceNoBuiltInHas()
	{
		var tokens = string.Join(", ", ThemeTokens.Editable.Select(name => $"{name}: \"{BuiltInThemes.Phosphor.Tokens[name]}\""));
		var yaml = $$"""
			format: "1.32"
			package: dusk
			title: Dusk
			version: 1.0.0
			kind: theme
			themes:
			  - id: dusk
			    name: Dusk
			    dark: true
			    tokens: { {{tokens}}, motion: gentle-motion/sway }
			""";

		await Assert.That(Errors(yaml)).IsEmpty().Because("the installer checks the choice against the game's packages");
	}

	// ── The files ───────────────────────────────────────────────────────────

	[Test]
	public async Task LoadingReadsTheStylesheetAndPictures()
	{
		var manifest = Parse(Manifest(choices: Choice("selection", "sparks", "Sparks", "styles/sparks.css", images: "images/spark.svg")))
			.Expect<ParsedPackageManifest>().Manifest;

		var loaded = (await PackageThemeFiles.LoadAsync(manifest, Source())).Expect<PackageManifest>();

		var choice = loaded.PackagedStyleChoices.Single();
		await Assert.That(choice.Loaded).IsTrue();
		await Assert.That(choice.Stylesheet).IsEqualTo(Sparks);
	}

	[Test]
	public async Task APictureTheChoiceDoesNotCarryIsRefused()
	{
		var manifest = Parse(Manifest(choices: Choice("selection", "sparks", "Sparks", "styles/sparks.css"))).Expect<ParsedPackageManifest>().Manifest;

		var error = (await PackageThemeFiles.LoadAsync(manifest, Source())).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("url(images/spark.svg) names a picture the choice does not list in 'images'.");
	}

	[Test]
	public async Task AStylesheetThatWouldCloseItsScopeIsRefused()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		var error = (await PackageThemeFiles.LoadAsync(manifest, Source(":scope { content: \"{\" } }\nhtml { display: none; }")))
			.Expect<Error<string>>();

		await Assert.That(error.Value).StartsWith("Theme style files cannot be used: motion/sway: styles/sway.css:");
	}

	[Test]
	[Arguments("!important", "none")]
	[Arguments("! IMPORTANT", "none")]
	[Arguments("!/**/important", "none")]
	[Arguments("! /* why */ important", "none")]
	[Arguments("!\\69 mportant", "none")]
	[Arguments("!\\000069mportant", "none")]
	[Arguments("!imp\\ortant", "none")]
	[Arguments("!important", "url(\"#)\")")]
	[Arguments("!important", "url( '#)' )")]
	[Arguments("!important", "url(images/a\\).svg)")]
	public async Task AStylesheetWithImportantIsRefused(string important, string before)
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;
		var css = $":scope {{ --mark: {before}; --ambient-play: running {important}; }}";

		var error = (await PackageThemeFiles.LoadAsync(manifest, Source(css))).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("!important is not allowed in a style choice: it would beat the portal's Reduce motion.");
		await Assert.That(ThemeStyleChoiceCss.Problems(css)).Contains("!important is not allowed in a style choice: it would beat the portal's Reduce motion.");
	}

	[Test]
	[Arguments(":scope { content: \"!important\"; }")]
	[Arguments(":scope { --note: 1; } /* !important */")]
	[Arguments(":scope { --mark: url(images/a!important.svg); }")]
	public async Task ImportantOutsideADeclarationIsAllowed(string css)
		=> await Assert.That(ThemeStyleChoiceCss.Problems(css)).IsEmpty();

	[Test]
	public async Task AChoicesAnimationsAreRenamedToItsOwn()
	{
		const string css = ":scope { --card-enter: theme-rise 1s both; --select-mark-motion: pulse 2s infinite; --select-mark-mask: url(images/pulse.svg); content: \"pulse\"; }\n"
			+ "@keyframes pulse { 50% { scale: 1.2; } }";

		var own = ThemeStyleChoiceCss.OwnKeyframes(css, ThemeStyleChoiceCss.PrefixFor("motion", "glow-pack", "glow"));

		await Assert.That(own).IsEqualTo(":scope { --card-enter: theme-rise 1s both; --select-mark-motion: choice-motion_glow-pack_glow--pulse 2s infinite; --select-mark-mask: url(images/pulse.svg); content: \"pulse\"; }\n"
			+ "@keyframes choice-motion_glow-pack_glow--pulse { 50% { scale: 1.2; } }");
	}

	[Test]
	public async Task OnlyAnimationValuesTakeTheRenamedName()
	{
		const string css = ":scope { animation: scale 2s; --select-mark-motion: scale 1s infinite; }\n"
			+ ":scope scale, :scope .scale { width: 2scale; }\n"
			+ "@keyframes scale { 50% { scale: 1.2; } }";

		var own = ThemeStyleChoiceCss.OwnKeyframes(css, "choice-motion-grow--");

		await Assert.That(own).IsEqualTo(":scope { animation: choice-motion-grow--scale 2s; --select-mark-motion: choice-motion-grow--scale 1s infinite; }\n"
			+ ":scope scale, :scope .scale { width: 2scale; }\n"
			+ "@keyframes choice-motion-grow--scale { 50% { scale: 1.2; } }");
	}

	[Test]
	[Arguments("@property --radius { syntax: \"*\"; inherits: false; initial-value: 0px; }", "property")]
	[Arguments("@font-face { font-family: Inter; src: url(fonts/a.woff2); }", "font-face")]
	[Arguments("@counter-style stars { system: cyclic; symbols: \"*\"; }", "counter-style")]
	[Arguments("@layer top { :scope { color: red; } }", "layer")]
	public async Task AGlobalAtRuleIsRefused(string css, string rule)
		=> await Assert.That(ThemeStyleChoiceCss.Problems(css))
			.Contains($"@{rule} is not allowed in a style choice: it applies to the whole page, not only to the themes that pick the choice.");

	[Test]
	[Arguments("@media (prefers-color-scheme: dark) { :scope { --x: 1; } }")]
	[Arguments("@supports (scale: 1) { :scope { --x: 1; } }")]
	[Arguments("@keyframes spin { to { rotate: 1turn; } }")]
	public async Task ConditionalRulesAndKeyframesAreAllowed(string css)
		=> await Assert.That(ThemeStyleChoiceCss.Problems(css)).IsEmpty();

	[Test]
	[Arguments("@keyframes \"theme-rise\" { to { opacity: 0; } }", "\"theme-rise\"")]
	[Arguments("@keyframes 'pulse' { to { opacity: 0; } }", "'pulse'")]
	[Arguments("@keyframes theme\\-rise { to { opacity: 0; } }", "theme\\-rise")]
	public async Task AQuotedOrEscapedKeyframesNameIsRefused(string css, string name)
		=> await Assert.That(ThemeStyleChoiceCss.Problems(css))
			.Contains($"@keyframes {name} is not allowed in a style choice: name it with a plain word, such as @keyframes glow, so it stays the choice's own.");

	[Test]
	[Arguments(":scope { animation: \"pulse\" 1s; }", "\"pulse\"")]
	[Arguments(":scope { animation-name: 'pulse'; }", "'pulse'")]
	[Arguments(":scope { animation: p\\75 lse 1s; }", "p\\75 lse")]
	[Arguments(":scope { --select-mark-motion: \"pulse\" 1s; }", "\"pulse\"")]
	[Arguments(":scope { --select-mark-motion: p\\75 lse 1s; }", "p\\75 lse")]
	public async Task AQuotedOrEscapedAnimationNameIsRefused(string css, string name)
		=> await Assert.That(ThemeStyleChoiceCss.Problems($"@keyframes pulse {{ to {{ opacity: 0; }} }} {css}"))
			.Contains($"{name} is not allowed in an animation value of a style choice: name the animation with a plain word, as its @keyframes is named.");

	[Test]
	[Arguments("@keyframes pulse { to { opacity: 0; } } :scope { --label: \"glow\"; --select-mark-motion: pulse 1s; }")]
	[Arguments(":scope { --label: \"pulse\"; }")]
	[Arguments(":scope .animation:hover[title=\"pulse\"] { opacity: 1; }")]
	[Arguments(":scope { content: \"animation: 'pulse'\"; }")]
	public async Task AStringOutsideAnAnimationValueIsAllowed(string css)
		=> await Assert.That(ThemeStyleChoiceCss.Problems(css)).IsEmpty();

	[Test]
	[Arguments("ease")]
	[Arguments("infinite")]
	[Arguments("both")]
	[Arguments("none")]
	public async Task AKeyframesNamedForAnAnimationWordIsRefused(string name)
		=> await Assert.That(ThemeStyleChoiceCss.Problems($"@keyframes {name} {{ to {{ opacity: 0; }} }} :scope {{ animation: theme-rise 1s ease; }}"))
			.Contains($"@keyframes {name} is not allowed in a style choice: '{name}' is also a word of the animation property, so name it another way.");

	[Test]
	public async Task AFunctionWithTheSameNameAsAnAnimationIsLeftAlone()
		=> await Assert.That(ThemeStyleChoiceCss.OwnKeyframes(
				"@keyframes steps { to { opacity: .5; } } :scope { animation: steps 1s steps(2, end); }", "p--"))
			.IsEqualTo("@keyframes p--steps { to { opacity: .5; } } :scope { animation: p--steps 1s steps(2, end); }");

	[Test]
	public async Task ASelectorThatLooksLikeAnAnimationDeclarationIsLeftAlone()
		=> await Assert.That(ThemeStyleChoiceCss.OwnKeyframes(
				":scope .animation:empty { animation: empty 1s; } @keyframes empty { to { opacity: 0; } }", "p--"))
			.IsEqualTo(":scope .animation:empty { animation: p--empty 1s; } @keyframes p--empty { to { opacity: 0; } }");

	[Test]
	public async Task AStylesheetDeclaringNoAnimationIsUnchanged()
		=> await Assert.That(ThemeStyleChoiceCss.OwnKeyframes(Sparks, "choice-selection-sparks--")).IsEqualTo(Sparks);

	// ── The catalog ─────────────────────────────────────────────────────────

	private static ThemeStyleChoice SwayChoice => new("motion", "sway", "Sway", "gentle-motion") { Css = Sway };

	[Test]
	public async Task ACatalogListsPackageChoicesAfterTheBuiltInOnes()
	{
		var catalog = new ThemeStyleCatalog([SwayChoice]);

		await Assert.That(catalog.Choices[ThemeStyles.Motion][0]).IsEqualTo(ThemeStyles.Defaults[ThemeStyles.Motion]);
		await Assert.That(catalog.Choices[ThemeStyles.Motion][^1]).IsEqualTo("gentle-motion/sway");
		await Assert.That(catalog.IsValid(ThemeStyles.Motion, "gentle-motion/sway")).IsTrue();
		await Assert.That(catalog.IsValid(ThemeStyles.Motion, "sway")).IsFalse().Because("a pack's choice is named with its pack");
		await Assert.That(ThemeStyleCatalog.BuiltIn.IsValid(ThemeStyles.Motion, "gentle-motion/sway")).IsFalse();
	}

	[Test]
	public async Task TwoPacksMayEachHaveAChoiceOfTheSameName()
	{
		var other = new ThemeStyleChoice("motion", "sway", "Sway", "more-motion") { Css = Sway };
		var catalog = new ThemeStyleCatalog([SwayChoice, other]);

		await Assert.That(catalog.Choices[ThemeStyles.Motion].TakeLast(2)).IsEquivalentTo(["gentle-motion/sway", "more-motion/sway"]);
		await Assert.That(catalog.Find(ThemeStyles.Motion, "more-motion/sway")).IsEqualTo(other);
		await Assert.That(catalog.ByPackage(ThemeStyles.Motion).Select(pack => pack.Key)).IsEquivalentTo(["gentle-motion", "more-motion"]);
	}

	[Test]
	public async Task AChoiceSharingABuiltInNameStaysApartFromIt()
	{
		var bob = new ThemeStyleChoice("motion", "bob", "My bob", "gentle-motion") { Css = Sway };
		var catalog = new ThemeStyleCatalog([bob]);

		await Assert.That(catalog.Find(ThemeStyles.Motion, "bob")).IsNull();
		await Assert.That(catalog.Find(ThemeStyles.Motion, "gentle-motion/bob")).IsEqualTo(bob);
	}

	[Test]
	[Arguments("sway")]
	[Arguments("gentle-motion/")]
	[Arguments("/sway")]
	[Arguments("a/b/c")]
	[Arguments("Gentle/sway")]
	public async Task AThemePackageNamesAPackChoiceWithItsPack(string value)
		=> await Assert.That(ThemeStyleCatalog.AnyAdded.IsValid(ThemeStyles.Motion, value)).IsFalse();

	[Test]
	public async Task AChoiceAppliesOnlyWhereItsAttributeIsAndStopsAtAnotherChoice()
		=> await Assert.That(SwayChoice.ScopedCss).StartsWith(
			"@layer themes{@scope ([data-motion=\"gentle-motion/sway\"]) to ([data-motion]:not([data-motion=\"gentle-motion/sway\"])){\n" + Sway);

	[Test]
	public async Task AThemeThatUsesAChoiceCarriesItsCssAndAttribute()
	{
		var theme = BuiltInThemes.Phosphor with { Tokens = new Dictionary<string, string>(BuiltInThemes.Phosphor.Tokens) { [ThemeStyles.Motion] = "gentle-motion/sway" } };

		var resolved = ThemeResolver.Resolve(theme, null, null, new ThemeStyleCatalog([SwayChoice]));

		await Assert.That(resolved.Parts[ThemeStyles.Motion]).IsEqualTo("gentle-motion/sway");
		await Assert.That(resolved.Css).Contains(SwayChoice.ScopedCss);
	}

	[Test]
	public async Task AChoiceTheGameNoLongerHasFallsBackToTheDefault()
	{
		var theme = BuiltInThemes.Phosphor with { Tokens = new Dictionary<string, string>(BuiltInThemes.Phosphor.Tokens) { [ThemeStyles.Motion] = "gentle-motion/sway" } };

		var resolved = ThemeResolver.Resolve(theme);

		await Assert.That(resolved.Parts[ThemeStyles.Motion]).IsEqualTo(ThemeStyles.Defaults[ThemeStyles.Motion]);
		await Assert.That(resolved.ChoiceStylesheet).IsEmpty();
	}

	// ── Installing ──────────────────────────────────────────────────────────

	private sealed class World : IDisposable
	{
		public Dictionary<string, InstalledPackageRecord> Installed { get; } = [];
		public List<PackageRevisionRecord> Revisions { get; } = [];
		public IPackageInstallService Inner { get; } = Substitute.For<IPackageInstallService>();
		public ThemeStyleChoiceService Choices { get; }
		public PortalThemeService Themes { get; }
		public string AssetRoot { get; } = Path.Join(Path.GetTempPath(), "theme-style-tests-" + Guid.NewGuid().ToString("N"));
		public FileSystemWikiAssetService Assets { get; }
		public PackageKindInstallService Installer { get; }
		public IPackageRegistryService Registry { get; } = Substitute.For<IPackageRegistryService>();

		public World()
		{
			var data = new InMemoryData();
			Choices = new ThemeStyleChoiceService(data);
			Themes = new PortalThemeService(data, Choices);
			Assets = new FileSystemWikiAssetService(AssetRoot);
			var registry = Registry;
			registry.GetPackageDependenciesAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			registry.GetInstalledPackageAsync(Arg.Any<string>()).Returns(call =>
				Task.FromResult(Installed.TryGetValue(call.Arg<string>(), out var found) ? new Found<InstalledPackageRecord>(found) : new NotFound()));
			registry.GetInstalledPackagesAsync().Returns(_ => Task.FromResult<IReadOnlyList<InstalledPackageRecord>>(Installed.Values.ToList()));
			registry.GetPackageDependentsAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			registry.When(r => r.UpsertInstalledPackageAsync(Arg.Any<InstalledPackageRecord>()))
				.Do(call => Installed[call.Arg<InstalledPackageRecord>().Id] = call.Arg<InstalledPackageRecord>());
			registry.When(r => r.RemoveInstalledPackageAsync(Arg.Any<string>())).Do(call => Installed.Remove(call.Arg<string>()));
			registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(call => Revisions.Add(call.Arg<PackageRevisionRecord>()));
			var options = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
			options.CurrentValue.Returns(ReadPennMushConfig.Create("Configuration/Testfile/mushcnf.dst"));
			Installer = new PackageKindInstallService(Inner, registry, new PackageOperationGate(),
				new EngineVersion(new PackageVersion(1, 3, 0)), [new ThemeStylePackageHandler(Choices, Themes, new PackageMediaStore(Assets, options))]);
		}

		public async Task<Result<PackageApplyResult>> ApplyAsync(string yaml, Files? files = null, string package = "gentle-motion")
			=> await Installer.ApplyAsync(Parse(yaml.Replace("package: gentle-motion", $"package: {package}")).Expect<ParsedPackageManifest>().Manifest,
				new PackageApplyRequest(new PackageApplySource("file:///srv/styles", "gentle-motion/", "abc123", "main"),
					new Dictionary<string, string>(), []), fileSource: files ?? Source());

		public async Task<IReadOnlyList<WikiAsset>> StoredPicturesAsync() => await Assets.ListAsync();

		public void Dispose()
		{
			if (Directory.Exists(AssetRoot)) Directory.Delete(AssetRoot, recursive: true);
		}
	}

	private static PortalThemeRequest ThemeUsing(string name, string motion)
		=> new(name, true, true, new Dictionary<string, string>(BuiltInThemes.Phosphor.Tokens) { [ThemeStyles.Motion] = motion });

	[Test]
	public async Task InstallingListsTheChoiceWithTheGamesThemes()
	{
		using var world = new World();

		var applied = (await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Added the motion choice Sway. The theme editor offers it now.");
		var listed = (await world.Themes.GetThemesAsync(includeUnpublished: false)).StyleChoices.Single();
		await Assert.That((listed.Setting, listed.Name, listed.Label, listed.Package)).IsEqualTo(("motion", "sway", "Sway", "gentle-motion"));
		await Assert.That(listed.Css).IsEqualTo(Sway.Replace("sway-mark", "choice-motion_gentle-motion_sway--sway-mark"));
		await Assert.That(world.Installed["gentle-motion"].Kind).IsEqualTo(PackageKind.ThemeStyle);
		await Assert.That(world.Revisions.Single().Kind).IsEqualTo(PackageRevisionKind.Install);
	}

	[Test]
	public async Task AChoicesPicturesAreStoredAndItsStylesheetPointsAtThem()
	{
		using var world = new World();

		(await world.ApplyAsync(Manifest(choices: Choice("selection", "sparks", "Sparks", "styles/sparks.css", images: "images/spark.svg"))))
			.Expect<PackageApplyResult>();

		var picture = (await world.StoredPicturesAsync()).Single();
		var css = (await world.Choices.GetChoicesAsync()).Single().Css;
		await Assert.That(css).Contains($"/api/wiki-assets/{picture.Id}/{picture.FileName}");
		await Assert.That(css).DoesNotContain("images/spark.svg");
	}

	[Test]
	public async Task AStaffThemeCanUseAnInstalledChoice()
	{
		using var world = new World();
		var refused = (await world.Themes.CreateAsync(ThemeUsing("Rocking", "gentle-motion/sway"))).Expect<Error<string>>();
		await world.ApplyAsync(Manifest());

		var created = (await world.Themes.CreateAsync(ThemeUsing("Rocking", "gentle-motion/sway"))).Expect<PortalTheme>();

		await Assert.That(refused.Value).StartsWith("Style 'motion' is one of");
		await Assert.That(created.Tokens[ThemeStyles.Motion]).IsEqualTo("gentle-motion/sway");
	}

	[Test]
	public async Task AnotherPackagesChoiceOfTheSameNameInstallsBesideIt()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest());

		(await world.ApplyAsync(Manifest(), package: "more-motion")).Expect<PackageApplyResult>();

		var values = (await world.Choices.GetChoicesAsync()).Select(choice => choice.Value);
		await Assert.That(values).IsEquivalentTo(["gentle-motion/sway", "more-motion/sway"]);
	}

	[Test]
	public async Task AnUpgradeThatDropsAChoiceNamesTheThemesThatUseIt()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest());
		(await world.Themes.CreateAsync(ThemeUsing("Rocking", "gentle-motion/sway"))).Expect<PortalTheme>();
		var upgrade = (await PackageThemeFiles.LoadAsync(Parse(Manifest("1.1.0", choices: Choice("selection", "sparks", "Sparks",
			"styles/sparks.css", images: "images/spark.svg"))).Expect<ParsedPackageManifest>().Manifest, Source())).Expect<PackageManifest>();

		var plan = await world.Installer.PlanAsync(upgrade);

		var removed = plan.StyleChoices!.Single(c => c.Action == PackageThemeAction.Remove);
		await Assert.That(removed.Detail).IsEqualTo("Rocking uses it and will show the motion choice 'calm' instead.");
	}

	[Test]
	public async Task UninstallingRemovesTheChoiceAndThemesFallBack()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest(choices: Choice("selection", "sparks", "Sparks", "styles/sparks.css", images: "images/spark.svg")));

		(await world.Installer.UninstallAsync("gentle-motion")).Expect<Success>();

		await Assert.That((await world.Themes.GetThemesAsync(includeUnpublished: true)).StyleChoices).IsEmpty();
		await Assert.That(await world.StoredPicturesAsync()).IsEmpty();
		await Assert.That(world.Installed).IsEmpty();
		await world.Inner.DidNotReceiveWithAnyArgs().UninstallAsync(default!);
	}

	[Test]
	public async Task AThemePackageNamingAMissingChoiceIsBlockedUntilItsPackageIsInstalled()
	{
		using var world = new World();
		var themeInstaller = new PackageKindInstallService(world.Inner, world.Registry, new PackageOperationGate(),
			new EngineVersion(new PackageVersion(1, 3, 0)),
			[new ThemePackageHandler(world.Themes, new PackageMediaStore(world.Assets, Substitute.For<IOptionsWrapper<SharpMUSHOptions>>()))]);
		var tokens = string.Join(", ", ThemeTokens.Editable.Select(name => $"{name}: \"{BuiltInThemes.Phosphor.Tokens[name]}\""));
		var dusk = Parse($$"""
			format: "1.32"
			package: dusk
			title: Dusk
			version: 1.0.0
			kind: theme
			themes:
			  - id: dusk
			    name: Dusk
			    dark: true
			    tokens: { {{tokens}}, motion: gentle-motion/sway }
			""").Expect<ParsedPackageManifest>().Manifest;

		var before = (await themeInstaller.PlanAsync(dusk)).Themes!.Single();
		await Assert.That(before.Action).IsEqualTo(PackageThemeAction.Blocked);
		await Assert.That(before.Detail).IsEqualTo(
			"No installed style pack adds the motion choice 'gentle-motion/sway'. Install the package that adds it first, and name it under depends.");
		await Assert.That(before.ActionOnceStyled).IsEqualTo(PackageThemeAction.Add);
		await Assert.That(before.MissingStyles![ThemeStyles.Motion]).IsEqualTo("gentle-motion/sway");

		(await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();
		var after = (await themeInstaller.PlanAsync(dusk)).Themes!.Single();
		await Assert.That(after.Action).IsEqualTo(PackageThemeAction.Add);
		await Assert.That(after.MissingStyles).IsNull();
		await Assert.That(after.Tokens![ThemeStyles.Motion]).IsEqualTo("gentle-motion/sway");
	}

	[Test]
	public async Task AThemeStylePackageCannotBeRolledBack()
	{
		using var world = new World();
		await world.ApplyAsync(Manifest());

		var refused = (await world.Installer.RollbackAsync("gentle-motion", 1)).Expect<Error<string>>();

		await Assert.That(refused.Value).StartsWith("Cannot roll back 'gentle-motion'");
	}

	[Test]
	public async Task AnotherKindGoesToTheNextInstaller()
	{
		using var world = new World();
		var manifest = Parse("format: \"1.32\"\npackage: core\ntitle: Core\nversion: 1.0.0\nobjects:\n  - ref: core\n    type: thing\n    name: Core\n")
			.Expect<ParsedPackageManifest>().Manifest;

		await world.Installer.PlanAsync(manifest);

		await world.Inner.Received(1).PlanAsync(manifest, null, Arg.Any<CancellationToken>());
	}

	private sealed class InMemoryData : IExpandedObjectDataService
	{
		private readonly Dictionary<string, string> _server = [];

		public ValueTask<T?> GetExpandedDataAsync<T>(Library.Models.SharpObject obj) where T : class => throw new NotSupportedException();

		public ValueTask SetExpandedDataAsync<T>(T data, Library.Models.SharpObject obj, bool ignoreNull = false) where T : class
			=> throw new NotSupportedException();

		public ValueTask<T?> GetExpandedServerDataAsync<T>() where T : class
			=> ValueTask.FromResult(_server.TryGetValue(typeof(T).Name, out var json) ? JsonSerializer.Deserialize<T>(json) : null);

		public ValueTask SetExpandedServerDataAsync<T>(T data, bool ignoreNull = false) where T : class
		{
			_server[typeof(T).Name] = JsonSerializer.Serialize(data);
			return ValueTask.CompletedTask;
		}
	}
}
