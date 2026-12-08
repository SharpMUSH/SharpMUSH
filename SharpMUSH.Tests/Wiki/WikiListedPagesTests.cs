using Mediator;
using NSubstitute;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database.Wiki;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.Authentication;
using SharpMUSH.Tests.Services;

namespace SharpMUSH.Tests.Wiki;

/// <summary>
/// Listed private pages: a private page whose title every reader of the wiki sees, marked as locked, while only its
/// members read it. Off by default, so an unlisted private page stays out of sight entirely.
/// </summary>
public class WikiListedPagesTests
{
	private const string Lead = "#10:1000";
	private const string Reader = "#12:1200";
	private const string Outsider = "#13:1300";

	private static readonly string[] Writer = [PortalPermission.WikiRead, PortalPermission.WikiCreate, PortalPermission.WikiEdit];

	private static WikiReader Character(string dbref)
		=> WikiReader.From(Writer, dbref) with { Roles = new HashSet<string>() };

	private static readonly WikiReader Anonymous = WikiReader.From([PortalPermission.WikiRead], null) with { Roles = new HashSet<string>() };

	private static readonly WikiReader Admin = WikiReader.From(
		[.. Writer, PortalPermission.WikiDelete, PortalPermission.WikiDrafts, PortalPermission.WikiAdmin], "#1:1") with
	{
		Roles = new HashSet<string>()
	};

	private sealed record World(WikiStoreService Wiki, WikiAccessService Access, WikiMembersService Members);

	private static World Build()
	{
		var store = new InMemoryWikiStore();
		var wiki = new WikiStoreService(store, new WikiMarkdigPipeline());
		var roles = InMemoryRoleRegistry.Seeded();
		var access = new WikiAccessService(wiki, roles, new PermissionResolver());
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<SetWikiRequirementsCommand>(), Arg.Any<CancellationToken>())
			.Returns(call => new ValueTask<Found<None>>(store.SetRequirementsAsync(call.Arg<SetWikiRequirementsCommand>().Set)));
		var player = new TestObjectFactory().CreatePlayer(10, "Member");
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns(new ValueTask<AnyOptionalSharpObject>(new AnyOptionalSharpObject(player)));
		var localization = Substitute.For<IWikiLocalizationService>();
		localization.DefaultLocale.Returns("en");
		return new World(wiki, access, new WikiMembersService(wiki, access, localization, roles, mediator, new WikiMemberChanges()));
	}

	/// <summary>Two private pages in the Circles category, The Lost Throne listed and Staff Plans not, and a public page.</summary>
	private static async Task<(World World, WikiPage Listed, WikiPage Unlisted, WikiPage Public)> OpenAsync()
	{
		var world = Build();
		var listed = (await world.Members.CreatePrivateAsync(Character(Lead), WikiNamespace.Main, "The Lost Throne",
			"The throne lies under the sea.")).Expect<WikiPage>();
		var unlisted = (await world.Members.CreatePrivateAsync(Character(Lead), WikiNamespace.Main, "Staff Plans",
			"Next month the moon falls.")).Expect<WikiPage>();
		var open = (await world.Wiki.CreateAsync("Town Square", "Everyone meets here.", Lead)).Expect<WikiPage>();
		foreach (var page in new[] { listed, unlisted, open })
			(await world.Wiki.SetMetadataAsync(page.Id, ["Circles"], true)).Expect<WikiPage>();
		(await world.Members.SetMemberAsync(Character(Lead), listed, Reader, WikiMemberLevel.Reader)).Expect<WikiPageMembers>();
		(await world.Members.SetListedAsync(Character(Lead), listed, true)).Expect<WikiPageMembers>();
		return (world, (await world.Wiki.GetByIdAsync(listed.Id)).Expect<WikiPage>(), unlisted, open);
	}

	private static async Task<IReadOnlyList<WikiPage>> CategoryAsync(World world, WikiVisibility visibility)
		=> await world.Wiki.GetByCategoryAsync("Circles", 0, 50, visibility);

	[Test]
	public async Task AListedPage_IsATitleOnlyForANonMember()
	{
		var (world, listed, unlisted, open) = await OpenAsync();
		var titles = (await world.Access.VisibilityAsync(Character(Outsider))).WithListedTitles();

		var shown = await CategoryAsync(world, titles);
		await Assert.That(shown.Select(page => page.Id)).IsEquivalentTo([listed.Id, open.Id]);
		await Assert.That(titles.Locks(listed)).IsTrue();
		await Assert.That(titles.Locks(open)).IsFalse();
		await Assert.That(titles.Admits(unlisted)).IsFalse();
		await Assert.That(await world.Access.CanSeeAsync(Character(Outsider), listed)).IsFalse();
		await Assert.That((await world.Access.DecideAsync(Character(Outsider), listed, WikiAction.Read)).Allowed).IsFalse();
	}

	[Test]
	public async Task WithoutTitles_AListedPageStaysOutOfEverySurfaceThatShowsText()
	{
		var (world, listed, _, open) = await OpenAsync();
		var plain = await world.Access.VisibilityAsync(Character(Outsider));

		await Assert.That((await CategoryAsync(world, plain)).Select(page => page.Id)).IsEquivalentTo([open.Id]);
		await Assert.That(plain.Admits(listed)).IsFalse();
		await Assert.That((await world.Wiki.GetRecentChangesAsync(50, plain)).Any(page => page.Id == listed.Id)).IsFalse();
	}

	[Test]
	public async Task AnAnonymousReader_SeesTheListedTitleOnly()
	{
		var (world, listed, unlisted, _) = await OpenAsync();
		var titles = (await world.Access.VisibilityAsync(Anonymous)).WithListedTitles();

		await Assert.That(titles.Admits(listed) && titles.Locks(listed)).IsTrue();
		await Assert.That(titles.Admits(unlisted)).IsFalse();
		await Assert.That(await world.Access.CanSeeAsync(Anonymous, listed)).IsFalse();
	}

	[Test]
	public async Task AReaderWithoutWikiRead_SeesNoTitle()
	{
		var (world, listed, _, _) = await OpenAsync();
		var titles = (await world.Access.VisibilityAsync(WikiReader.From([], null))).WithListedTitles();

		await Assert.That(titles.Admits(listed)).IsFalse();
	}

	[Test]
	public async Task AMemberAndWikiAdmin_ReadTheListedPage_NotLocked()
	{
		var (world, listed, unlisted, _) = await OpenAsync();
		foreach (var reader in new[] { Character(Reader), Admin })
		{
			var titles = (await world.Access.VisibilityAsync(reader)).WithListedTitles();
			await Assert.That(titles.Admits(listed)).IsTrue();
			await Assert.That(titles.Locks(listed)).IsFalse();
			await Assert.That(await world.Access.CanSeeAsync(reader, listed)).IsTrue();
		}

		await Assert.That(await world.Access.CanSeeAsync(Admin, unlisted)).IsTrue();
		await Assert.That(await world.Access.CanSeeAsync(Character(Reader), unlisted)).IsFalse();
	}

	[Test]
	public async Task CountsTakeTheListedTitle_ButNotTheUnlistedPage()
	{
		var (world, _, _, _) = await OpenAsync();
		var plain = await world.Access.VisibilityAsync(Character(Outsider));

		await Assert.That(await world.Wiki.CountPagesAsync(null, plain)).IsEqualTo(1);
		await Assert.That(await world.Wiki.CountPagesAsync(null, plain.WithListedTitles())).IsEqualTo(2);
		await Assert.That(await world.Wiki.CountPagesAsync(null, await world.Access.VisibilityAsync(Admin))).IsEqualTo(3);
	}

	[Test]
	public async Task APageReadRequirement_KeepsTheListedTitleFromThoseWithoutIt()
	{
		var (world, listed, _, _) = await OpenAsync();
		(await world.Wiki.SetRequirementsAsync(WikiRuleTarget.ForPage(listed.Id),
			new Dictionary<WikiAction, IReadOnlyList<string>> { [WikiAction.Read] = [PortalPermission.WikiDrafts] }, Lead)).Expect<None>();

		var titles = (await world.Access.VisibilityAsync(Character(Outsider))).WithListedTitles();
		await Assert.That(titles.Admits(listed)).IsFalse();
		// The requirement changed what the page requires and left it listed.
		await Assert.That((await world.Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(listed.Id))!.IsListed).IsTrue();
	}

	[Test]
	public async Task OnlyALeadOrWikiAdmin_ListsAPage()
	{
		var (world, listed, unlisted, open) = await OpenAsync();

		var reader = await world.Members.SetListedAsync(Character(Reader), listed, false);
		var outsider = await world.Members.SetListedAsync(Character(Outsider), listed, false);
		var publicPage = await world.Members.SetListedAsync(Character(Lead), open, true);
		var admin = (await world.Members.SetListedAsync(Admin, unlisted, true)).Expect<WikiPageMembers>();

		await Assert.That(reader.Expect<Error<string>>().Value).IsEqualTo("Permission denied. Only a lead of the page lists it.");
		await Assert.That(outsider.Expect<Error<string>>().Value).IsEqualTo("No such page.");
		await Assert.That(publicPage.Expect<Error<string>>().Value).IsEqualTo("That page is public: anyone who reads the wiki sees it already.");
		await Assert.That(admin.Listed).IsTrue();
		await Assert.That((await world.Members.GetAsync(Character(Reader), listed)).Expect<WikiPageMembers>().Listed).IsTrue();
	}

	[Test]
	public async Task ChangingMembers_KeepsTheListedFlag()
	{
		var (world, listed, _, _) = await OpenAsync();
		(await world.Members.SetMemberAsync(Character(Lead), listed, Outsider, WikiMemberLevel.Reader)).Expect<WikiPageMembers>();
		(await world.Wiki.SetMembersAsync(WikiRuleTarget.ForPage(listed.Id),
			[new WikiMember(Lead, WikiMemberLevel.Lead)], Lead)).Expect<None>();

		await Assert.That((await world.Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(listed.Id))!.IsListed).IsTrue();
	}

	[Test]
	public async Task MakingAPagePublic_ClearsTheListedFlag()
	{
		var (world, listed, _, _) = await OpenAsync();
		(await world.Members.MakePublicAsync(Character(Lead), listed)).Expect<WikiPage>();

		await Assert.That((await world.Wiki.GetRequirementsAsync()).For(WikiRuleTarget.ForPage(listed.Id))).IsNull();
		// Private again later, it starts unlisted.
		(await world.Members.SetMemberAsync(Admin, listed, Lead, WikiMemberLevel.Lead)).Expect<WikiPageMembers>();
		await Assert.That((await world.Members.GetAsync(Admin, listed)).Expect<WikiPageMembers>().Listed).IsFalse();
	}

	[Test]
	public async Task UnlistingAPage_HidesItsTitleAgain()
	{
		var (world, listed, _, _) = await OpenAsync();
		(await world.Members.SetListedAsync(Character(Lead), listed, false)).Expect<WikiPageMembers>();

		var titles = (await world.Access.VisibilityAsync(Character(Outsider))).WithListedTitles();
		await Assert.That(titles.Admits(listed)).IsFalse();
	}
}
