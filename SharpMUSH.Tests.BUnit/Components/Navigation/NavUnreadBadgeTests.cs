using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components.Navigation;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Layout;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Services.Navigation;
using SharpMUSH.Library.Models.Portal.Navigation;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components.Navigation;

/// <summary>
/// The count beside a nav destination: an application's own unread count, read from its <c>unread_url</c> for the
/// acting character, and nothing for a destination that keeps none or has nothing unread.
/// </summary>
public class NavUnreadBadgeTests : TrackingBunitContext
{
	/// <summary>Lists a Boards application with an unread count and a Wiki tools one without, and answers Boards' count.</summary>
	private sealed class Game : HttpMessageHandler
	{
		public int Unread = 3;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(request.RequestUri!.AbsolutePath switch
			{
				"/api/applications" => new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = JsonContent.Create(new PortalApplication[]
					{
						new("boards", "Boards", "forum", "Page", "http/boards/schema", null, null, "Guest", "Community", [], 30,
							UnreadUrl: "http/boards/unread"),
						new("wiki-tools", "Wiki tools", null, "Page", "http/wt/schema", null, null, "Guest", "Build", [], 40)
					})
				},
				"/http/boards/unread" => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { count = Unread }) },
				_ => new HttpResponseMessage(HttpStatusCode.NotFound)
			});
	}

	private readonly Game _game = new();

	public NavUnreadBadgeTests()
	{
		var auth = Substitute.For<IAccountAuthState>();
		auth.ActiveCharacter.Returns(new AccountAuthService.CharacterSummary(5, 1, "Ann", "PLAYER", IsActing: true));
		Services.AddSingleton(auth);
		Services.AddHttpClient("api", client => client.BaseAddress = new Uri("https://game.example/"))
			.ConfigurePrimaryHttpMessageHandler(() => _game);
		Services.AddEchoLocalizer();
		Services.AddMudServices();
		AddAuthorization();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	[Test]
	public async Task AnApplicationsCount_ShowsBesideIt_AndFollowsTheCountAsItIsReadAgain()
	{
		var cut = Render<NavUnreadBadge>(p => p.Add(x => x.Key, NavKeys.App("boards")).Add(x => x.Class, "nav-unread-badge--nav"));
		cut.WaitForState(() => cut.FindAll(".nav-unread-badge").Count > 0);

		await Assert.That(cut.Find(".nav-unread-badge").TextContent).IsEqualTo("3");
		await Assert.That(cut.Find(".visually-hidden").TextContent).Contains("NavUnreadCount");

		_game.Unread = 0;
		await Services.GetRequiredService<AppUnreadCounts>().RefreshAsync();

		cut.WaitForState(() => cut.FindAll(".nav-unread-badge").Count == 0);
	}

	[Test]
	public async Task ADestinationThatKeepsNoCount_ShowsNone()
	{
		var counts = Services.GetRequiredService<AppUnreadCounts>();
		await counts.RefreshAsync();

		var cut = Render<NavUnreadBadge>(p => p.Add(x => x.Key, NavKeys.App("wiki-tools")));

		await Assert.That(counts.Applications.Select(a => a.Slug).ToArray()).IsEquivalentTo(new[] { "boards" });
		await Assert.That(cut.FindAll(".nav-unread-badge").Count).IsEqualTo(0);
		await Assert.That(NavUnreadBadge.Unread(NavKeys.Core("scenes"), Services.GetRequiredService<MailWatch>(), counts)).IsNull();
	}

	[Test]
	public async Task AGroupsButton_ShowsTheSumOfItsDestinationsCounts_AndNoneWhenNoneKeepsOne()
	{
		var counts = Services.GetRequiredService<AppUnreadCounts>();
		var mail = Services.GetRequiredService<MailWatch>();

		var cut = Render<NavUnreadBadge>(p => p.Add(x => x.Keys, new[] { NavKeys.App("wiki-tools"), NavKeys.App("boards"), NavKeys.Core("scenes") }));
		cut.WaitForState(() => cut.FindAll(".nav-unread-badge").Count > 0);

		await Assert.That(cut.Find(".nav-unread-badge").TextContent).IsEqualTo("3");
		await Assert.That(NavUnreadBadge.Unread([NavKeys.App("wiki-tools"), NavKeys.Core("scenes")], mail, counts)).IsNull();
	}

	[Test]
	public async Task APopOutsButtonName_SaysHowManyItsDestinationsHaveUnread()
	{
		var boards = new NavDestination(NavKeys.App("boards"), "/apps/boards", "o", "f", "Boards", [], null, 0, _ => true);
		var group = new ResolvedNavGroup("community", "Community", NavGroupModes.Flyout, "o", "f", [boards]);

		var cut = Render<SharpMUSH.Tests.BUnit.Components.MudHarness>(p => p.AddChildContent<NavRailFlyout>(f => f
			.Add(x => x.Group, group).Add(x => x.Path, "/")));
		cut.WaitForState(() => cut.FindAll(".nav-unread-badge").Count > 0);

		await Assert.That(cut.Find("button.phosphor-rail-flyout-btn").GetAttribute("aria-label")).StartsWith("Community · NavUnreadCount");
	}
}
