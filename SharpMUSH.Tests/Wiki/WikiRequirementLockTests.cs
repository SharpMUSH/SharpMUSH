using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Authentication;

namespace SharpMUSH.Tests.Wiki;

/// <summary>
/// A wiki area may require a lock beside permissions: who passes it acts, everyone else is refused, and a reader who is no
/// object in the game, such as a web visitor, passes none.
/// </summary>
public class WikiRequirementLockTests
{
	private const string StaffLock = "@#12:345/Staff";

	private static WikiReader Reader(string? dbref) => WikiReader.From([PortalPermission.WikiRead, PortalPermission.WikiEdit], dbref);

	private static readonly WikiReader Admin = WikiReader.From([PortalPermission.WikiRead, PortalPermission.WikiAdmin], "#1");

	/// <summary>#42 passes every lock with "Staff" in it; "broken" is not a lock.</summary>
	private sealed class FixedLocks : IWikiReaderLocks
	{
		public ValueTask<IReadOnlySet<string>> PassedAsync(string dbref, IReadOnlyCollection<string> required, CancellationToken ct = default)
			=> ValueTask.FromResult<IReadOnlySet<string>>(dbref == "#42" ? required.Where(key => key.Contains("Staff")).ToHashSet() : new HashSet<string>());

		public ValueTask<Result<string>> BindAsync(string key, string actorDbref, CancellationToken ct = default)
			=> ValueTask.FromResult<Result<string>>(key.Contains("broken") ? new Error<string>($"That is not a lock: {key}") : key.Replace("Jobs", "#12:345"));

		public ValueTask<string> DescribeAsync(string key, string viewerDbref, CancellationToken ct = default) => ValueTask.FromResult(key);
	}

	private static async Task<(WikiStoreService Wiki, WikiAccessService Access, WikiPage Page)> BuildAsync()
	{
		var wiki = InMemoryWikiStore.CreateService();
		var access = new WikiAccessService(wiki, InMemoryRoleRegistry.Seeded(), new PermissionResolver(),
			new FixedBiographyControl(new Dictionary<string, string[]>()), null, new FixedLocks());
		return (wiki, access, (await wiki.CreateAsync("Staff notes", "body", "#1", categories: ["staff"])).Expect<WikiPage>());
	}

	private static Dictionary<WikiAction, IReadOnlyList<string>> Require(WikiAction action, params string[] entries) => new() { [action] = entries };

	[Test]
	public async Task ALockHidesAPageFromThoseWhoFailIt()
	{
		var (_, access, page) = await BuildAsync();
		var set = (await access.SetRequirementsAsync(Admin, "#1", WikiRuleTarget.ForPage(page.Id), Require(WikiAction.Read, "@Jobs/Staff")))
			.Expect<WikiRequirements>();
		await Assert.That(set.For(WikiRuleTarget.ForPage(page.Id))!.For(WikiAction.Read)).IsEquivalentTo(new[] { StaffLock })
			.Because("the lock is kept with the object's objid");

		await Assert.That(await access.CanSeeAsync(Reader("#42"), page)).IsTrue();
		foreach (var outside in new[] { Reader("#43"), Reader(null) })
		{
			await Assert.That(await access.CanSeeAsync(outside, page)).IsFalse();
			await Assert.That((await access.VisibilityAsync(outside)).Admits(page)).IsFalse();
			await Assert.That((await access.DecideAsync(outside, page, WikiAction.Edit)).Allowed).IsFalse().Because("editing needs reading");
			await Assert.That((await access.DecideAsync(outside, page, WikiAction.Read)).Describe()).IsEqualTo($"the page is locked to {StaffLock}");
		}

		await Assert.That((await access.VisibilityAsync(Reader("#42"))).Admits(page)).IsTrue();
		await Assert.That((await access.DecideAsync(Admin, page, WikiAction.Read)).Bypassed).IsTrue();
	}

	[Test]
	public async Task ALockOnACategoryCoversFilingAndCreating()
	{
		var (wiki, access, page) = await BuildAsync();
		(await access.SetRequirementsAsync(Admin, "#1", WikiRuleTarget.ForCategory("vault"), Require(WikiAction.Edit, "Staff/1")))
			.Expect<WikiRequirements>();
		(await access.SetRequirementsAsync(Admin, "#1", WikiRuleTarget.ForCategory("vault"), Require(WikiAction.Create, "Staff/1")))
			.Expect<WikiRequirements>();
		var creator = (string who) => WikiReader.From([PortalPermission.WikiRead, PortalPermission.WikiCreate], who);

		await Assert.That((await access.DecideCategoriesAsync(Reader("#43"), page, ["vault"])).Allowed).IsFalse();
		await Assert.That((await access.DecideCategoriesAsync(Reader("#42"), page, ["vault"])).Allowed).IsTrue();
		await Assert.That((await access.DecideCreateAsync(creator("#43"), "main", ["vault"])).Allowed).IsFalse();
		await Assert.That((await access.DecideCreateAsync(creator("#42"), "main", ["vault"])).Allowed).IsTrue();
	}

	[Test]
	public async Task ABadLockIsRefusedAndNothingIsSet()
	{
		var (_, access, page) = await BuildAsync();

		var refused = (await access.SetRequirementsAsync(Admin, "#1", WikiRuleTarget.ForPage(page.Id), Require(WikiAction.Read, "broken^")))
			.Expect<Error<string>>();

		await Assert.That(refused.Value).IsEqualTo("That is not a lock: broken^");
		await Assert.That((await access.RequirementsAsync()).HasPageRules(page.Id)).IsFalse();
		await Assert.That((await access.SetRequirementsAsync(Admin, "#1", WikiRuleTarget.ForPage(page.Id), Require(WikiAction.Read, "perm^no.such")))
			.Expect<Error<string>>().Value).IsEqualTo("No such permission: no.such.");
	}

	[Test]
	[Arguments("Wiki.Admin", "wiki.admin")]
	[Arguments("perm^wiki.admin", "wiki.admin")]
	[Arguments("perm^b.c & PERM^a.b", "a.b,b.c")]
	[Arguments("perm^a.b|flag^Wizard", "perm^a.b|flag^Wizard")]
	[Arguments("=#12", "=#12")]
	[Arguments("  ", "")]
	public async Task EntriesAreKeptInOneForm(string written, string stored)
		=> await Assert.That(string.Join(',', WikiRequirementEntry.NormalizeAll([written]))).IsEqualTo(stored);

	[Test]
	public async Task EntriesMakeOneLockKey()
	{
		await Assert.That(WikiRequirementEntry.ToLock([])).IsEqualTo("");
		await Assert.That(WikiRequirementEntry.ToLock(["wiki.admin"])).IsEqualTo("perm^wiki.admin");
		await Assert.That(WikiRequirementEntry.ToLock(["a|b", "wiki.admin"])).IsEqualTo("(a|b)&perm^wiki.admin");
	}
}
