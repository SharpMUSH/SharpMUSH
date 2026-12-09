using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Client.Widgets;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using System.Net;
using System.Text.RegularExpressions;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>
/// HttpMessageHandler that routes wiki API calls directly to a WikiStoreService.
/// This gives tests a fully working WikiService without a real server or stub 404s.
/// </summary>
file sealed class InMemoryWikiHandler(IWikiService wikiService) : HttpMessageHandler
{
	private record CreateReq(string Title, string Markdown, string? Namespace, string? EditSummary);
	private record UpdateReq(string Markdown, string? EditSummary);
	private record ExistsReq(string[] Refs);

	private static readonly Regex _slugRoute = new(@"^api/wiki/([^/]+)$", RegexOptions.Compiled);
	private static readonly Regex _nsRoute = new(@"^api/wiki/ns/([^/]+)/([^/]+)$", RegexOptions.Compiled);

	protected override async Task<HttpResponseMessage> SendAsync(
			HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath.TrimStart('/');

		if (request.Method == HttpMethod.Get &&
				_nsRoute.Match(path) is { Success: true } getMatch)
		{
			var ns = ParseNs(Uri.UnescapeDataString(getMatch.Groups[1].Value));
			var slug = Uri.UnescapeDataString(getMatch.Groups[2].Value);
			return await wikiService.GetBySlugAsync(slug, ns) is WikiPage page
				? Json(ToDto(page))
				: new HttpResponseMessage(HttpStatusCode.NotFound);
		}

		// Refs use URL-path form: "ns/slug".
		if (request.Method == HttpMethod.Post && path == "api/wiki/exists")
		{
			var req = await request.Content!.ReadFromJsonAsync<ExistsReq>(cancellationToken: cancellationToken);
			if (req is null) return new HttpResponseMessage(HttpStatusCode.BadRequest);

			var map = new Dictionary<string, string>();
			foreach (var reference in req.Refs)
			{
				var (ns, slug) = ParseRef(reference);
				map[reference] = await wikiService.GetBySlugAsync(slug, ns) is WikiPage ? "exists" : "missing";
			}

			return Json(map);
		}

		if (request.Method == HttpMethod.Post && path == "api/wiki")
		{
			var req = await request.Content!.ReadFromJsonAsync<CreateReq>(cancellationToken: cancellationToken);
			if (req is null) return new HttpResponseMessage(HttpStatusCode.BadRequest);
			return await wikiService.CreateAsync(req.Title, req.Markdown, "#1", ParseNs(req.Namespace), editSummary: req.EditSummary)
				is WikiPage page
				? Json(ToDto(page), HttpStatusCode.Created)
				: new HttpResponseMessage(HttpStatusCode.Conflict);
		}

		if (request.Method == HttpMethod.Put &&
				_slugRoute.Match(path) is { Success: true } putMatch)
		{
			var slug = Uri.UnescapeDataString(putMatch.Groups[1].Value);
			var ns = ParseNs(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["ns"]);
			var req = await request.Content!.ReadFromJsonAsync<UpdateReq>(cancellationToken: cancellationToken);
			if (req is null) return new HttpResponseMessage(HttpStatusCode.BadRequest);
			if (await wikiService.GetBySlugAsync(slug, ns) is not WikiPage existing)
				return new HttpResponseMessage(HttpStatusCode.NotFound);
			return await wikiService.UpdateAsync(existing.Id, req.Markdown, "#1", req.EditSummary) is WikiPage page
				? Json(ToDto(page))
				: new HttpResponseMessage(HttpStatusCode.NotFound);
		}

		return new HttpResponseMessage(HttpStatusCode.NotFound);
	}

	private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
			new(status) { Content = JsonContent.Create(value) };

	private static WikiPageDto ToDto(WikiPage p) => new(
			p.Id, p.Slug, p.Title, p.Namespace, p.MarkdownSource, p.RenderedHtml, p.PlainText,
			p.CreatedAt, p.UpdatedAt, false, p.RevisionNumber,
			p.Categories, p.Published)
	{
		// The server decides what a reader may do; these pages are open to the test's editor.
		Access = new WikiAccessDto(Read: true, Edit: true, Delete: true, Manage: false),
		// The server answers in the page's source locale; without one the editor treats a save as a translation.
		Locale = "en",
		AvailableLocales = ["en"],
	};

	private static WikiNamespace ParseNs(string? ns) =>
			Enum.TryParse<WikiNamespace>(ns, ignoreCase: true, out var r) ? r : WikiNamespace.Main;

	private static (WikiNamespace Ns, string Slug) ParseRef(string reference)
	{
		var parts = reference.Split('/');
		return parts.Length switch
		{
			>= 2 => (ParseNs(parts[0]), string.Join('/', parts[1..])),
			_ => (WikiNamespace.Main, reference)
		};
	}
}

/// <summary>Helper to register the full wiki service stack needed for client component tests.</summary>
file static class WikiServiceSetup
{
	/// <summary>Returns the authorization context so a test can grant itself policies.</summary>
	public static BunitAuthorizationContext AddWikiTestServices(this TrackingBunitContext ctx)
	{
		var auth = ctx.AddAuthorization();

		// One WikiStoreService instance shared between the handler and the test
		// so tests can seed pages directly via IWikiService and have WikiService
		// (the HTTP client wrapper) read them back through the same data store.
		var wikiSvc = InMemoryWikiStore.CreateService();

		var apiClient = ctx.Track(new HttpClient(new InMemoryWikiHandler(wikiSvc))
		{
			BaseAddress = new Uri("https://localhost:8081/")
		});

		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(apiClient);

		ctx.Services
				// Register the client so the DI container owns and disposes it at teardown.
				.AddSingleton(apiClient)
				.AddMudServices()
				.AddSingleton<WikiMarkdigPipeline>().AddSingleton<SharpMUSH.Client.Services.SharpCodeHighlighter>()
				.AddSingleton<ServerInfoService>(new StubServerInfoService(guestsEnabled: true))
				.AddSingleton<IWikiService>(wikiSvc)
				.AddSingleton(factory)
				.AddSingleton(sp => new WikiService(
						sp.GetRequiredService<IHttpClientFactory>(),
						NullLogger<WikiService>.Instance))
				// CharacterProfile composes the profile/gallery widgets, which inject these.
				// Their reads hit the in-memory handler's 404 fallback and degrade gracefully.
				.AddSingleton(sp => new SchemaAppService(
						sp.GetRequiredService<IHttpClientFactory>(),
						NullLogger<SchemaAppService>.Instance))
				.AddSingleton(sp => new GalleryService(sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<CharacterDirectoryService>()))
				.AddSingleton(sp => new CharacterDirectoryService(
						sp.GetRequiredService<IHttpClientFactory>(),
						NullLogger<CharacterDirectoryService>.Instance))
				// The profile banner reads the profile fields and the character's scenes; both 404 here,
				// so the page degrades to the route's name and still composes its scope.
				.AddSingleton(sp => new CharacterProfileService(
						sp.GetRequiredService<IHttpClientFactory>(),
						sp.GetRequiredService<CharacterDirectoryService>()))
				.AddSingleton(sp => new SceneService(sp.GetRequiredService<IHttpClientFactory>(), TestAccountAuth.Of(sp)))
				// The profile page offers edit controls to the character's own account; nobody signs in here.
				.AddSingleton(sp => new AccountAuthService(sp.GetRequiredService<IHttpClientFactory>(), ctx.JSInterop.JSRuntime,
						NullLogger<AccountAuthService>.Instance, []))
				// The profile header is an application-backed SchemaWidget; it injects these.
				.AddSingleton(new SharpMUSH.Client.Services.ApplicationCatalog([]))
				.AddSingleton(Substitute.For<IPlayTerminalService>())
				.AddSingleton(sp => new ApplicationRegistryClient(
						sp.GetRequiredService<IHttpClientFactory>(),
						NullLogger<ApplicationRegistryClient>.Instance))
				.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();

		// The example pages compose from scoped layouts. Register the widget registry and a real
		// (HTTP-backed) layout service; the in-memory handler 404s /api/layouts/* so each scope falls
		// back to its code default.
		var registry = new WidgetRegistry();
		registry.Register(BuiltInWidgets.Named("QuickLinks"));
		registry.Register(BuiltInWidgets.Named("WelcomeText"));
		registry.Register(BuiltInWidgets.Named("CharacterGallery"));
		registry.Register(BuiltInWidgets.Named("WikiIndex"));
		registry.Register(BuiltInWidgets.Named("WikiBody"));
		ctx.Services
				.AddSingleton<IWidgetRegistry>(registry)
				.AddSingleton<ILayoutService>(sp => new LayoutService(
						sp.GetRequiredService<IHttpClientFactory>(),
						NullLogger<LayoutService>.Instance));

		ctx.JSInterop.Mode = JSRuntimeMode.Loose;
		return auth;
	}
}

/// <summary>
/// bUnit tests verifying that the wiki route pages render WikiView
/// with the correct Slug and Mode parameters.
/// </summary>
public class WikiPageRouteTests : TrackingBunitContext
{
	public WikiPageRouteTests()
	{
		this.AddWikiTestServices();
	}

	[TUnit.Core.Test]
	public async Task WikiIndex_RendersHeroAndCategoryGrid()
	{
		// The index composes from the "wiki-index" layout scope; its default layout is the
		// WikiIndex widget — a hero + auto-generated category grid sourced from WikiService.
		// The localizer here echoes keys, so the hero title renders as its resx key.
		var cut = Render<SharpMUSH.Client.Pages.WikiIndex>();

		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("NavWikiHeroTitle"))
				throw new InvalidOperationException("wiki-index layout not resolved yet");
		}, TimeSpan.FromSeconds(5));

		await Assert.That(cut.Markup).Contains("NavWikiHeroTitle");
		await Assert.That(cut.Markup).Contains("wiki-hero");
	}

	[TUnit.Core.Test]
	public async Task WikiPage_RendersWikiViewWithParameterSlug()
	{
		var cut = Render<SharpMUSH.Client.Pages.WikiPage>(p => p
				.Add(c => c.Slug, "Magic_System")
				.Add(c => c.Ns, "main"));

		var wikiView = cut.FindComponent<WikiView>();
		await Assert.That(wikiView).IsNotNull();
		await Assert.That(wikiView.Instance.Slug).IsEqualTo("Magic_System");
		await Assert.That(wikiView.Instance.Mode).IsEqualTo(WikiView.WikiMode.View);
	}

	[TUnit.Core.Test]
	public async Task WikiPageEdit_RendersWikiViewInEditModeWithSeededContent()
	{
		// Seed via IWikiService so the HTTP handler can return real data.
		// WikiHelpers.Slugify: "Magic System" -> "magic_system"
		var wikiSvc = Services.GetRequiredService<IWikiService>();
		await wikiSvc.CreateAsync("Magic System", "Content here.", authorDbref: "#1", WikiNamespace.Main);

		var host = Render<Components.MudHarness>(p => p
				.AddChildContent<SharpMUSH.Client.Pages.WikiPageEdit>(cp => cp
						.Add(c => c.Slug, "magic_system")
						.Add(c => c.Ns, "main")));
		var cut = host.FindComponent<SharpMUSH.Client.Pages.WikiPageEdit>();

		var wikiView = cut.FindComponent<WikiView>();
		await Assert.That(wikiView).IsNotNull();
		await Assert.That(wikiView.Instance.Slug).IsEqualTo("magic_system");
		await Assert.That(wikiView.Instance.Mode).IsEqualTo(WikiView.WikiMode.Edit);
	}

	[TUnit.Core.Test]
	public async Task WikiPageEdit_ColdLoad_RendersTheEditorInsteadOfABlankColumn()
	{
		var wikiSvc = Services.GetRequiredService<IWikiService>();
		await wikiSvc.CreateAsync("Magic System", "Content here.", authorDbref: "#1", WikiNamespace.Main);

		var host = Render<Components.MudHarness>(p => p
				.AddChildContent<SharpMUSH.Client.Pages.WikiPageEdit>(cp => cp
						.Add(c => c.Slug, "magic_system")
						.Add(c => c.Ns, "main")));
		var cut = host.FindComponent<SharpMUSH.Client.Pages.WikiPageEdit>();

		cut.WaitForAssertion(() =>
		{
			if (cut.FindComponents<WikiEdit>().Count == 0)
				throw new InvalidOperationException("editor not rendered yet");
		}, TimeSpan.FromSeconds(5));

		var editor = cut.FindComponent<WikiEdit>();
		await Assert.That(editor.Instance.Article).IsNotNull();
		await Assert.That(editor.Instance.Article!.Content).IsEqualTo("Content here.");
		await Assert.That(cut.Markup).Contains("wiki-edit-title");
	}

	[TUnit.Core.Test]
	public async Task WikiPageEdit_MissingPage_StartsFromTheTitleTheCreatorEntered()
	{
		// The sidebar's New page asks for a title and opens the editor at its slug; the slug alone
		// ("salt_market") is not what the creator typed.
		Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("/wiki/main/salt_market/edit?title=Salt%20Market");
		var host = Render<Components.MudHarness>(p => p
				.AddChildContent<SharpMUSH.Client.Pages.WikiPageEdit>(cp => cp
						.Add(c => c.Slug, "salt_market")
						.Add(c => c.Ns, "main")));
		var cut = host.FindComponent<SharpMUSH.Client.Pages.WikiPageEdit>();

		cut.WaitForAssertion(() =>
		{
			if (cut.FindComponents<WikiEdit>().Count == 0)
				throw new InvalidOperationException("editor not rendered yet");
		}, TimeSpan.FromSeconds(5));

		await Assert.That(cut.FindComponent<WikiEdit>().Instance.Article!.Title).IsEqualTo("Salt Market");
	}

	/// <summary>Opens the editor at <paramref name="slug"/>, types a summary, and publishes.</summary>
	private async Task PublishWithSummaryAsync(string slug, string summary)
	{
		var host = Render<Components.MudHarness>(p => p
				.AddChildContent<SharpMUSH.Client.Pages.WikiPageEdit>(cp => cp
						.Add(c => c.Slug, slug)
						.Add(c => c.Ns, "main")));
		var cut = host.FindComponent<SharpMUSH.Client.Pages.WikiPageEdit>();
		cut.WaitForAssertion(() =>
		{
			if (cut.FindComponents<WikiEdit>().Count == 0)
				throw new InvalidOperationException("editor not rendered yet");
		}, TimeSpan.FromSeconds(5));

		var editor = cut.FindComponent<WikiEdit>();
		editor.Instance.Article!.Content += "\nMore.";
		await editor.Find("input[name=summary]").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = summary });
		await editor.Find(".wiki-edit-publish").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
	}

	[TUnit.Core.Test]
	public async Task WikiPageEdit_Publish_SavesTheSummaryOnTheNewRevision()
	{
		var wikiSvc = Services.GetRequiredService<IWikiService>();
		var created = await wikiSvc.CreateAsync("Summary Page", "Content here.", authorDbref: "#1", WikiNamespace.Main);
		var page = created.Expect<WikiPage>();

		await PublishWithSummaryAsync("summary_page", "Fixed the opening line");

		var revisions = await wikiSvc.GetRevisionsAsync(page.Id);
		await Assert.That(revisions.Count).IsEqualTo(2);
		await Assert.That(revisions.Single(r => r.RevisionNumber == 2).EditSummary).IsEqualTo("Fixed the opening line");
	}

	[TUnit.Core.Test]
	public async Task WikiPageEdit_PublishingANewPage_SavesTheSummaryOnRevisionOne()
	{
		Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("/wiki/main/new_summary/edit?title=New%20Summary");

		await PublishWithSummaryAsync("new_summary", "First draft");

		var wikiSvc = Services.GetRequiredService<IWikiService>();
		var page = (await wikiSvc.GetBySlugAsync("new_summary", WikiNamespace.Main)).Expect<WikiPage>();
		var revisions = await wikiSvc.GetRevisionsAsync(page.Id);
		await Assert.That(revisions.Single().EditSummary).IsEqualTo("First draft");
	}
}

/// <summary>
/// Verifies view-time redlink resolution in WikiDisplay: wiki links to missing
/// pages gain class="wiki-redlink"; links to existing pages stay unmarked.
/// </summary>
public class WikiRedlinkRenderingTests : TrackingBunitContext
{
	public WikiRedlinkRenderingTests()
	{
		this.AddWikiTestServices();
	}

	[TUnit.Core.Test]
	public async Task WikiPage_MarksMissingLinksRed_LeavesExistingLinksAlone()
	{
		var wikiSvc = Services.GetRequiredService<IWikiService>();
		await wikiSvc.CreateAsync("Real Target", "I exist.", "#1", WikiNamespace.Main);
		await wikiSvc.CreateAsync("Linking Page",
				"See [[Real Target]] and [[Ghost Page]].", "#1", WikiNamespace.Main);

		var cut = Render<SharpMUSH.Client.Pages.WikiPage>(p => p
				.Add(c => c.Slug, "linking_page")
				.Add(c => c.Ns, "main"));

		// The exists round-trip completes asynchronously after first render.
		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("href=\"/wiki/main/ghost_page\" class=\"wiki-redlink\""))
				throw new InvalidOperationException("redlink not applied yet");
		}, TimeSpan.FromSeconds(5));

		await Assert.That(cut.Markup).Contains("href=\"/wiki/main/ghost_page\" class=\"wiki-redlink\"");
		await Assert.That(cut.Markup).Contains("href=\"/wiki/main/real_target\"");
		await Assert.That(cut.Markup).DoesNotContain("href=\"/wiki/main/real_target\" class=\"wiki-redlink\"");
	}
}

public class CharacterRouteTests : TrackingBunitContext
{
	private readonly BunitAuthorizationContext _auth;

	public CharacterRouteTests()
	{
		_auth = this.AddWikiTestServices();
	}

	/// <summary>
	/// Renders the real page and waits until the profile layout has resolved and the wiki body has
	/// settled into its empty state (the widget renders before its fetch completes).
	/// </summary>
	private IRenderedComponent<SharpMUSH.Client.Pages.CharacterProfile> RenderProfile(string name)
	{
		var cut = Render<SharpMUSH.Client.Pages.CharacterProfile>(p => p.Add(c => c.Name, name));
		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("WikiCharacterNoBio", StringComparison.Ordinal))
				throw new InvalidOperationException("character wiki body not settled yet");
		}, TimeSpan.FromSeconds(5));
		return cut;
	}

	/// <summary>
	/// A character with no wiki page is the normal case. The profile used to borrow the wiki's
	/// "This page does not exist yet" alert, which read as breakage on a character's own profile.
	/// [Authorize] does nothing in bUnit (pages render below AuthorizeRouteView), so this asserts
	/// the rendered wording directly rather than any redirect.
	/// </summary>
	[TUnit.Core.Test]
	public async Task CharacterProfile_WithoutBiography_StatesTheFactAndOffersToWriteOne()
	{
		// Staff may write any character's biography; the character's own player may write theirs.
		_auth.SetAuthorized("Scribe");
		_auth.SetPolicies("wiki.create");
		_auth.SetRoles(nameof(PortalRole.Royalty));
		_auth.SetClaims(new System.Security.Claims.Claim(PortalPermission.ClaimType, PortalPermission.WikiEdit));

		var markup = RenderProfile("Aurelia").Markup;

		// EchoLocalizer renders the indexed form as "Key(arg)", so this also pins the name argument.
		await Assert.That(markup).Contains("WikiCharacterNoBio(Aurelia)");
		await Assert.That(markup).Contains("WikiCharacterWriteBio");
		await Assert.That(markup).DoesNotContain("WikiPageNotExist");
		await Assert.That(markup).DoesNotContain("CreateThisPage");
	}

	/// <summary>
	/// wiki.create is not enough to write somebody else's biography: a player who neither plays the
	/// character nor is staff is not offered it, as the server would refuse it.
	/// </summary>
	[TUnit.Core.Test]
	public async Task CharacterProfile_WithoutBiography_SomeoneElsesCharacterHasNoCreateOffer()
	{
		_auth.SetAuthorized("Scribe");
		_auth.SetPolicies("wiki.create");
		_auth.SetClaims(new System.Security.Claims.Claim(PortalPermission.ClaimType, PortalPermission.WikiEdit));

		var markup = RenderProfile("Aurelia").Markup;

		await Assert.That(markup).Contains("WikiCharacterNoBio(Aurelia)");
		await Assert.That(markup).DoesNotContain("WikiCharacterWriteBio");
	}

	/// <summary>
	/// A reader who cannot create pages gets the same plain statement — not "Nothing to see here",
	/// which reads as a dead end on a character that plainly exists.
	/// </summary>
	[TUnit.Core.Test]
	public async Task CharacterProfile_WithoutBiography_UnprivilegedReaderSeesNoCreateOffer()
	{
		var markup = RenderProfile("Aurelia").Markup;

		await Assert.That(markup).Contains("WikiCharacterNoBio(Aurelia)");
		await Assert.That(markup).DoesNotContain("WikiCharacterWriteBio");
		await Assert.That(markup).DoesNotContain("NothingToSeeHere");
	}

	/// <summary>The ordinary wiki empty state is untouched — it is honest wording for a wiki page.</summary>
	[TUnit.Core.Test]
	public async Task WikiPage_WithoutArticle_KeepsTheWikiEmptyState()
	{
		_auth.SetAuthorized("Scribe");
		_auth.SetPolicies("wiki.create");

		var cut = Render<WikiView>(p => p
				.Add(v => v.Slug, "ghost_page")
				.Add(v => v.Mode, WikiView.WikiMode.View));

		cut.WaitForAssertion(() =>
		{
			if (!cut.Markup.Contains("WikiPageNotExist", StringComparison.Ordinal))
				throw new InvalidOperationException("wiki body not settled yet");
		}, TimeSpan.FromSeconds(5));

		await Assert.That(cut.Markup).DoesNotContain("WikiCharacterNoBio");
	}

	[TUnit.Core.Test]
	public async Task CharacterProfile_RendersWikiViewWithCharacterName()
	{
		// The profile composes from the "profile" scope; its default layout places the WikiBody
		// widget, which renders WikiView for the character supplied via the cascading page context.
		var cut = Render<SharpMUSH.Client.Pages.CharacterProfile>(p => p
				.Add(c => c.Name, "Gandalf"));

		cut.WaitForAssertion(() =>
		{
			if (cut.FindComponents<WikiView>().Count == 0)
				throw new InvalidOperationException("profile layout not resolved yet");
		}, TimeSpan.FromSeconds(5));

		var wikiView = cut.FindComponent<WikiView>();
		await Assert.That(wikiView).IsNotNull();
		await Assert.That(wikiView.Instance.Slug).IsEqualTo("Gandalf");
		await Assert.That(wikiView.Instance.Mode).IsEqualTo(WikiView.WikiMode.View);
	}
}

// The /help routes no longer render WikiView: help is the shipped helpfile corpus, not a wiki
// namespace. Their coverage lives in HelpPageTests.
