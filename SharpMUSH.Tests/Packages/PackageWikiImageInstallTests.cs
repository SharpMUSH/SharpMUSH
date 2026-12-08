using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// The pictures a package lists under <c>images:</c> (format 1.26), installed against the real world: stored with the
/// game's media, shown by the pages and settings that name them, kept by an upgrade that leaves them alone, and deleted
/// once nothing shows them. These tests set <c>wiki_home_image</c>, which one package at a time may own, so they take
/// turns.
/// </summary>
[NotInParallel(nameof(PackageWikiImageInstallTests))]
public class PackageWikiImageInstallTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IPackageInstallService Installer => Services.GetRequiredService<IPackageInstallService>();
	private IWikiService Wiki => Services.GetRequiredService<IWikiService>();
	private IWikiAssetService Assets => Services.GetRequiredService<IWikiAssetService>();
	private IConfigOptionWriter Config => Services.GetRequiredService<IConfigOptionWriter>();
	private IPackageRegistryService Registry => (IPackageRegistryService)Services.GetRequiredService<ISharpDatabase>();

	private static readonly byte[] Harbour = Png(1);
	private static readonly byte[] Map = Png(2);

	/// <summary>A PNG signature and a distinct tail: what the package's reader checks is that a .png starts as one.</summary>
	private static byte[] Png(byte tail) => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0, tail];

	private sealed class Files(Dictionary<string, byte[]> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> Task.FromResult(files.TryGetValue(path, out var bytes) ? bytes : null);
	}

	private static Files Source(byte[]? map = null)
		=> new(new Dictionary<string, byte[]> { ["images/harbour.png"] = Harbour, ["images/map.png"] = map ?? Map });

	private static string FreshId() => "wim" + Guid.NewGuid().ToString("N")[..10];

	private static PackageManifest Manifest(string id, string version, bool banner = true,
		string harbour = "![The harbour](images/harbour.png)")
		=> new PackageManifestService().ParseManifest($$"""
			format: "1.26"
			package: {{id}}
			title: Pictures {{id}}
			version: "{{version}}"
			{{(banner ? "settings:\n  wiki_home_image: images/harbour.png" : "")}}
			wiki:
			  - page: main:{{id}}_harbour
			    title: Harbour {{id}}
			    markdown: "{{harbour}}"
			  - page: main:{{id}}_map
			    title: Map {{id}}
			    markdown: "![The coast](./images/map.png)"
			images: [images/harbour.png, images/map.png]
			""") switch
		{
			ParsedPackageManifest parsed => parsed.Manifest,
			PackageManifestFailure failure => throw new InvalidOperationException(
				string.Join("; ", failure.Issues.Select(issue => $"{issue.Path}: {issue.Message}"))),
		};

	private Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, Files files, params PackageConflictDecision[] decisions)
		=> Installer.ApplyAsync(manifest, new PackageApplyRequest(
			new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", $"{manifest.Name}/", "commit-1", "main"),
			new Dictionary<string, string>(), decisions), fileSource: files);

	private async Task<PackageChangeset> PlanAsync(PackageManifest manifest, Files files)
		=> await Installer.PlanAsync((await PackageThemeFiles.LoadAsync(manifest, files)).Expect<PackageManifest>());

	private async Task<WikiPage> PageAsync(string slug) => (await Wiki.GetBySlugAsync(slug, WikiNamespace.Main)).Expect<WikiPage>();

	private async Task<WikiAsset> ShownAsync(WikiPage page)
		=> (await Assets.FindAsync(PackageWikiImages.AssetIds(page.MarkdownSource).Single())).Expect<WikiAsset>();

	private async Task UninstallAsync(string id)
	{
		if (await Registry.GetInstalledPackageAsync(id) is InstalledPackageRecord)
		{
			(await Installer.UninstallAsync(id)).Expect<Success>();
		}
	}

	[Test]
	public async Task InstallStoresThePicturesAndPointsPagesAndTheBannerAtThem()
	{
		var id = FreshId();
		var plan = await PlanAsync(Manifest(id, "1.0.0"), Source());
		await Assert.That(plan.IsBlocked).IsFalse();
		await Assert.That(plan.Settings!.Single(setting => setting.Option == "wiki_home_image").Value).IsEqualTo("images/harbour.png")
			.Because("the review names a picture the game has yet to store by its path in the package");
		await Assert.That(plan.Images!.Select(line => (line.File, line.Action)))
			.IsEquivalentTo(new[] { ("images/harbour.png", PackageImageAction.Add), ("images/map.png", PackageImageAction.Add) });

		WikiAsset harbour;
		try
		{
			var applied = (await ApplyAsync(Manifest(id, "1.0.0"), Source())).Expect<PackageApplyResult>();
			await Assert.That(applied.Notes).Contains("Stored 2 pictures with the game's media.");

			var page = await PageAsync($"{id}_harbour");
			harbour = await ShownAsync(page);
			await Assert.That(page.MarkdownSource).IsEqualTo($"![The harbour](/api/wiki-assets/{harbour.Id}/harbour.png)");
			await Assert.That(harbour.Private).IsTrue();
			await Assert.That(harbour.UploaderDbref).IsEqualTo($"#{DatabaseOptions.SeededPackageManager}");
			await Assert.That(await Config.CurrentTextAsync(nameof(WikiOptions.HomeImage)))
				.IsEqualTo($"/api/wiki-assets/{harbour.Id}/harbour.png");
			var map = await ShownAsync(await PageAsync($"{id}_map"));
			await Assert.That(map.FileName).IsEqualTo("map.png");
		}
		finally
		{
			await UninstallAsync(id);
		}

		await Assert.That((await Assets.FindAsync(harbour.Id)).Value).IsTypeOf<NotFound>().Because("nothing shows it after the uninstall");
		await Assert.That(await Config.CurrentTextAsync(nameof(WikiOptions.HomeImage)) ?? "").IsEqualTo("");
	}

	[Test]
	public async Task AnUpgradeKeepsAnUnchangedPictureAndReplacesAChangedOne()
	{
		var id = FreshId();
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", banner: false), Source())).Expect<PackageApplyResult>();
			var harbourPage = await PageAsync($"{id}_harbour");
			var harbour = await ShownAsync(harbourPage);
			var oldMap = await ShownAsync(await PageAsync($"{id}_map"));

			var plan = await PlanAsync(Manifest(id, "1.1.0", banner: false), Source(map: Png(3)));
			await Assert.That(plan.Images!.Select(line => (line.File, line.Action))).IsEquivalentTo(new[]
			{
				("images/harbour.png", PackageImageAction.Unchanged), ("images/map.png", PackageImageAction.Update),
				("map.png", PackageImageAction.Remove)
			});
			await Assert.That(plan.Wiki!.Single(change => change.Page == $"{id}_harbour").Action).IsEqualTo(PackageWikiAction.NoChange);

			(await ApplyAsync(Manifest(id, "1.1.0", banner: false), Source(map: Png(3)))).Expect<PackageApplyResult>();

			var harbourAfter = await PageAsync($"{id}_harbour");
			await Assert.That(harbourAfter.RevisionNumber).IsEqualTo(harbourPage.RevisionNumber);
			await Assert.That((await ShownAsync(harbourAfter)).Id).IsEqualTo(harbour.Id);
			var newMap = await ShownAsync(await PageAsync($"{id}_map"));
			await Assert.That(newMap.Id).IsNotEqualTo(oldMap.Id);
			await Assert.That((await Assets.FindAsync(oldMap.Id)).Value).IsTypeOf<NotFound>();
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task APictureAPageStaffKeptStillShowsStaysAfterUninstall()
	{
		var id = FreshId();
		WikiAsset harbour;
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", banner: false), Source())).Expect<PackageApplyResult>();
			var page = await PageAsync($"{id}_harbour");
			harbour = await ShownAsync(page);
			(await Wiki.UpdateAsync(page.Id, page.MarkdownSource + "\n\nThe harbour at dawn.\n", "#1", "staff edit")).Expect<WikiPage>();
		}
		finally
		{
			await UninstallAsync(id);
		}

		await Assert.That((await Assets.FindAsync(harbour.Id)).Value).IsTypeOf<WikiAsset>().Because("the page staff changed stays and shows it");
		var kept = await PageAsync($"{id}_harbour");
		await Wiki.DeleteAsync(kept.Id, "#1");
	}

	[Test]
	public async Task RollbackIsRefusedWhileThePagesShowStoredPictures()
	{
		var id = FreshId();
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", banner: false), Source())).Expect<PackageApplyResult>();
			(await ApplyAsync(Manifest(id, "1.1.0", banner: false), Source(map: Png(3)))).Expect<PackageApplyResult>();

			var error = (await Installer.RollbackAsync(id, 1)).Expect<Error<string>>();
			await Assert.That(error.Value).Contains("a revision does not keep them");
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task APageMergedByHandShowsTheNewPicturesWhereTheGameStoresThem()
	{
		var id = FreshId();
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", banner: false, harbour: "The harbour."), Source())).Expect<PackageApplyResult>();
			var page = await PageAsync($"{id}_harbour");
			(await Wiki.UpdateAsync(page.Id, "The harbour, by staff.", "#1", "staff edit")).Expect<WikiPage>();

			var next = Manifest(id, "1.1.0", banner: false, harbour: "The harbour. ![The harbour](images/harbour.png)");
			var plan = await PlanAsync(next, Source());
			var conflict = plan.Wiki!.Single(change => change.Action == PackageWikiAction.Conflict);
			await Assert.That(conflict.NewMarkdown).IsEqualTo("The harbour. ![The harbour](images/harbour.png)");

			(await ApplyAsync(next, Source(), new PackageConflictDecision(conflict.TargetRef, conflict.Page,
				PackageConflictResolution.UseCustom, "The harbour, by staff. ![The harbour](images/harbour.png)"))).Expect<PackageApplyResult>();

			var merged = await PageAsync($"{id}_harbour");
			var harbour = await ShownAsync(merged);
			await Assert.That(merged.MarkdownSource).IsEqualTo($"The harbour, by staff. ![The harbour](/api/wiki-assets/{harbour.Id}/harbour.png)");
		}
		finally
		{
			await UninstallAsync(id);
		}
	}
}
