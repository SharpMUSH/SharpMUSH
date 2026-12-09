using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A package's stylesheets through the install service on a real world, and the sheet the portal reads
/// (<c>api/package-styles.css</c>): an apply stores what was checked, an update and a rollback replace it, an uninstall
/// takes it away, and a package that depends on another follows it.
/// </summary>
public class PackageStyleInstallTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IPackageInstallService Installer => Services.GetRequiredService<IPackageInstallService>();
	private IPackageRegistryService Registry => Services.GetRequiredService<IPackageRegistryService>();

	private static string NewId(string prefix)
		=> prefix + "-" + new string([.. TestIsolationHelpers.GenerateUniqueName("c").Where(char.IsAsciiLetterOrDigit)]).ToLowerInvariant();

	private static PackageApplyRequest Request(string id) => new(
		new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", $"{id}/", "commit-1", "main"),
		new Dictionary<string, string>(), []);

	private sealed class Files(Dictionary<string, string> files) : IPackageFileSource
	{
		public Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
			=> Task.FromResult(files.TryGetValue(path, out var text) ? Encoding.UTF8.GetBytes(text) : null);
	}

	private static PackageManifest Styled(string id, string version, string depends = "") => new PackageManifestService().ParseManifest($"""
		format: "1.28"
		package: {id}
		title: Styled
		version: "{version}"
		{depends}
		objects:
		  - ref: thing
		    type: thing
		    name: Styled {id}
		styles:
		  - card.css
		""").Expect<ParsedPackageManifest>().Manifest;

	private Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, string css)
		=> Installer.ApplyAsync(manifest, Request(manifest.Name), fileSource: new Files(new() { ["card.css"] = css }));

	private async Task<(HttpStatusCode Status, string Body, string? ETag)> SheetAsync(string? ifNoneMatch = null)
	{
		using var client = WebAppFactoryArg.CreateHttpClient();
		using var request = new HttpRequestMessage(HttpMethod.Get, "api/package-styles.css");
		if (ifNoneMatch is not null)
		{
			request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
		}

		using var response = await client.SendAsync(request);
		return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.ETag?.Tag);
	}

	private static string Block(string id, string css)
		=> $"@scope ([data-package=\"{id}\"]) to (:scope [data-package]) {{\n{css}\n}}";

	[Test]
	public async Task AnApplyStoresTheCssAndThePortalSheetScopesItToThePackage()
	{
		var id = NewId("styled");
		try
		{
			(await ApplyAsync(Styled(id, "1.0.0"), ".card.card { padding: var(--space-4); }")).Expect<PackageApplyResult>();

			var installed = (await Registry.GetInstalledPackageAsync(id)).Expect<InstalledPackageRecord>();
			await Assert.That(installed.Styles).IsEqualTo(".card.card { padding: var(--space-4); }");

			var (status, body, etag) = await SheetAsync();
			await Assert.That(status).IsEqualTo(HttpStatusCode.OK);
			await Assert.That(body).Contains(Block(id, ".card.card { padding: var(--space-4); }"));
			await Assert.That(etag).IsNotNull();
		}
		finally
		{
			await Installer.UninstallAsync(id, force: true);
		}
	}

	[Test]
	public async Task TheReviewSaysWhetherTheStylesheetIsNewChangedOrKept()
	{
		var id = NewId("reviewed");
		try
		{
			static PackageManifest Loaded(PackageManifest manifest, string css)
				=> manifest with { Styles = [new PackageStyleFile("card.css") { Css = css }] };

			var first = await Installer.PlanAsync(Loaded(Styled(id, "1.0.0"), ".a { gap: 1px; }"));
			await Assert.That(first.Notes).Contains(note => note.StartsWith("Adds its portal stylesheet (card.css)", StringComparison.Ordinal));

			(await ApplyAsync(Styled(id, "1.0.0"), ".a { gap: 1px; }")).Expect<PackageApplyResult>();
			var same = await Installer.PlanAsync(Loaded(Styled(id, "1.0.1"), ".a { gap: 1px; }"));
			await Assert.That(same.Notes).Contains(note => note.StartsWith("Keeps its portal stylesheet", StringComparison.Ordinal));
			var changed = await Installer.PlanAsync(Loaded(Styled(id, "1.1.0"), ".a { gap: 2px; }"));
			await Assert.That(changed.Notes).Contains(note => note.StartsWith("Replaces its portal stylesheet", StringComparison.Ordinal));
		}
		finally
		{
			await Installer.UninstallAsync(id, force: true);
		}
	}

	[Test]
	public async Task CssThatFailsTheChecksStopsTheApply()
	{
		var id = NewId("unstyled");
		var error = (await ApplyAsync(Styled(id, "1.0.0"), ".a { x: 1; } } body { color: red; }")).Expect<Error<string>>();

		await Assert.That(error.Value).Contains("card.css");
		await Assert.That(await Registry.GetInstalledPackageAsync(id) is NotFound).IsTrue();
	}

	[Test]
	public async Task AnUpdateAndARollbackReplaceTheCssAndAnUninstallTakesItAway()
	{
		var id = NewId("restyled");
		(await ApplyAsync(Styled(id, "1.0.0"), ".one { gap: 1px; }")).Expect<PackageApplyResult>();
		var first = (await Registry.GetInstalledPackageAsync(id)).Expect<InstalledPackageRecord>().CurrentRevision;
		(await ApplyAsync(Styled(id, "1.1.0"), ".two { gap: 2px; }")).Expect<PackageApplyResult>();
		await Assert.That((await SheetAsync()).Body).Contains(Block(id, ".two { gap: 2px; }"));

		(await Installer.RollbackAsync(id, first)).Expect<PackageRollbackResult>();
		await Assert.That((await Registry.GetInstalledPackageAsync(id)).Expect<InstalledPackageRecord>().Styles).IsEqualTo(".one { gap: 1px; }");
		await Assert.That((await SheetAsync()).Body).Contains(Block(id, ".one { gap: 1px; }"));

		(await Installer.UninstallAsync(id)).Expect<Success>();
		await Assert.That((await SheetAsync()).Body).DoesNotContain($"[data-package=\"{id}\"]");
	}

	[Test]
	public async Task APackageFollowsThePackageItDependsOn()
	{
		// The dependent's id sorts first, so only the dependency puts it second.
		var dependency = NewId("zz-base");
		var dependent = NewId("aa-addon");
		try
		{
			(await ApplyAsync(Styled(dependency, "1.0.0"), ".base { gap: 1px; }")).Expect<PackageApplyResult>();
			(await ApplyAsync(Styled(dependent, "1.0.0", $"depends:\n  - {dependency}: \">=1.0.0\""),
				".addon { gap: 2px; }")).Expect<PackageApplyResult>();

			var body = (await SheetAsync()).Body;
			await Assert.That(body.IndexOf($"[data-package=\"{dependency}\"]", StringComparison.Ordinal))
				.IsLessThan(body.IndexOf($"[data-package=\"{dependent}\"]", StringComparison.Ordinal));
		}
		finally
		{
			await Installer.UninstallAsync(dependent, force: true);
			await Installer.UninstallAsync(dependency, force: true);
		}
	}

	[Test]
	public async Task AGlobalSheetIsServedUnscopedAndGoesWithTheUninstall()
	{
		var id = NewId("sitewide");
		var manifest = new PackageManifestService().ParseManifest($"""
			format: "1.28"
			package: {id}
			title: Site look
			version: "1.0.0"
			objects:
			  - ref: thing
			    type: thing
			    name: Site {id}
			global_styles:
			  - site.css
			""").Expect<ParsedPackageManifest>().Manifest;
		var css = $".{id}-banner {{ gap: 3px; }}";

		var plan = await Installer.PlanAsync(manifest with { Styles = [new PackageStyleFile("site.css") { Css = css, Global = true }] });
		await Assert.That(plan.Notes).Contains(note => note.StartsWith("Adds its global portal stylesheet (site.css)", StringComparison.Ordinal));

		(await Installer.ApplyAsync(manifest, Request(id), fileSource: new Files(new() { ["site.css"] = css }))).Expect<PackageApplyResult>();
		var installed = (await Registry.GetInstalledPackageAsync(id)).Expect<InstalledPackageRecord>();
		await Assert.That(installed.GlobalStyles).IsEqualTo(css);
		await Assert.That(installed.Styles).IsNull();
		await Assert.That((await SheetAsync()).Body).Contains($"/* {id} (global) */\n{css}\n");

		(await Installer.UninstallAsync(id)).Expect<Success>();
		await Assert.That((await SheetAsync()).Body).DoesNotContain(css);
	}

	[Test]
	public async Task TheSameSheetAnswersNotModified()
	{
		var (_, _, etag) = await SheetAsync();
		var (status, _, again) = await SheetAsync(etag);

		// Another test may change what is installed between the two reads; then the sheet is new, never stale.
		await Assert.That(status is HttpStatusCode.NotModified or HttpStatusCode.OK).IsTrue();
		if (status == HttpStatusCode.OK)
		{
			await Assert.That(again).IsNotEqualTo(etag);
		}
	}
}
