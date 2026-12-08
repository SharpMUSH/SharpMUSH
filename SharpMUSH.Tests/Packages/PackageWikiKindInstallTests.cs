using System.Net;
using System.Text.Json;
using SharpMUSH.Configuration.Options;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// A <c>kind: wiki</c> package (format 1.26; 1.27 for <c>listed</c>) installed against the real world: its pages are the game's own wiki, its
/// private pages admit their members, an upgrade merges members as a set, and a game has at most one. A game holds
/// one wiki package at a time, so these tests take turns, and each uninstalls what it installed.
/// </summary>
[NotInParallel([nameof(PackageWikiKindInstallTests), nameof(PackageWikiPinRevertTests)])]
public class PackageWikiKindInstallTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IPackageInstallService Installer => Services.GetRequiredService<IPackageInstallService>();
	private IWikiService Wiki => Services.GetRequiredService<IWikiService>();
	private IConfigOptionWriter Config => Services.GetRequiredService<IConfigOptionWriter>();
	private IRoleRegistryService Roles => Services.GetRequiredService<IRoleRegistryService>();
	private IMediator Mediator => Services.GetRequiredService<IMediator>();
	private IConnectionService Connections => Services.GetRequiredService<IConnectionService>();
	private IPackageRegistryService Registry => (IPackageRegistryService)Services.GetRequiredService<ISharpDatabase>();

	private static string FreshId() => "wkk" + Guid.NewGuid().ToString("N")[..10];

	private static PackageManifest Manifest(string id, string version, string body, string kind = "wiki")
		=> new PackageManifestService().ParseManifest($$"""
			format: "1.27"
			package: {{id}}
			title: Game wiki {{id}}
			kind: {{kind}}
			version: "{{version}}"
			{{body}}
			""") switch
		{
			ParsedPackageManifest parsed => parsed.Manifest,
			PackageManifestFailure failure => throw new InvalidOperationException(
				string.Join("; ", failure.Issues.Select(issue => $"{issue.Path}: {issue.Message}"))),
		};

	private Task<Result<PackageApplyResult>> ApplyAsync(PackageManifest manifest, params PackageConflictDecision[] decisions)
		=> Installer.ApplyAsync(manifest, new PackageApplyRequest(
			new PackageApplySource("https://github.com/SharpMUSH/SharpMUSH-Packages", $"{manifest.Name}/", "commit-1", "main"),
			new Dictionary<string, string>(), decisions));

	private async Task<WikiPage?> PageAsync(string slug, WikiNamespace ns = WikiNamespace.Main)
		=> await Wiki.GetBySlugAsync(slug, ns) is WikiPage page ? page : null;

	private async Task<IReadOnlyList<WikiMember>> MembersAsync(WikiPage page)
		=> (await Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(page.Id))?.Members ?? [];

	private async Task<string> AsAsync(DBRef player, string code)
		=> (await WebAppFactoryArg.FunctionParserFor(player).EvaluateAsync(MarkupText.Plain(code))).ToPlainText();

	private async Task UninstallAsync(string id)
	{
		if (await Registry.GetInstalledPackageAsync(id) is InstalledPackageRecord)
		{
			await Assert.That((await Installer.UninstallAsync(id)).Value).IsTypeOf<Success>();
		}
	}

	private async Task<TestIsolationHelpers.TestPlayer> PlayerAsync(string prefix, params string[] roles)
	{
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Mediator, Connections, prefix);
		foreach (var role in roles.Append(BuiltInRoles.ApprovedSlug))
		{
			await Roles.AssignRoleToObjectAsync(player.DbRef.Number, role);
		}

		await Mediator.Send(new InvalidateGrantsCommand(player.DbRef.Number));
		return player;
	}

	private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
	{
		using var response = await client.GetAsync(path);
		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
		return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
	}

	private static JsonElement Property(JsonElement json, string name)
		=> json.EnumerateObject().Single(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

	/// <summary>Two pinned categories, a page in each, and a page whose title is not its slug.</summary>
	private static string GameWiki(string id, string extra = "")
		=> $$"""
			wiki:
			  - page: main:{{id}}_final_kingdom
			    title: Final Kingdom χ
			    categories: [{{id}}_setting]
			    markdown: The setting.
			  - page: main:{{id}}_earth
			    title: Earth, 1982
			    categories: [{{id}}_worlds]
			    markdown: A world.
			  - page: category:{{id}}_setting
			    title: Setting
			    pin: true
			    markdown: The setting.
			  - page: category:{{id}}_worlds
			    title: Worlds
			    pin: true
			    markdown: Every world.
			{{extra}}
			pin_order: [{{id}}_worlds, {{id}}_setting]
			""";

	[Test]
	public async Task ItsPagesAreTheGameWikiAndItsPinsFollowTheGamesOwn()
	{
		var id = FreshId();
		var pack = "c" + FreshId();
		var pinnedBefore = await Wiki.GetPinnedCategoriesAsync();
		try
		{
			var manifest = Manifest(id, "1.0.0", GameWiki(id));
			var plan = await Installer.PlanAsync(manifest);
			await Assert.That(plan.IsBlocked).IsFalse();
			await Assert.That(plan.Wiki!.Single(w => w.Page == $"{id}_worlds").Changes!).Contains("pinned to the wiki home");
			(await ApplyAsync(manifest)).Expect<PackageApplyResult>();
			(await ApplyAsync(Manifest(pack, "1.0.0", $$"""
				wiki:
				  - page: main:{{pack}}_rules
				    title: Rules {{pack}}
				    categories: [{{pack}}]
				    markdown: A rules reference.
				""", kind: "softcode"))).Expect<PackageApplyResult>();

			// The slug is the manifest's, whatever the title.
			await Assert.That((await PageAsync($"{id}_final_kingdom"))!.Title).IsEqualTo("Final Kingdom χ");
			await Assert.That((await PageAsync($"{id}_earth"))!.Title).IsEqualTo("Earth, 1982");

			// The wiki home pins this package's categories after the ones pinned before, in pin_order.
			var pinned = (await Wiki.GetPinnedCategoriesAsync()).ToList();
			var worlds = pinned.IndexOf($"{id}_worlds");
			var setting = pinned.IndexOf($"{id}_setting");
			await Assert.That(worlds).IsGreaterThanOrEqualTo(0);
			await Assert.That(setting).IsEqualTo(worlds + 1);
			foreach (var earlier in pinnedBefore.Where(pinned.Contains))
			{
				await Assert.That(pinned.IndexOf(earlier)).IsLessThan(worlds);
			}

			using var client = WebAppFactoryArg.CreateHttpClient();
			var navigation = await GetJsonAsync(client, "api/wiki/navigation");
			var collections = Property(navigation, "Collections").EnumerateArray().Select(c => Property(c, "Id").GetString()).ToList();
			await Assert.That(collections).DoesNotContain($"package:{id}");
			await Assert.That(collections).Contains($"package:{pack}");
			await Assert.That(Property(navigation, "Collection").GetString()).IsEqualTo("game");
			var categories = Property(navigation, "Categories").EnumerateArray()
				.ToDictionary(c => Property(c, "Key").GetString()!, c => Property(c, "Pages").GetInt32());
			await Assert.That(categories.GetValueOrDefault($"{id}_worlds")).IsGreaterThanOrEqualTo(1);
			await Assert.That(categories.GetValueOrDefault($"{id}_setting")).IsGreaterThanOrEqualTo(1);
			await Assert.That(categories.ContainsKey(pack)).IsFalse();

			using var missing = await client.GetAsync($"api/wiki/collections/{Uri.EscapeDataString($"package:{id}")}/pages");
			await Assert.That(missing.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
		}
		finally
		{
			await UninstallAsync(pack);
			await UninstallAsync(id);
		}

		var after = await Wiki.GetPinnedCategoriesAsync();
		await Assert.That(after).DoesNotContain($"{id}_worlds");
		await Assert.That(after).DoesNotContain($"{id}_setting");
	}

	[Test]
	public async Task APrivatePageIsReadByItsMembersAndStaffOnly()
	{
		var id = FreshId();
		var role = $"lore-{id}";
		try
		{
			var manifest = Manifest(id, "1.0.0", $$"""
				categories:
				  roles:
				    - name: Lore {{id}}
				      description: Readers of the lore pages.
				roles:
				  - slug: {{role}}
				    name: Lore {{id}}
				    category: Lore {{id}}
				wiki:
				  - page: main:{{id}}_corridors
				    title: Corridors {{id}}
				    markdown: Lore body.
				    private:
				      members: [role:{{role}}/reader]
				""");
			// The review names the lead by name rather than by objid.
			var planned = (await Installer.PlanAsync(manifest)).Wiki!.Single(change => change.Page == $"{id}_corridors");
			await Assert.That(planned.Changes!.Single(line => line.StartsWith("private: ", StringComparison.Ordinal))).Contains("(#7)/lead");
			(await ApplyAsync(manifest)).Expect<PackageApplyResult>();

			var holder = await PlayerAsync("WikiKindHolder", role);
			var outsider = await PlayerAsync("WikiKindOutsider");
			var slug = $"{id}_corridors";

			await Assert.That(await AsAsync(holder.DbRef, $"wiki({slug}, title)")).IsEqualTo($"Corridors {id}");
			await Assert.That(await AsAsync(outsider.DbRef, $"wiki({slug}, title)"))
				.IsEqualTo(SharpMUSH.Library.Definitions.ErrorMessages.Returns.NoSuchWikiPage);
			await Assert.That(await AsAsync(new DBRef(1), $"wiki({slug}, title)")).IsEqualTo($"Corridors {id}");

			var members = (await AsAsync(new DBRef(1), $"wikimembers({slug})")).Split(' ');
			await Assert.That(members).Contains($"role:{role}/reader");
			await Assert.That(members.Count(m => m.EndsWith("/lead", StringComparison.Ordinal))).IsEqualTo(1);
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AnUpgradeKeepsStaffMembersAndEditsAndDropsWhatTheVersionDrops()
	{
		var id = FreshId();
		var role = $"lore-{id}";
		string Version(string body, string members) => $$"""
			categories:
			  roles:
			    - name: Lore {{id}}
			      description: Readers of the lore pages.
			roles:
			  - slug: {{role}}
			    name: Lore {{id}}
			    category: Lore {{id}}
			wiki:
			  - page: main:{{id}}_corridors
			    title: Corridors
			    markdown: |
			{{string.Join('\n', body.Split('\n').Select(line => "      " + line))}}
			    private:
			      members: [{{members}}]
			""";
		const string v1 = "# Corridors\nThe first hall.\nThe second hall.\nThe last hall.";
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", Version(v1, $"role:{role}/reader, role:royalty/reader")))).Expect<PackageApplyResult>();
			var page = (await PageAsync($"{id}_corridors"))!;

			// Staff add a reader and edit the first hall on the portal.
			var reader = await PlayerAsync("WikiKindReader");
			var readerObjid = reader.DbRef.ToString();
			var before = await MembersAsync(page);
			(await Wiki.SetMembersAsync(WikiRuleTarget.ForPage(page.Id), [.. before, new WikiMember(readerObjid, WikiMemberLevel.Reader)], "#1"))
				.Expect<None>();
			(await Wiki.UpdateAsync(page.Id, v1.Replace("The first hall.", "The first hall, lit.") + "\n", "#1", "staff edit"))
				.Expect<WikiPage>();

			// The new version changes the last hall and drops royalty.
			var v2 = Manifest(id, "1.1.0", Version(v1.Replace("The last hall.", "The last hall, sealed."), $"role:{role}/reader"));
			var plan = await Installer.PlanAsync(v2);
			await Assert.That(plan.HasConflicts).IsFalse();
			(await ApplyAsync(v2)).Expect<PackageApplyResult>();

			var merged = (await PageAsync($"{id}_corridors"))!;
			await Assert.That(merged.MarkdownSource).IsEqualTo("# Corridors\nThe first hall, lit.\nThe second hall.\nThe last hall, sealed.\n");
			var principals = (await MembersAsync(merged)).Select(m => m.Principal).ToList();
			await Assert.That(principals).Contains(readerObjid);
			await Assert.That(principals).Contains($"role:{role}");
			await Assert.That(principals).DoesNotContain("role:royalty");
			await Assert.That((await MembersAsync(merged)).Any(m => m is { Level: WikiMemberLevel.Lead, RoleSlug: null })).IsTrue();
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AVersionDroppingPrivateKeepsALeadForTheMembersStaffAdded()
	{
		var id = FreshId();
		string Version(string privateBlock) => $$"""
			wiki:
			  - page: main:{{id}}_vault
			    title: Vault
			    markdown: The vault.
			{{privateBlock}}
			""";
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", Version("    private:\n      members: [role:royalty/reader]")))).Expect<PackageApplyResult>();
			var page = (await PageAsync($"{id}_vault"))!;
			var reader = await PlayerAsync("WikiKindVault");
			(await Wiki.SetMembersAsync(WikiRuleTarget.ForPage(page.Id),
				[.. await MembersAsync(page), new WikiMember(reader.DbRef.ToString(), WikiMemberLevel.Reader)], "#1")).Expect<None>();

			(await ApplyAsync(Manifest(id, "1.1.0", Version("")))).Expect<PackageApplyResult>();

			var members = await MembersAsync((await PageAsync($"{id}_vault"))!);
			await Assert.That(members.Select(m => m.Principal)).Contains(reader.DbRef.ToString());
			await Assert.That(members.Any(m => m is { Level: WikiMemberLevel.Lead, RoleSlug: null })).IsTrue()
				.Because("a private page always keeps a character as its lead");
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AMemberRoleTheVersionStopsDeclaringBlocksThePlan()
	{
		var id = FreshId();
		var role = $"vault-{id}";
		string Version(bool declare) => (declare ? $$"""
			categories:
			  roles:
			    - name: Vault {{id}}
			      description: Keepers of the vault.
			roles:
			  - slug: {{role}}
			    name: Vault {{id}}
			    category: Vault {{id}}
			""" : "") + $$"""

			wiki:
			  - page: main:{{id}}_vault
			    title: Vault
			    markdown: The vault.
			    private:
			      members: [role:{{role}}/reader]
			""";
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", Version(declare: true)))).Expect<PackageApplyResult>();

			var plan = await Installer.PlanAsync(Manifest(id, "1.1.0", Version(declare: false)));
			await Assert.That(plan.IsBlocked).IsTrue();
			await Assert.That(plan.Notes.Any(note => note.Contains($"role:{role}"))).IsTrue();
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AListedPageShowsItsTitle_AndAnUpgradeKeepsTheListedFlagStaffChanged()
	{
		var id = FreshId();
		string Version(bool listed, string body = "Circle business.") => $$"""
			wiki:
			  - page: main:{{id}}_throne
			    title: Lost Throne {{id}}
			    markdown: {{body}}
			    private:
			      members: [role:royalty/reader]
			      listed: {{(listed ? "true" : "false")}}
			""";
		WikiRequirementSet? Set(WikiRequirements requirements, WikiPage page) => requirements.For(WikiRuleTarget.ForPage(page.Id));
		try
		{
			var install = await Installer.PlanAsync(Manifest(id, "1.0.0", Version(listed: true)));
			await Assert.That(install.Wiki!.Single(w => w.Page == $"{id}_throne").Changes!).Contains("listed: every reader sees its title");
			(await ApplyAsync(Manifest(id, "1.0.0", Version(listed: true)))).Expect<PackageApplyResult>();
			var page = (await PageAsync($"{id}_throne"))!;
			await Assert.That(Set(await Wiki.GetRequirementsAsync(), page)!.IsListed).IsTrue();

			// An outsider finds the title and nothing else.
			var outsider = await PlayerAsync("WikiKindListed");
			await Assert.That(await AsAsync(outsider.DbRef, $"wikisearch(Lost Throne {id})")).IsEqualTo($"main:{id}_throne");
			await Assert.That(await AsAsync(outsider.DbRef, $"wikiaccess(main:{id}_throne, read)")).IsEqualTo("0");

			// Staff unlist it; a version that still says listed leaves it as staff left it.
			(await Wiki.SetListedAsync(WikiRuleTarget.ForPage(page.Id), false, "#1")).Expect<None>();
			(await ApplyAsync(Manifest(id, "1.1.0", Version(listed: true, body: "Circle business, revised.")))).Expect<PackageApplyResult>();
			await Assert.That(Set(await Wiki.GetRequirementsAsync(), page)!.IsListed).IsFalse();

			// Staff list it again, as the last version had it; a version that unlists it then unlists it.
			(await Wiki.SetListedAsync(WikiRuleTarget.ForPage(page.Id), true, "#1")).Expect<None>();
			(await ApplyAsync(Manifest(id, "1.2.0", Version(listed: false)))).Expect<PackageApplyResult>();
			await Assert.That(Set(await Wiki.GetRequirementsAsync(), page)!.IsListed).IsFalse();
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AVersionThatUnlistsAPageStaffLeftAloneUnlistsIt_AndUninstallTakesItAway()
	{
		var id = FreshId();
		string Version(bool listed) => $$"""
			wiki:
			  - page: main:{{id}}_circle
			    title: Circle {{id}}
			    markdown: Circle business.
			    private:
			      members: [role:royalty/reader]
			      listed: {{(listed ? "true" : "false")}}
			""";
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", Version(listed: true)))).Expect<PackageApplyResult>();
			var page = (await PageAsync($"{id}_circle"))!;

			var plan = await Installer.PlanAsync(Manifest(id, "1.1.0", Version(listed: false)));
			await Assert.That(plan.Wiki!.Single(w => w.Page == $"{id}_circle").Changes!).Contains("unlisted: only its members see it");
			(await ApplyAsync(Manifest(id, "1.1.0", Version(listed: false)))).Expect<PackageApplyResult>();
			await Assert.That((await Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(page.Id))!.IsListed).IsFalse();

			await Assert.That((await Installer.UninstallAsync(id)).Value).IsTypeOf<Success>();
			await Assert.That(await PageAsync($"{id}_circle")).IsNull();
			await Assert.That((await Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(page.Id))).IsNull();
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AVersionThatMakesAListedPagePublicSaysItGoesPublic_NotThatOnlyMembersSeeIt()
	{
		var id = FreshId();
		var listed = $$"""
			wiki:
			  - page: main:{{id}}_circle
			    title: Circle {{id}}
			    markdown: Circle business.
			    private:
			      members: [role:royalty/reader]
			      listed: true
			""";
		var open = $$"""
			wiki:
			  - page: main:{{id}}_circle
			    title: Circle {{id}}
			    markdown: Circle business.
			""";
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", listed))).Expect<PackageApplyResult>();
			var page = (await PageAsync($"{id}_circle"))!;

			var changes = (await Installer.PlanAsync(Manifest(id, "1.1.0", open))).Wiki!.Single(w => w.Page == $"{id}_circle").Changes!;
			await Assert.That(changes).DoesNotContain("unlisted: only its members see it");
			await Assert.That(changes.Any(line => line.StartsWith("members: -", StringComparison.Ordinal))).IsTrue();

			(await ApplyAsync(Manifest(id, "1.1.0", open))).Expect<PackageApplyResult>();
			var set = (await Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(page.Id));
			await Assert.That(set?.IsListed ?? false).IsFalse();
			await Assert.That(set?.IsPrivate ?? false).IsFalse();
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AGameHasOneWikiPackage()
	{
		var first = FreshId();
		var second = FreshId();
		try
		{
			(await ApplyAsync(Manifest(first, "1.0.0", GameWiki(first)))).Expect<PackageApplyResult>();

			var other = Manifest(second, "1.0.0", GameWiki(second));
			var plan = await Installer.PlanAsync(other);
			await Assert.That(plan.IsBlocked).IsTrue();
			await Assert.That(plan.Notes.Any(note => note.Contains(first))).IsTrue();
			var refused = await ApplyAsync(other);
			await Assert.That(refused.Expect<Error<string>>().Value).Contains(first);
			await Assert.That(await PageAsync($"{second}_earth")).IsNull();

			// Upgrading the installed one is fine.
			await Assert.That((await Installer.PlanAsync(Manifest(first, "1.1.0", GameWiki(first)))).IsBlocked).IsFalse();
		}
		finally
		{
			await UninstallAsync(second);
			await UninstallAsync(first);
		}
	}

	[Test]
	public async Task UninstallKeepsAnEditedPageWithItsMembersAndDeletesTheRest()
	{
		var id = FreshId();
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", GameWiki(id, $$"""
				  - page: main:{{id}}_gm
				    title: GM notes
				    markdown: For staff.
				    private:
				      members: [role:royalty/reader]
				""")))).Expect<PackageApplyResult>();
			var gm = (await PageAsync($"{id}_gm"))!;
			(await Wiki.UpdateAsync(gm.Id, "For staff, edited.\n", "#1", "staff edit")).Expect<WikiPage>();

			await Assert.That((await Installer.UninstallAsync(id)).Value).IsTypeOf<Success>();

			var kept = (await PageAsync($"{id}_gm"))!;
			await Assert.That(kept.Id).IsEqualTo(gm.Id);
			await Assert.That((await MembersAsync(kept)).Select(m => m.Principal)).Contains("role:royalty");
			await Assert.That(await PageAsync($"{id}_earth")).IsNull();
			await Assert.That(await PageAsync($"{id}_worlds", WikiNamespace.Category)).IsNull();
			await Assert.That(await Wiki.GetPinnedCategoriesAsync()).DoesNotContain($"{id}_worlds");
			(await Wiki.DeleteAsync(kept.Id, "#1")).Expect<None>();
		}
		finally
		{
			await UninstallAsync(id);
		}
	}

	[Test]
	public async Task AMemberRoleTheGameLacksBlocksThePlan()
	{
		var id = FreshId();
		var manifest = Manifest(id, "1.0.0", $$"""
			wiki:
			  - page: main:{{id}}_secret
			    title: Secret
			    markdown: Hidden.
			    private:
			      members: [role:nobody-{{id}}/reader]
			""");
		var plan = await Installer.PlanAsync(manifest);
		await Assert.That(plan.IsBlocked).IsTrue();
		await Assert.That(plan.Notes.Any(note => note.Contains($"role:nobody-{id}"))).IsTrue();
		await Assert.That((await ApplyAsync(manifest)).Value).IsTypeOf<Error<string>>();
	}

	[Test]
	public async Task ItSetsTheWikiHomeBanner()
	{
		var id = FreshId();
		try
		{
			(await ApplyAsync(Manifest(id, "1.0.0", $$"""
				settings:
				  wiki_home_title: The world of {{id}}
				  wiki_home_tagline: Setting, worlds, rules and lore.
				""" + "\n" + GameWiki(id)))).Expect<PackageApplyResult>();

			// The test host's options are fixed for the session, so read the stored ones; ServerInfoControllerTests
			// covers how api/server-info reports them.
			await Assert.That(await Config.CurrentTextAsync(nameof(WikiOptions.HomeTitle))).IsEqualTo($"The world of {id}");
			await Assert.That(await Config.CurrentTextAsync(nameof(WikiOptions.HomeTagline))).IsEqualTo("Setting, worlds, rules and lore.");
		}
		finally
		{
			await UninstallAsync(id);
		}

		await Assert.That(await Config.CurrentTextAsync(nameof(WikiOptions.HomeTitle)) ?? "").IsEqualTo("");
	}
}
