using System.Text;
using System.Text.Json;
using NSubstitute;
using SharpMUSH.Implementation.Packages;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Layout style packages (<c>kind: layout_style</c>, format 1.29): the manifest's <c>layout_styles:</c>, each one's optional stylesheet,
/// and installing, upgrading and removing them as layout styles of the game's.
/// </summary>
public class LayoutPackageTests
{
	private const string Css = ".phosphor-masthead { border-bottom-width: 3px; }";

	private static string Manifest(string version = "1.0.0", string format = "\"1.29\"", string? layouts = null, string extra = "")
		=> $"""
			format: {format}
			package: layout-gazette
			title: Gazette
			version: {version}
			kind: layout_style
			category: Themes
			{extra}
			layout_styles:
			{layouts ?? Layout("gazette", "Gazette", stylesheet: "gazette.css")}
			""";

	private static string Layout(string id, string name, string shell = "masthead", string? stylesheet = null, string width = "wide")
		=> $"""
			  - id: {id}
			    name: {name}
			    shell: {shell}
			    settings:
			      width: {width}
			      front_page: picture
			      footer: on
			{(stylesheet is null ? "" : $"    stylesheet: {stylesheet}")}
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

	private static Files Source(string css = Css) => new(new Dictionary<string, byte[]> { ["gazette.css"] = Encoding.UTF8.GetBytes(css) });

	// ── The manifest ────────────────────────────────────────────────────────

	[Test]
	public async Task ALayoutPackageReadsItsLayoutStyles()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		await Assert.That(manifest.Kind).IsEqualTo(PackageKind.LayoutStyle);
		await Assert.That(manifest.Contents).IsEqualTo(PackageContents.LayoutStyle);
		var layout = manifest.PortalLayouts.Single();
		await Assert.That(layout.Id).IsEqualTo("gazette");
		await Assert.That(layout.Shell).IsEqualTo(LayoutShells.Masthead);
		await Assert.That(layout.Settings).IsEqualTo(new PortalLayoutSettings(LayoutStyleChoices.Wide, LayoutStyleChoices.Picture,
			LayoutStyleChoices.Open, Footer: true));
		await Assert.That(layout.StylesheetFile).IsEqualTo("gazette.css");
		await Assert.That(layout.Loaded).IsFalse();
	}

	[Test]
	public async Task LayoutKindNeedsFormat129()
		=> await Assert.That(Errors(Manifest(format: "\"1.28\""))).Contains("kind: 'kind: layout_style' needs format 1.29 or later; set format: \"1.29\".");

	[Test]
	public async Task TheKindIsWrittenLayoutStyle()
	{
		await Assert.That(PackageKindNames.Text(PackageKind.LayoutStyle)).IsEqualTo("layout_style");
		await Assert.That(Errors(Manifest().Replace("kind: layout_style", "kind: layout")))
			.Contains("kind: 'layout' is not a valid package kind (softcode, application, plugin, ui, theme, wiki, layout_style, sound_pack, theme_style, tile_map).");
	}

	[Test]
	public async Task ASoftcodePackageCannotShipLayoutStyles()
	{
		var yaml = Manifest().Replace("kind: layout_style\n", "") + "\nobjects:\n  - ref: core\n    type: thing\n    name: Core\n";

		await Assert.That(Errors(yaml)).Contains("layout_styles: 'layout_styles' is only valid when 'kind: layout_style'.");
	}

	[Test]
	public async Task ALayoutPackageShipsLayoutStylesOnly()
	{
		var errors = Errors(Manifest(extra: "settings:\n  money_name: Coin"));

		await Assert.That(errors).Contains("settings: A layout style package ships layout styles only. Remove 'settings'.");
	}

	[Test]
	public async Task AShellThisServerDoesNotHaveIsRefused()
		=> await Assert.That(Errors(Manifest(layouts: Layout("gazette", "Gazette", shell: "grid"))).Single())
			.StartsWith("layout_styles[0].shell: Layout style 'gazette' uses shell 'grid', which this server does not have");

	[Test]
	public async Task ASettingOutsideItsListIsRefused()
		=> await Assert.That(Errors(Manifest(layouts: Layout("gazette", "Gazette", width: "huge"))).Single())
			.StartsWith("layout_styles[0].settings");

	[Test]
	public async Task TwoLayoutStylesCannotShareAnId()
		=> await Assert.That(Errors(Manifest(layouts: Layout("gazette", "One") + "\n" + Layout("gazette", "Two"))).Count).IsEqualTo(1);

	// ── The files ───────────────────────────────────────────────────────────

	[Test]
	public async Task LoadingReadsTheStylesheet()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		var loaded = (await PackageThemeFiles.LoadAsync(manifest, Source())).Expect<PackageManifest>();

		var layout = loaded.PortalLayouts.Single();
		await Assert.That(layout.Loaded).IsTrue();
		await Assert.That(layout.Stylesheet).IsEqualTo(Css);
	}

	[Test]
	public async Task AStylesheetIsCheckedAsAStaffOneIs()
	{
		var manifest = Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest;

		var error = (await PackageThemeFiles.LoadAsync(manifest, Source(Css + "body { background: url(https://example.com/x.png); }")))
			.Expect<Error<string>>();

		await Assert.That(error.Value).Contains("loads from elsewhere");
	}

	// ── Installing ──────────────────────────────────────────────────────────

	private sealed class World
	{
		public Dictionary<string, InstalledPackageRecord> Installed { get; } = [];
		public List<PackageRevisionRecord> Revisions { get; } = [];
		public IPackageInstallService Inner { get; } = Substitute.For<IPackageInstallService>();
		public IPackageRegistryService Registry { get; } = Substitute.For<IPackageRegistryService>();
		public PortalLayoutStyleService Layouts { get; } = new(new InMemoryData());
		public PackageKindInstallService Installer { get; }

		public World()
		{
			var registry = Registry;
			registry.GetPackageDependenciesAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			registry.GetAllPackageDependenciesAsync().Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			registry.GetInstalledPackageAsync(Arg.Any<string>()).Returns(call =>
				Task.FromResult(Installed.TryGetValue(call.Arg<string>(), out var found) ? new Found<InstalledPackageRecord>(found) : new NotFound()));
			registry.GetInstalledPackagesAsync().Returns(_ => Task.FromResult<IReadOnlyList<InstalledPackageRecord>>(Installed.Values.ToList()));
			registry.GetPackageDependentsAsync(Arg.Any<string>()).Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>([]));
			registry.When(r => r.UpsertInstalledPackageAsync(Arg.Any<InstalledPackageRecord>()))
				.Do(call => Installed[call.Arg<InstalledPackageRecord>().Id] = call.Arg<InstalledPackageRecord>());
			registry.When(r => r.RemoveInstalledPackageAsync(Arg.Any<string>())).Do(call => Installed.Remove(call.Arg<string>()));
			registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(call => Revisions.Add(call.Arg<PackageRevisionRecord>()));
			Installer = new PackageKindInstallService(Inner, registry, new PackageOperationGate(),
				new EngineVersion(new PackageVersion(1, 2, 0)), [new LayoutStylePackageHandler(Layouts)]);
		}

		public async Task<Result<PackageApplyResult>> ApplyAsync(string yaml, Files? files = null)
			=> await Installer.ApplyAsync(Parse(yaml).Expect<ParsedPackageManifest>().Manifest,
				new PackageApplyRequest(new PackageApplySource("file:///srv/layouts", "layout-gazette/", "abc123", "main"),
					new Dictionary<string, string>(), []), fileSource: files ?? Source());
	}

	[Test]
	public async Task InstallingAddsTheLayoutStylesForStaffToTry()
	{
		var world = new World();

		var applied = (await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Added layout style Gazette. Try it in Admin › Portal › Layout styles.");
		var listed = (await world.Layouts.GetLayoutsAsync()).Layouts.Single(l => l.Id == "gazette");
		await Assert.That(listed.Package).IsEqualTo("layout-gazette");
		await Assert.That(listed.PackageVersion).IsEqualTo("1.0.0");
		await Assert.That(listed.Stylesheet).IsEqualTo(Css);
		await Assert.That(world.Installed["layout-gazette"].Kind).IsEqualTo(PackageKind.LayoutStyle);
		await Assert.That(world.Revisions.Single().Kind).IsEqualTo(PackageRevisionKind.Install);
	}

	[Test]
	public async Task ThePlanShowsEachLayoutStyleWithItsShell()
	{
		var world = new World();
		var manifest = (await PackageThemeFiles.LoadAsync(Parse(Manifest()).Expect<ParsedPackageManifest>().Manifest, Source()))
			.Expect<PackageManifest>();

		var plan = await world.Installer.PlanAsync(manifest);

		await Assert.That(plan.IsBlocked).IsFalse();
		var change = plan.Layouts!.Single();
		await Assert.That(change.Action).IsEqualTo(PackageThemeAction.Add);
		await Assert.That(change.Shell).IsEqualTo(LayoutShells.Masthead);
	}

	[Test]
	public async Task ALayoutStyleWithABuiltInIdIsBlocked()
	{
		var world = new World();

		var error = (await world.ApplyAsync(Manifest(layouts: Layout("codex", "Gazette")))).Expect<Error<string>>();

		await Assert.That(error.Value).IsEqualTo("Plan is blocked: layout style codex: 'codex' is a built-in layout style's id.");
		await Assert.That(world.Installed).IsEmpty();
	}

	[Test]
	public async Task AnUpgradeDropsWhatTheVersionNoLongerShipsAndForgetsItsPlayers()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(layouts: Layout("gazette", "Gazette") + "\n" + Layout("gazette-dark", "Gazette Dark")));
		await world.Layouts.SetChoosableAsync(["gazette-dark"]);
		await world.Layouts.SetAccountChoiceAsync("acct-1", "gazette-dark");

		var applied = (await world.ApplyAsync(Manifest("1.1.0", layouts: Layout("gazette", "Gazette")))).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Updated layout style Gazette.");
		await Assert.That(applied.Notes).Contains("Removed layout style Gazette Dark. Players who chose it see the game default.");
		await Assert.That((await world.Layouts.GetLayoutsAsync()).Choosable).IsEmpty();
		await Assert.That((await world.Layouts.GetAccountChoiceAsync("acct-1")).LayoutId).IsNull();
		await Assert.That(world.Revisions.Last().Kind).IsEqualTo(PackageRevisionKind.Upgrade);
	}

	[Test]
	public async Task AnUpgradeCannotDropTheDefault()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(layouts: Layout("gazette", "Gazette") + "\n" + Layout("gazette-dark", "Gazette Dark")));
		await world.Layouts.SetDefaultAsync("gazette-dark");

		var error = (await world.ApplyAsync(Manifest("1.1.0", layouts: Layout("gazette", "Gazette")))).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("Gazette Dark is the game default and this version drops it.");
		await Assert.That(world.Installed["layout-gazette"].Version).IsEqualTo("1.0.0");
	}

	[Test]
	public async Task UninstallingWhileALayoutStyleIsTheDefaultIsRefused()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());
		await world.Layouts.SetDefaultAsync("gazette");

		var refused = (await world.Installer.UninstallAsync("layout-gazette")).Expect<Error<string>>();

		await Assert.That(refused.Value).IsEqualTo("Cannot uninstall 'layout-gazette': Gazette is the game default. Choose another layout style "
			+ "first, or force-remove it and Rail takes its place.");
		await Assert.That(world.Installed.ContainsKey("layout-gazette")).IsTrue();
	}

	[Test]
	public async Task ForceRemovingTheDefaultGivesItsPlaceBackToRail()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());
		await world.Layouts.SetDefaultAsync("gazette");

		(await world.Installer.UninstallAsync("layout-gazette", force: true)).Expect<Success>();

		await Assert.That((await world.Layouts.GetLayoutsAsync()).DefaultLayoutId).IsEqualTo(BuiltInLayoutStyles.RailId);
		await Assert.That((await world.Layouts.GetLayoutsAsync()).Layouts.Any(l => l.Package is not null)).IsFalse();
		await Assert.That(world.Installed).IsEmpty();
		await world.Inner.DidNotReceiveWithAnyArgs().UninstallAsync(default!);
	}

	[Test]
	public async Task AFailedUninstallPutsBackTheDefaultAndThePlayersChoices()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());
		await world.Layouts.SetDefaultAsync("gazette");
		await world.Layouts.SetChoosableAsync(["gazette"]);
		await world.Layouts.SetAccountChoiceAsync("acct-1", "gazette");
		world.Registry.When(r => r.RemoveInstalledPackageAsync("layout-gazette")).Do(_ => throw new InvalidOperationException("disk full"));

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await world.Installer.UninstallAsync("layout-gazette", force: true));

		var after = await world.Layouts.GetLayoutsAsync();
		await Assert.That(after.DefaultLayoutId).IsEqualTo("gazette");
		await Assert.That(after.Choosable).IsEquivalentTo(["gazette"]);
		await Assert.That((await world.Layouts.GetAccountChoiceAsync("acct-1")).LayoutId).IsEqualTo("gazette");
	}

	[Test]
	public async Task AFailedUpgradePutsBackWhatItDroppedAndThePlayersWhoChoseIt()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(layouts: Layout("gazette", "Gazette") + "\n" + Layout("gazette-dark", "Gazette Dark")));
		await world.Layouts.SetChoosableAsync(["gazette-dark"]);
		await world.Layouts.SetAccountChoiceAsync("acct-1", "gazette-dark");
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ => throw new InvalidOperationException("disk full"));

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await world.ApplyAsync(Manifest("1.1.0", layouts: Layout("gazette", "Gazette"))));

		var after = await world.Layouts.GetLayoutsAsync();
		await Assert.That(after.Layouts.Select(l => l.Id)).Contains("gazette-dark");
		await Assert.That(after.Choosable).IsEquivalentTo(["gazette-dark"]);
		await Assert.That((await world.Layouts.GetAccountChoiceAsync("acct-1")).LayoutId).IsEqualTo("gazette-dark");
		await Assert.That(world.Installed["layout-gazette"].Version).IsEqualTo("1.0.0");
	}

	[Test]
	public async Task AFailedUpgradeKeepsALayoutStyleStaffMadeWithTheDroppedName()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(layouts: Layout("gazette", "Gazette") + "\n" + Layout("dark-gazette", "Gazette Dark")));
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ =>
		{
			world.Layouts.CreateAsync(new PortalLayoutStyleRequest("gazette dark", LayoutShells.Codex, new PortalLayoutSettings()))
				.AsTask().GetAwaiter().GetResult().Expect<PortalLayoutStyle>();
			throw new InvalidOperationException("disk full");
		});

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await world.ApplyAsync(Manifest("1.1.0", layouts: Layout("gazette", "Gazette"))));

		var named = (await world.Layouts.GetLayoutsAsync()).Layouts
			.Where(l => string.Equals(l.Name, "Gazette Dark", StringComparison.OrdinalIgnoreCase)).ToList();
		await Assert.That(named).Count().IsEqualTo(1);
		await Assert.That(named[0].Package).IsNull();
	}

	[Test]
	public async Task AFailedUpgradeKeepsAChoiceAPlayerClearedMeanwhile()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());
		await world.Layouts.SetChoosableAsync(["gazette"]);
		await world.Layouts.SetAccountChoiceAsync("acct-1", "gazette");
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ =>
		{
			world.Layouts.SetAccountChoiceAsync("acct-1", null).AsTask().GetAwaiter().GetResult();
			world.Layouts.SetChoosableAsync([]).AsTask().GetAwaiter().GetResult();
			throw new InvalidOperationException("disk full");
		});

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await world.ApplyAsync(Manifest("1.1.0")));

		await Assert.That((await world.Layouts.GetAccountChoiceAsync("acct-1")).LayoutId).IsNull();
		await Assert.That((await world.Layouts.GetLayoutsAsync()).Choosable).IsEmpty();
	}

	[Test]
	public async Task AFailedUpgradeKeepsAChoiceAPlayerClearedAfterItsLayoutStyleWasDropped()
	{
		var world = new World();
		await world.ApplyAsync(Manifest(layouts: Layout("gazette", "Gazette") + "\n" + Layout("gazette-dark", "Gazette Dark")));
		await world.Layouts.SetChoosableAsync(["gazette-dark"]);
		await world.Layouts.SetAccountChoiceAsync("acct-1", "gazette-dark");
		await world.Layouts.SetAccountChoiceAsync("acct-2", "gazette-dark");
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ =>
		{
			world.Layouts.SetAccountChoiceAsync("acct-1", null).AsTask().GetAwaiter().GetResult();
			throw new InvalidOperationException("disk full");
		});

		await Assert.ThrowsAsync<InvalidOperationException>(async () => await world.ApplyAsync(Manifest("1.1.0", layouts: Layout("gazette", "Gazette"))));

		await Assert.That((await world.Layouts.GetAccountChoiceAsync("acct-1")).LayoutId).IsNull();
		await Assert.That((await world.Layouts.GetAccountChoiceAsync("acct-2")).LayoutId).IsEqualTo("gazette-dark");
	}

	[Test]
	public async Task AFailedPruneLeavesTheInstallStandingWithANote()
	{
		var world = new World();
		world.Registry.PrunePackageRevisionsAsync(Arg.Any<string>(), Arg.Any<int>())
			.Returns(Task.FromException(new InvalidOperationException("disk full")));

		var applied = (await world.ApplyAsync(Manifest())).Expect<PackageApplyResult>();

		await Assert.That(applied.Notes).Contains("Installed, but older revisions could not be removed: disk full");
		await Assert.That(world.Installed["layout-gazette"].Version).IsEqualTo("1.0.0");
	}

	[Test]
	public async Task ADependencyThatMakesALoopIsRefusedBeforeAnythingIsWritten()
	{
		var world = new World();
		world.Installed["layout-extras"] = new InstalledPackageRecord("layout-extras", "1.0.0", "file:///srv/layouts", "layout-extras/",
			"abc123", "main", DateTimeOffset.UnixEpoch, 1);
		world.Registry.GetAllPackageDependenciesAsync().Returns(Task.FromResult<IReadOnlyList<PackageDependencyRecord>>(
			[new PackageDependencyRecord("layout-extras", "layout-gazette", ">=1.0")]));

		var error = (await world.ApplyAsync(Manifest(extra: """
			depends:
			  - layout-extras: ">=1.0"
			"""))).Expect<Error<string>>();

		await Assert.That(error.Value).StartsWith("Plan is blocked: its dependencies make a loop:");
		await Assert.That((await world.Layouts.GetLayoutsAsync()).Layouts.Any(l => l.Package is not null)).IsFalse();
		await Assert.That(world.Installed.ContainsKey("layout-gazette")).IsFalse();
	}

	[Test]
	public async Task PreferencesAreRefused()
		=> await Assert.That(Errors(Manifest(extra: """
			preferences:
			  look:
			    label: Look
			"""))).Contains("preferences: A layout style package ships layout styles only. Remove 'preferences'.");

	[Test]
	public async Task AFailedPutBackStillRestoresTheLayoutStylesAndKeepsBothFailures()
	{
		var world = new World();
		world.Registry.When(r => r.AddPackageRevisionAsync(Arg.Any<PackageRevisionRecord>())).Do(_ => throw new InvalidOperationException("disk full"));
		world.Registry.When(r => r.RemoveInstalledPackageAsync(Arg.Any<string>())).Do(_ => throw new InvalidOperationException("still full"));

		var thrown = await Assert.ThrowsAsync<AggregateException>(async () => await world.ApplyAsync(Manifest()));

		await Assert.That(thrown!.InnerExceptions.Select(e => e.Message)).IsEquivalentTo(["disk full", "still full"]);
		await Assert.That((await world.Layouts.GetLayoutsAsync()).Layouts.Any(l => l.Package is not null)).IsFalse();
	}

	[Test]
	public async Task ASettingNamedByANumberIsRefused()
		=> await Assert.That(Errors(Manifest(layouts: """
			  - id: gazette
			    name: Gazette
			    shell: masthead
			    settings:
			      !!int 1: full
			      "1": plain
			"""))).Contains("layout_styles[0].settings: Each setting's name is text, such as width or footer.");

	[Test]
	public async Task ALayoutPackageCannotBeRolledBack()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());

		var refused = (await world.Installer.RollbackAsync("layout-gazette", 1)).Expect<Error<string>>();

		await Assert.That(refused.Value).StartsWith("Cannot roll back 'layout-gazette': a layout style package's revisions do not keep");
	}

	[Test]
	public async Task StaffCannotEditOrDeleteAPackagedLayoutStyle()
	{
		var world = new World();
		await world.ApplyAsync(Manifest());

		var edit = (await world.Layouts.UpdateAsync("gazette", new PortalLayoutStyleRequest("Gazette", LayoutShells.Codex, new PortalLayoutSettings(), null)))
			.Expect<Error<string>>();
		var delete = (await world.Layouts.DeleteAsync("gazette")).Expect<Error<string>>();

		await Assert.That(edit.Value).IsEqualTo(
			"Gazette comes from the layout-gazette package, which is the only thing that changes it. Duplicate it to make one of your own.");
		await Assert.That(delete.Value).IsEqualTo("Gazette comes from the layout-gazette package. Uninstall the package to remove it.");
	}

	[Test]
	public async Task OtherKindsGoToThePackageInstaller()
	{
		var world = new World();
		var manifest = new PackageManifestService().ParseManifest("""
			format: "1.29"
			package: plain
			title: Plain
			version: 1.0.0
			objects:
			  - ref: core
			    type: thing
			    name: Core
			""").Expect<ParsedPackageManifest>().Manifest;
		var request = new PackageApplyRequest(new PackageApplySource("r", "p", "c", "b"), new Dictionary<string, string>(), []);
		world.Inner.ApplyAsync(manifest, request, Arg.Any<CancellationToken>(), null)
			.Returns(new PackageApplyResult(1, new Dictionary<string, string>(), []));

		(await world.Installer.ApplyAsync(manifest, request)).Expect<PackageApplyResult>();
		await world.Inner.Received(1).ApplyAsync(manifest, request, Arg.Any<CancellationToken>(), null);
	}

	private sealed class InMemoryData : IExpandedObjectDataService
	{
		private readonly Dictionary<string, string> _server = [];

		public ValueTask<T?> GetExpandedDataAsync<T>(SharpObject obj) where T : class => throw new NotSupportedException();

		public ValueTask SetExpandedDataAsync<T>(T data, SharpObject obj, bool ignoreNull = false) where T : class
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
