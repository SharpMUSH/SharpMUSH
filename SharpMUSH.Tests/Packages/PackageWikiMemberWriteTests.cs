using System.Reflection;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// How a package apply writes a private page's members against the real wiki: a member list that does not save stops
/// the apply before the body is written, and a member change staff make while the apply runs stands.
/// </summary>
public class PackageWikiMemberWriteTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IServiceProvider Services => WebAppFactoryArg.Services;
	private IWikiService Wiki => Services.GetRequiredService<IWikiService>();

	private static string FreshId() => "wkm" + Guid.NewGuid().ToString("N")[..10];

	private async Task<string> CharacterAsync(string prefix)
		=> (await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(Services, Services.GetRequiredService<IMediator>(),
			Services.GetRequiredService<IConnectionService>(), prefix)).DbRef.ToString();

	private static PackageWikiPageSpec Page(string slug, string markdown, params string[] members)
		=> new(slug, WikiNamespace.Main, "Vault " + slug, [], null, markdown, PackageWikiRequires.None)
		{
			Private = members.Length == 0 ? null : new PackageWikiPrivateSpec(members[0].Split('/')[0], []),
			ResolvedMembers = members.Length == 0 ? null : members,
		};

	private sealed record Applier(PackageWikiService Service, IWikiService Wiki);

	private Applier Service(IWikiService wiki, WikiMemberChanges changes)
		=> new(new PackageWikiService(wiki, Services.GetRequiredService<IWikiLocalizationService>(),
			(IPackageRegistryService)Services.GetRequiredService<ISharpDatabase>(), Services.GetRequiredService<IRoleRegistryService>(),
			changes), wiki);

	private async Task<Result<IReadOnlyList<PackageWikiDeletion>>> ApplyAsync(Applier applier, string id, string version,
		bool commit, params PackageWikiPageSpec[] pages)
	{
		var manager = (await Services.GetRequiredService<ISharpDatabase>().GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		await using var writes = TestPackageWrites.Issue(Services, manager, applier.Wiki);
		var result = await applier.Service.ApplyAsync(writes, id, version, pages, [], null, _ => null, "#7", []);
		if (commit && result is IReadOnlyList<PackageWikiDeletion>)
		{
			writes.Commit();
		}
		else
		{
			await writes.RevertAsync(new Error<string>("test"));
		}

		return result;
	}

	private async Task<IReadOnlyList<WikiMember>> MembersAsync(string slug)
		=> await Wiki.GetBySlugAsync(slug, WikiNamespace.Main) is WikiPage page
			? (await Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(page.Id))?.Members ?? []
			: [];

	[Test]
	public async Task ANewPrivatePageWhoseMembersDoNotSaveIsNeverWrittenWithItsBody()
	{
		var id = FreshId();
		var lead = await CharacterAsync("WikiMemberLead");
		var wiki = HookedWiki.Over(Wiki);
		wiki.SetMembers = (_, _) => Task.FromResult<Found<None>>(new NotFound());
		var bodies = new List<string>();
		wiki.Updated = markdown => bodies.Add(markdown);

		var failed = (await ApplyAsync(Service(wiki.AsWiki, new WikiMemberChanges()), id, "1.0.0", commit: false,
			Page($"{id}_vault", "The secret.", $"{lead}/lead"))).Expect<Error<string>>();

		await Assert.That(failed.Value).Contains("members could not be saved");
		await Assert.That(bodies).IsEmpty().Because("the body waits for a member list that saved");
		await Assert.That((await Wiki.GetBySlugAsync($"{id}_vault", WikiNamespace.Main)).Value).IsTypeOf<NotFound>();
	}

	[Test]
	public async Task APageMadePrivateWhoseMembersDoNotSaveKeepsItsPublicBody()
	{
		var id = FreshId();
		var lead = await CharacterAsync("WikiMemberLead");
		(await ApplyAsync(Service(Wiki, new WikiMemberChanges()), id, "1.0.0", commit: true, Page($"{id}_vault", "Nothing here.")))
			.Expect<IReadOnlyList<PackageWikiDeletion>>();
		var wiki = HookedWiki.Over(Wiki);
		wiki.SetMembers = (_, _) => Task.FromResult<Found<None>>(new NotFound());

		(await ApplyAsync(Service(wiki.AsWiki, new WikiMemberChanges()), id, "1.1.0", commit: false,
			Page($"{id}_vault", "The secret.", $"{lead}/lead"))).Expect<Error<string>>();

		var page = (await Wiki.GetBySlugAsync($"{id}_vault", WikiNamespace.Main)).Expect<WikiPage>();
		await Assert.That(page.MarkdownSource.Trim()).IsEqualTo("Nothing here.");
		await Assert.That(await MembersAsync($"{id}_vault")).IsEmpty();
	}

	[Test]
	public async Task AMemberStaffChangeAfterThePlanReadKeepsTheLevelStaffGave()
	{
		var id = FreshId();
		var (lead, scout) = (await CharacterAsync("WikiMemberLead"), await CharacterAsync("WikiMemberScout"));
		var slug = $"{id}_vault";
		(await ApplyAsync(Service(Wiki, new WikiMemberChanges()), id, "1.0.0", commit: true,
			Page(slug, "The vault.", $"{lead}/lead", $"{scout}/reader"))).Expect<IReadOnlyList<PackageWikiDeletion>>();

		// Staff make the scout a contributor once the apply has read the page, before it writes the members.
		var wiki = HookedWiki.Over(Wiki);
		var reads = 0;
		wiki.ReadRequirements = async () =>
		{
			if (Interlocked.Increment(ref reads) == 2)
			{
				var page = (await Wiki.GetBySlugAsync(slug, WikiNamespace.Main)).Expect<WikiPage>();
				(await Wiki.SetMembersAsync(WikiRuleTarget.ForPage(page.Id),
					[new WikiMember(lead, WikiMemberLevel.Lead), new WikiMember(scout, WikiMemberLevel.Contributor)], "#1")).Expect<None>();
			}
		};

		// The version drops the scout.
		(await ApplyAsync(Service(wiki.AsWiki, new WikiMemberChanges()), id, "1.1.0", commit: true,
			Page(slug, "The vault.", $"{lead}/lead", "role:royalty/reader"))).Expect<IReadOnlyList<PackageWikiDeletion>>();

		var members = await MembersAsync(slug);
		await Assert.That(members).Contains(new WikiMember(scout, WikiMemberLevel.Contributor));
		await Assert.That(members).Contains(new WikiMember("role:royalty", WikiMemberLevel.Reader));
	}

	[Test]
	public async Task AStaffRemovalWaitsForThePackagesMemberWriteAndStands()
	{
		var id = FreshId();
		var (lead, scout) = (await CharacterAsync("WikiMemberLead"), await CharacterAsync("WikiMemberScout"));
		var slug = $"{id}_vault";
		(await ApplyAsync(Service(Wiki, new WikiMemberChanges()), id, "1.0.0", commit: true,
			Page(slug, "The vault.", $"{lead}/lead", $"{scout}/reader"))).Expect<IReadOnlyList<PackageWikiDeletion>>();
		var page = (await Wiki.GetBySlugAsync(slug, WikiNamespace.Main)).Expect<WikiPage>();
		var target = WikiRuleTarget.ForPage(page.Id);

		// Staff take the scout out while the package is writing its members, under the lock a reader's change takes.
		var changes = new WikiMemberChanges();
		Task<bool>? removal = null;
		var wiki = HookedWiki.Over(Wiki);
		wiki.SetMembers = async (written, members) =>
		{
			removal ??= changes.RunAsync(async () =>
			{
				var now = (await Wiki.GetRequirementsAsync()).For(target)?.Members ?? [];
				return await Wiki.SetMembersAsync(target, [.. now.Where(member => member.Principal != scout)], "#1") is None;
			});
			await Assert.That(removal.IsCompleted).IsFalse().Because("the staff change waits for the package's write");
			return await Wiki.SetMembersAsync(written, members, "#7");
		};

		(await ApplyAsync(Service(wiki.AsWiki, changes), id, "1.1.0", commit: true,
			Page(slug, "The vault.", $"{lead}/lead", $"{scout}/reader", "role:royalty/reader"))).Expect<IReadOnlyList<PackageWikiDeletion>>();
		await Assert.That(await removal!).IsTrue();

		var principals = (await MembersAsync(slug)).Select(member => member.Principal).ToList();
		await Assert.That(principals).DoesNotContain(scout);
		await Assert.That(principals).Contains("role:royalty");
	}

	[Test]
	public async Task APageStaffMadePublicDuringTheUpgradeTakesTheVersionsLead()
	{
		var id = FreshId();
		var (lead, scout) = (await CharacterAsync("WikiMemberLead"), await CharacterAsync("WikiMemberScout"));
		var slug = $"{id}_vault";
		(await ApplyAsync(Service(Wiki, new WikiMemberChanges()), id, "1.0.0", commit: true,
			Page(slug, "The vault.", $"{lead}/lead"))).Expect<IReadOnlyList<PackageWikiDeletion>>();

		// Staff make the page public once the apply has read it.
		var wiki = HookedWiki.Over(Wiki);
		var reads = 0;
		wiki.ReadRequirements = async () =>
		{
			if (Interlocked.Increment(ref reads) == 2)
			{
				var page = (await Wiki.GetBySlugAsync(slug, WikiNamespace.Main)).Expect<WikiPage>();
				(await Wiki.SetMembersAsync(WikiRuleTarget.ForPage(page.Id), [], "#1")).Expect<None>();
			}
		};

		(await ApplyAsync(Service(wiki.AsWiki, new WikiMemberChanges()), id, "1.1.0", commit: true,
			Page(slug, "The vault.", $"{lead}/lead", $"{scout}/reader"))).Expect<IReadOnlyList<PackageWikiDeletion>>();

		var members = await MembersAsync(slug);
		await Assert.That(members).Contains(new WikiMember(lead, WikiMemberLevel.Lead)).Because("a private page keeps a character lead");
		await Assert.That(members).Contains(new WikiMember(scout, WikiMemberLevel.Reader));
	}

	[Test]
	public async Task AnUndoneUpgradeKeepsPrivateAPageStaffMadePublicBeforeItsNewBody()
	{
		var id = FreshId();
		var (lead, scout) = (await CharacterAsync("WikiMemberLead"), await CharacterAsync("WikiMemberScout"));
		var slug = $"{id}_vault";
		(await ApplyAsync(Service(Wiki, new WikiMemberChanges()), id, "1.0.0", commit: true,
			Page(slug, "The vault.", $"{lead}/lead"))).Expect<IReadOnlyList<PackageWikiDeletion>>();

		// Staff make the page public once the apply has read it; the upgrade makes it private again and writes its body.
		var wiki = HookedWiki.Over(Wiki);
		var reads = 0;
		wiki.ReadRequirements = async () =>
		{
			if (Interlocked.Increment(ref reads) == 2)
			{
				var page = (await Wiki.GetBySlugAsync(slug, WikiNamespace.Main)).Expect<WikiPage>();
				(await Wiki.SetMembersAsync(WikiRuleTarget.ForPage(page.Id), [], "#1")).Expect<None>();
			}
		};

		var manager = (await Services.GetRequiredService<ISharpDatabase>().GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		await using (var writes = TestPackageWrites.Issue(Services, manager, wiki.AsWiki))
		{
			(await Service(wiki.AsWiki, new WikiMemberChanges()).Service.ApplyAsync(writes, id, "1.1.0",
				[Page(slug, "The secret plans.", $"{lead}/lead", $"{scout}/reader")], [], null, _ => null, "#7", [])).Expect<IReadOnlyList<PackageWikiDeletion>>();
			var reverted = await writes.RevertAsync(new Error<string>("A later step failed."));
			await Assert.That(reverted.Value).Contains("kept private");
		}

		await Assert.That(await MembersAsync(slug)).Contains(new WikiMember(lead, WikiMemberLevel.Lead))
			.Because("its history holds the text written for its members");
	}

	[Test]
	public async Task AnUndoneUpgradeThatMadeAPagePrivateKeepsItPrivate()
	{
		var id = FreshId();
		var lead = await CharacterAsync("WikiMemberLead");
		var slug = $"{id}_vault";
		(await ApplyAsync(Service(Wiki, new WikiMemberChanges()), id, "1.0.0", commit: true, Page(slug, "Nothing here.")))
			.Expect<IReadOnlyList<PackageWikiDeletion>>();

		var manager = (await Services.GetRequiredService<ISharpDatabase>().GetObjectNodeAsync(new DBRef(7))).Expect<SharpPlayer>();
		await using (var writes = TestPackageWrites.Issue(Services, manager))
		{
			(await Service(Wiki, new WikiMemberChanges()).Service.ApplyAsync(writes, id, "1.1.0",
				[Page(slug, "The secret.", $"{lead}/lead")], [], null, _ => null, "#7", [])).Expect<IReadOnlyList<PackageWikiDeletion>>();
			var reverted = await writes.RevertAsync(new Error<string>("A later step failed."));
			await Assert.That(reverted.Value).Contains("kept private");
		}

		var page = (await Wiki.GetBySlugAsync(slug, WikiNamespace.Main)).Expect<WikiPage>();
		await Assert.That(page.MarkdownSource.Trim()).IsEqualTo("Nothing here.");
		await Assert.That(await MembersAsync(slug)).Contains(new WikiMember(lead, WikiMemberLevel.Lead))
			.Because("its history holds the text written for its members");
	}

	[Test]
	public async Task APinOrderTheWikiRefusesStopsTheApply()
	{
		var id = FreshId();
		var wiki = HookedWiki.Over(Wiki);
		wiki.OrderPins = () => Task.FromResult<Result<bool>>(new Error<string>("no order kept"));
		var category = new PackageWikiPageSpec($"{id}_worlds", WikiNamespace.Category, "Worlds", [], null, "Every world.",
			PackageWikiRequires.None, Pin: true)
		{ PinRank = 0 };

		var failed = (await ApplyAsync(Service(wiki.AsWiki, new WikiMemberChanges()), id, "1.0.0", commit: false, category))
			.Expect<Error<string>>();

		await Assert.That(failed.Value).Contains("no order kept");
	}

	/// <summary>The real wiki, with hooks on the calls these tests time.</summary>
	public class HookedWiki : DispatchProxy
	{
		private IWikiService _inner = null!;

		/// <summary>Replaces the member write.</summary>
		public Func<WikiRuleTarget, IReadOnlyList<WikiMember>, Task<Found<None>>>? SetMembers { get; set; }

		/// <summary>Runs before each read of the requirements.</summary>
		public Func<Task>? ReadRequirements { get; set; }

		/// <summary>Replaces the pinned categories' reordering.</summary>
		public Func<Task<Result<bool>>>? OrderPins { get; set; }

		/// <summary>Sees each body written over a page.</summary>
		public Action<string>? Updated { get; set; }

		public static HookedWiki Over(IWikiService inner)
		{
			var hooked = (HookedWiki)(object)Create<IWikiService, HookedWiki>();
			hooked._inner = inner;
			return hooked;
		}

		/// <summary>This proxy as the wiki it stands in for.</summary>
		public IWikiService AsWiki => (IWikiService)(object)this;

		protected override object? Invoke(MethodInfo? method, object?[]? args)
		{
			switch (method!.Name)
			{
				case nameof(IWikiService.SetMembersAsync) when SetMembers is { } setMembers:
					return setMembers((WikiRuleTarget)args![0]!, (IReadOnlyList<WikiMember>)args[1]!);
				case nameof(IWikiService.SetPinnedCategoryOrderAsync) when OrderPins is { } orderPins:
					return orderPins();
				case nameof(IWikiService.GetRequirementsAsync) when ReadRequirements is { } read:
					return ReadAfter(read);
				case nameof(IWikiService.UpdateAsync) when Updated is { } updated && args is [_, string markdown, ..]:
					updated(markdown);
					break;
			}

			return method.Invoke(_inner, args);
		}

		private async Task<WikiRequirements> ReadAfter(Func<Task> read)
		{
			await read();
			return await _inner.GetRequirementsAsync();
		}
	}
}
