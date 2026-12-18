using System.Net;
using System.Text;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages.Admin.Config;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using MarkupString;
using MarkupString.Ansi;
using SharpMUSH.Library.Markup;
using SharpMUSH.Tests.BUnit.Layout;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>Answers each request from its method and the path it asked for.</summary>
file sealed class RouteHandler(Func<HttpMethod, string, HttpResponseMessage> respond,
	Action<HttpMethod, string, string>? sent = null) : HttpMessageHandler
{
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath.TrimStart('/');
		var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
		sent?.Invoke(request.Method, path, body);
		return respond(request.Method, path);
	}
}

/// <summary>
/// The D1 section page (boards 28–29) rendered against the shipped schema and defaults for the Chat
/// category: section labels above cards of rows, the kit controls, the unsaved bottom bar and the
/// "In this section" table of contents.
/// </summary>
public class DynamicConfigPageTests : TrackingBunitContext
{
	/// <summary>What /api/configuration answers; a test may swap the body before it renders.</summary>
	private sealed class Served
	{
		public string Json { get; set; } = ConfigLayoutTests.RealConfigurationJson();

		/// <summary>What a save (PATCH) answers; null answers it as a read, with <see cref="Json"/>.</summary>
		public (HttpStatusCode Status, string Body)? Save { get; set; }

		/// <summary>What a conflict check (<c>POST api/configuration/conflicts</c>) answers, and the bodies it was sent.</summary>
		public ConfigConflictReport[] Conflicts { get; set; } = [];

		/// <summary>Each conflict check sent, as its method and body.</summary>
		public List<(HttpMethod Method, string Body)> ConflictChecks { get; } = [];

		/// <summary>When set, a conflict check fails with this status instead of answering <see cref="Conflicts"/>.</summary>
		public HttpStatusCode? ConflictFailure { get; set; }

		/// <summary>What the media library (<c>api/wiki-assets</c>) lists.</summary>
		public WikiAssetInfo[] Assets { get; set; } = [];
	}

	private readonly Served _served = new();

	private readonly BunitAuthorizationContext _auth;

	public DynamicConfigPageTests()
	{
		var client = Track(new HttpClient(new RouteHandler((method, path) =>
			path == "api/configuration/conflicts"
				? _served.ConflictFailure is { } failure
					? new HttpResponseMessage(failure)
					: new HttpResponseMessage(HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(_served.Conflicts) }
			: path == "api/wiki-assets"
				? new HttpResponseMessage(HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(_served.Assets) }
			: method == HttpMethod.Patch && _served.Save is var (status, body)
				? new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
				: new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent(_served.Json, Encoding.UTF8, "application/json")
				},
			(method, path, body) =>
			{
				if (path == "api/configuration/conflicts") _served.ConflictChecks.Add((method, body));
			}))
		{ BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(client);
		Services.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
			.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
			.AddSingleton<AdminConfigService>()
			.AddSingleton<ConfigSchemaService>()
			.AddSingleton<WikiAssetService>()
			.AddSingleton<ServerInfoService>(new StubServerInfoService(guestsEnabled: true))
			.AddLocalization();
		JSInterop.Mode = JSRuntimeMode.Loose;
		_auth = AddAuthorization();
		_auth.SetAuthorized("staff");
		_auth.SetPolicies("config.admin", "media.admin", "media.upload");
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/chat");
	}

	private IRenderedComponent<DynamicConfig> RenderChat()
	{
		var cut = Render<DynamicConfig>(p => p.Add(x => x.Category, "chat"));
		cut.WaitForAssertion(() => cut.Find(".cfg-row"), TimeSpan.FromSeconds(5));
		return cut;
	}

	private static int ChatGroups()
	{
		var schema = SchemaBuilder.BuildSchema();
		return schema.Properties.Values
			.Where(p => p.Category.Equals("Chat", StringComparison.OrdinalIgnoreCase))
			.Select(p => p.Group ?? "General")
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.Count();
	}

	[Test]
	public async Task OptionKeys_StayHiddenUntilAskedFor_AndTheChoiceIsRemembered()
	{
		var cut = RenderChat();
		await Assert.That(cut.FindAll(".cfg-row-key").Count).IsEqualTo(0)
			.Because("an option's key is for mush.cnf and @config, not for reading the page");

		await cut.Find(".cfg-show-keys").ClickAsync();

		await Assert.That(cut.Find(".cfg-row[data-config-option='Chat.MaxChannels'] .cfg-row-key").TextContent).IsEqualTo("Chat.MaxChannels");
		await Assert.That(cut.Find(".cfg-show-keys").GetAttribute("aria-pressed")).IsEqualTo("true");
		var stored = JSInterop.Invocations["localStorage.setItem"].Last().Arguments;
		await Assert.That(stored[0]).IsEqualTo("sharpmush.config.showkeys");
		await Assert.That(stored[1]).IsEqualTo("1");

		await cut.Find(".cfg-show-keys").ClickAsync();
		await Assert.That(cut.FindAll(".cfg-row-key").Count).IsEqualTo(0);
	}

	[Test]
	public async Task OptionKeys_ShowFromTheStart_WhenTheViewerChoseThemBefore()
	{
		JSInterop.Setup<string?>("localStorage.getItem", "sharpmush.config.showkeys").SetResult("1");
		var cut = RenderChat();

		await Assert.That(cut.FindAll(".cfg-row-key").Count).IsEqualTo(cut.FindAll(".cfg-row").Count);
	}

	[Test]
	public async Task OptionNavigationPreservesDraftAndIdentifiesRenderedControl()
	{
		var cut = RenderChat();
		await cut.Find(".cfg-row[data-config-option='Chat.NoisyCEmit']").QuerySelector("button[role=switch]")!.ClickAsync();
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/chat#config-option-Chat.NoisyCEmit");
		cut.Render(parameters => parameters.Add(page => page.Category, "chat"));
		await Assert.That(cut.FindAll(".cfg-unsaved").Count).IsEqualTo(1);
		await Assert.That(cut.Find("[data-config-option='Chat.NoisyCEmit']").QuerySelector("button[role=switch]") is not null).IsTrue();
		cut.WaitForState(() => JSInterop.Invocations.Any(invocation => invocation.Identifier == "sharpmushLayout.focusConfigurationOption"));
		await Assert.That(JSInterop.Invocations["sharpmushLayout.focusConfigurationOption"].Last().Arguments[0]).IsEqualTo("Chat.NoisyCEmit");
	}

	[Test]
	public async Task RendersGroupsAsSectionLabelsWithCards()
	{
		var cut = RenderChat();
		await Assert.That(cut.FindAll(".cfg-group .kit-section-label").Count).IsEqualTo(ChatGroups());
		await Assert.That(cut.FindAll(".cfg-group .kit-card").Count).IsEqualTo(ChatGroups());
		await Assert.That(cut.Find(".kit-page-head h1").TextContent).IsEqualTo("Chat");
	}

	[Test]
	public async Task RowShowsNameKeyAndHelp()
	{
		var cut = RenderChat();
		var row = cut.Find(".cfg-row[data-config-option='Chat.MaxChannels']");
		await Assert.That(row.QuerySelector(".cfg-row-name")!.TextContent).Contains("Max Channels");
		await Assert.That(row.QuerySelector(".cfg-row-help")).IsNotNull();
	}

	/// <summary>
	/// The listener options a mush.cnf carries that nothing reads are marked as not used, with what sets
	/// them instead, so nobody edits one and waits for a restart that changes nothing (#1565).
	/// </summary>
	[Test]
	public async Task UnusedOptionsAreMarked_WithWhatSetsThemInstead()
	{
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/net");
		var cut = Render<DynamicConfig>(p => p.Add(x => x.Category, "net"));
		cut.WaitForAssertion(() => cut.Find(".cfg-row"), TimeSpan.FromSeconds(5));
		AngleSharp.Dom.IElement Row(string key) =>
			cut.Find($".cfg-row[data-config-option='{key}']");

		var portal = Row("Net.PortalPort");
		await Assert.That(portal.QuerySelector(".cfg-row-unused")!.TextContent).IsEqualTo("Not used");
		var note = portal.QuerySelector(".cfg-row-unused-note")!;
		await Assert.That(note.TextContent).Contains("ASPNETCORE_URLS");
		await Assert.That(portal.QuerySelector("input")!.GetAttribute("aria-describedby")!.Split(' ')).Contains(note.Id!);
		foreach (var key in new[] { "Net.SslPortalPort", "Net.IpAddr", "Net.SslIpAddr", "Net.SocketFile", "Net.UseWebsockets",
			"Net.WebsocketUrl" })
			await Assert.That(Row(key).QuerySelector(".cfg-row-unused")).IsNotNull().Because(key);

		// port and ssl_port are read-only: they are set where the game is installed, and the row says where to look.
		foreach (var key in new[] { "Net.Port", "Net.SslPort" })
		{
			var row = Row(key);
			await Assert.That(row.QuerySelector(".cfg-row-unused")).IsNull().Because(key);
			await Assert.That(row.QuerySelector("input")!.HasAttribute("readonly")).IsTrue().Because(key);
			var setBy = row.QuerySelector($"#cfg-setby-{key.Replace('.', '-').ToLowerInvariant()}")!;
			await Assert.That(setBy.TextContent).Contains("help @config net ports").Because(key);
			await Assert.That(row.QuerySelector("input")!.GetAttribute("aria-describedby")!.Split(' ')).Contains(setBy.Id!).Because(key);
		}
		await Assert.That(Row("Net.MudName").QuerySelector(".cfg-row-unused")).IsNull();
	}

	[Test]
	public async Task SingleCharPattern_RendersTheNarrowInput_AndNumericShowsItsRange()
	{
		var cut = RenderChat();
		var alias = cut.Find(".cfg-row[data-config-option='Chat.ChatTokenAlias']");
		await Assert.That(alias.QuerySelector("input.cfg-text--char")).IsNotNull()
			.Because("the chat token is one character; README §6.4 keys the narrow input on the ^.$ pattern");
		var max = cut.Find(".cfg-row[data-config-option='Chat.MaxChannels']");
		await Assert.That(max.QuerySelector("input.cfg-num")).IsNotNull();
		await Assert.That(max.QuerySelector(".cfg-range")!.TextContent).Contains("–");
	}

	[Test]
	public async Task Switch_IsARoleSwitch_AndTogglingMarksTheRowChanged_AndShowsTheUnsavedBar()
	{
		var cut = RenderChat();
		var row = cut.Find(".cfg-row[data-config-option='Chat.NoisyCEmit']");
		var toggle = row.QuerySelector("button[role=switch]")!;
		var before = toggle.GetAttribute("aria-checked");
		await Assert.That(cut.FindAll(".cfg-unsaved").Count).IsEqualTo(0);

		await toggle.ClickAsync();

		row = cut.Find(".cfg-row[data-config-option='Chat.NoisyCEmit']");
		await Assert.That(row.QuerySelector("button[role=switch]")!.GetAttribute("aria-checked")).IsNotEqualTo(before);
		await Assert.That(row.QuerySelector(".cfg-row-changed")).IsNotNull();
		await Assert.That(cut.Find(".cfg-unsaved .cfg-count").TextContent).Contains("1");
		await Assert.That(cut.Find(".cfg-unsaved button.kit-capsule--primary").TextContent).Contains("Save");
	}

	[Test]
	public async Task ARefusedSave_PutsTheServersReasonUnderItsField_AndKeepsTheEdit()
	{
		_served.Save = (HttpStatusCode.BadRequest, """{ "errors": { "Chat.NoisyCEmit": "sharp-refusal-reason" } }""");
		var cut = RenderChat();
		await cut.Find(".cfg-row[data-config-option='Chat.NoisyCEmit']").QuerySelector("button[role=switch]")!.ClickAsync();

		await cut.Find(".cfg-unsaved button.kit-capsule--primary").ClickAsync();

		cut.WaitForAssertion(() => cut.Find(".cfg-row-error"), TimeSpan.FromSeconds(5));
		var row = cut.Find(".cfg-row[data-config-option='Chat.NoisyCEmit']");
		var error = row.QuerySelector(".cfg-row-error")!;
		await Assert.That(error.TextContent).IsEqualTo("sharp-refusal-reason");
		await Assert.That(row.QuerySelector("button[role=switch]")!.GetAttribute("aria-describedby")).Contains(error.Id!);
		await Assert.That(cut.Find(".cfg-unsaved .cfg-count").TextContent).Contains("1");
	}

	[Test]
	public async Task UnsavedBar_ResetChangesClearsIt()
	{
		var cut = RenderChat();
		await cut.Find(".cfg-row[data-config-option='Chat.NoisyCEmit']").QuerySelector("button[role=switch]")!.ClickAsync();
		await cut.Find(".cfg-unsaved .cfg-reset").ClickAsync();
		await Assert.That(cut.FindAll(".cfg-unsaved").Count).IsEqualTo(0);
		await Assert.That(cut.FindAll(".cfg-row-changed").Count).IsEqualTo(0);
	}

	[Test]
	public async Task TocListsGroupsWithCounts_AndLinksToThem()
	{
		var cut = RenderChat();
		var toc = cut.FindAll(".cfg-toc");
		await Assert.That(toc.Count).IsEqualTo(ChatGroups());
		await Assert.That(toc[0].GetAttribute("href")).IsEqualTo("/admin/config/chat#group-general")
			.Because("a bare #anchor resolves against <base href> and navigates to the site root");
		await Assert.That(toc[0].QuerySelector(".cfg-toc-count")!.TextContent).IsEqualTo("2");
		await Assert.That(cut.Find("#group-general")).IsNotNull();
	}

	[Test]
	public async Task TocHighlightsTheGroupNamedInTheFragment()
	{
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/chat#group-limits");
		var cut = RenderChat();
		var current = cut.Find(".cfg-toc--current");
		await Assert.That(current.GetAttribute("href")).IsEqualTo("/admin/config/chat#group-limits");
		await Assert.That(current.GetAttribute("aria-current")).IsEqualTo("location");
		await Assert.That(cut.FindAll(".cfg-toc--current").Count).IsEqualTo(1);
	}

	[Test]
	public async Task TocFollowsTheFragmentAsItChanges()
	{
		var cut = RenderChat();
		await Assert.That(cut.FindAll(".cfg-toc--current").Count).IsEqualTo(0);
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/chat#group-economy");
		cut.WaitForAssertion(() => cut.Find(".cfg-toc--current"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".cfg-toc--current").GetAttribute("href")).IsEqualTo("/admin/config/chat#group-economy");
	}

	[Test]
	public async Task ReRenderingWithTheSameCategory_KeepsUnsavedChanges()
	{
		// The router re-renders the page on a hash-only navigation; the edits must survive it.
		var cut = RenderChat();
		await cut.Find(".cfg-row[data-config-option='Chat.NoisyCEmit']").QuerySelector("button[role=switch]")!.ClickAsync();
		await Assert.That(cut.FindAll(".cfg-unsaved").Count).IsEqualTo(1);

		cut.Render(p => p.Add(x => x.Category, "chat"));
		await Task.Delay(200);

		await Assert.That(cut.FindAll(".cfg-unsaved").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".cfg-row-changed").Count).IsEqualTo(1);
	}

	[Test]
	public async Task ClickingATocLinkMarksItCurrent_WithoutALocationChange()
	{
		// A hash-only navigation raises no LocationChanged in Blazor, so the click itself must do it.
		var cut = RenderChat();
		await cut.FindAll(".cfg-toc")[2].ClickAsync();
		await Assert.That(cut.Find(".cfg-toc--current").GetAttribute("href")).IsEqualTo("/admin/config/chat#group-economy");
	}

	[Test]
	public async Task HelpTextIsAssociatedWithItsControl()
	{
		var cut = RenderChat();
		var row = cut.Find(".cfg-row[data-config-option='Chat.MaxChannels']");
		var input = row.QuerySelector("input.cfg-num")!;
		var describedBy = input.GetAttribute("aria-describedby");
		await Assert.That(describedBy).IsNotNull();
		var help = row.QuerySelector($"#{describedBy}")!;
		await Assert.That(help.ClassList).Contains("cfg-row-help");
	}

	[Test]
	public async Task DeclaredGroupsWithNoProperties_FallBackToOneCard_AndNoToc()
	{
		// An inconsistent schema: groups are declared but every property names a group that is not.
		var schema = SchemaBuilder.BuildSchema();
		foreach (var prop in schema.Properties.Values.Where(p => p.Category.Equals("Dump", StringComparison.OrdinalIgnoreCase)))
		{
			prop.Group = "Elsewhere";
		}
		_served.Json = System.Text.Json.JsonSerializer.Serialize(new ConfigurationResponse
		{
			Configuration = SharpMUSH.Configuration.Options.SharpMUSHOptions.Default(),
			Schema = schema
		});
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/dump");
		var cut = Render<DynamicConfig>(p => p.Add(x => x.Category, "dump"));
		cut.WaitForAssertion(() => cut.Find(".cfg-row"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".cfg-group .kit-card").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".cfg-toc").Count).IsEqualTo(0);
	}

	[Test]
	public async Task FlatCategory_HasOneCardAndNoToc()
	{
		// Every shipped category has groups, so a flat one is built from the real schema with Dump's
		// group removed: one flat card, no table of contents.
		var schema = SchemaBuilder.BuildSchema();
		foreach (var prop in schema.Properties.Values.Where(p => p.Category.Equals("Dump", StringComparison.OrdinalIgnoreCase)))
		{
			prop.Group = null;
		}
		schema.Categories.First(c => c.Name.Equals("Dump", StringComparison.OrdinalIgnoreCase)).Groups.Clear();
		_served.Json = System.Text.Json.JsonSerializer.Serialize(new ConfigurationResponse
		{
			Configuration = SharpMUSH.Configuration.Options.SharpMUSHOptions.Default(),
			Schema = schema
		});
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/dump");
		var cut = Render<DynamicConfig>(p => p.Add(x => x.Category, "dump"));
		cut.WaitForAssertion(() => cut.Find(".cfg-row"), TimeSpan.FromSeconds(5));
		await Assert.That(cut.FindAll(".cfg-group .kit-card").Count).IsEqualTo(1);
		await Assert.That(cut.FindAll(".cfg-toc").Count).IsEqualTo(0);
	}

	/// <summary>
	/// A picture option shows its picture and a gallery of the media uploads; choosing one puts its address in
	/// the field as an unsaved change.
	/// </summary>
	[Test]
	public async Task PictureOption_ChoosesFromTheMediaLibrary()
	{
		const string url = "/api/wiki-assets/abc/crest.png";
		_served.Assets =
		[
			new("abc", "crest.png", url, "image/png", 10, "", "#1", DateTimeOffset.UtcNow),
			new("def", "rules.pdf", "/api/wiki-assets/def/rules.pdf", "application/pdf", 10, "", "#1", DateTimeOffset.UtcNow)
		];
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/cosmetic");
		var cut = Render<DynamicConfig>(p => p.Add(x => x.Category, "cosmetic"));
		cut.WaitForAssertion(() => cut.Find(".cfg-image"), TimeSpan.FromSeconds(5));
		AngleSharp.Dom.IElement Row() =>
			cut.Find(".cfg-row[data-config-option='Cosmetic.PortalLogo']");

		await Assert.That(Row().QuerySelector(".cfg-image-preview img")!.GetAttribute("src")).IsEqualTo("assets/Logo.svg");

		await Row().QuerySelector("button[aria-expanded]")!.ClickAsync();
		cut.WaitForAssertion(() => _ = Row().QuerySelector(".cfg-image-tile") ?? throw new InvalidOperationException("no tiles yet"), TimeSpan.FromSeconds(5));
		await Assert.That(Row().QuerySelectorAll(".cfg-image-tile").Length).IsEqualTo(1).Because("only pictures are offered");

		await Row().QuerySelector(".cfg-image-tile")!.ClickAsync();

		await Assert.That(Row().QuerySelector("input.cfg-text")!.GetAttribute("value")).IsEqualTo(url);
		await Assert.That(Row().QuerySelector(".cfg-row-changed")).IsNotNull();
		await Assert.That(Row().QuerySelector(".cfg-image-gallery")).IsNull();
	}

	private IRenderedComponent<DynamicConfig> RenderCosmetic()
	{
		Services.GetRequiredService<BunitNavigationManager>().NavigateTo("/admin/config/cosmetic");
		var cut = Render<DynamicConfig>(p => p.Add(x => x.Category, "cosmetic"));
		cut.WaitForAssertion(() => cut.Find(".cfg-image"), TimeSpan.FromSeconds(5));
		return cut;
	}

	private static AngleSharp.Dom.IElement Row(IRenderedComponent<DynamicConfig> cut, string key) =>
		cut.Find($".cfg-row[data-config-option='{key}']");

	/// <summary>
	/// A formatted option (wall_prefix) is a field showing its text, with the format menu beside it; a stored
	/// formatted value shows as its words, and typing stores what was typed as an unsaved change.
	/// </summary>
	[Test]
	public async Task FormattedOption_IsEditedWithTheFormatMenu()
	{
		var options = SharpMUSH.Configuration.Options.SharpMUSHOptions.Default();
		var red = MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false)), "Notice:");
		_served.Json = System.Text.Json.JsonSerializer.Serialize(new ConfigurationResponse
		{
			Configuration = options with { Cosmetic = options.Cosmetic with { WallPrefix = ConfigMarkup.Store(red) } },
			Schema = SchemaBuilder.BuildSchema()
		});
		var cut = RenderCosmetic();
		AngleSharp.Dom.IElement Field() => Row(cut, "Cosmetic.WallPrefix").QuerySelector("textarea")!;

		await Assert.That(Field().GetAttribute("value") ?? Field().TextContent).IsEqualTo("Notice:");
		await Assert.That(Row(cut, "Cosmetic.WallPrefix").QuerySelector(".fm-toggle")).IsNotNull();
		await Assert.That(Row(cut, "Cosmetic.WallPrefix").QuerySelector("input.cfg-text")).IsNull();

		await Field().InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Notice!" });

		await Assert.That(Row(cut, "Cosmetic.WallPrefix").QuerySelector(".cfg-row-changed")).IsNotNull();
		await Assert.That(cut.Find(".cfg-unsaved .cfg-count").TextContent).Contains("1");
	}

	/// <summary>An empty favicon previews what the tab shows: the portal logo being drafted, else the SharpMUSH logo.</summary>
	[Test]
	public async Task EmptyFavicon_PreviewsThePortalLogo()
	{
		var cut = RenderCosmetic();
		AngleSharp.Dom.IElement Favicon() => Row(cut, "Cosmetic.PortalFavicon").QuerySelector(".cfg-image-preview img")!;
		await Assert.That(Favicon().GetAttribute("src")).IsEqualTo("assets/Logo.svg");

		await Row(cut, "Cosmetic.PortalLogo").QuerySelector("input.cfg-text")!.ChangeAsync(
			new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "/api/wiki-assets/abc/crest.png" });

		await Assert.That(Favicon().GetAttribute("src")).IsEqualTo("/api/wiki-assets/abc/crest.png");
	}

	/// <summary>
	/// config.admin does not grant the media library: without media.admin or media.upload the field takes an
	/// address only, rather than offering a gallery that would come back empty.
	/// </summary>
	[Test]
	public async Task WithoutMediaPermissions_TheGalleryIsNotOffered()
	{
		_auth.SetPolicies("config.admin");

		var cut = RenderCosmetic();

		await Assert.That(Row(cut, "Cosmetic.PortalLogo").QuerySelector("button[aria-expanded]")).IsNull();
		await Assert.That(Row(cut, "Cosmetic.PortalLogo").QuerySelector("input.cfg-text")).IsNotNull();
	}

	/// <summary>
	/// Lowering the page log's retention asks the server what it would delete, and says so under the option before
	/// anything is saved; putting the value back takes the callout away.
	/// </summary>
	[Test]
	public async Task TighterRetention_CallsOutThePagesItWouldDelete_BeforeSaving()
	{
		_served.Conflicts =
		[
			new ConfigConflictReport("page_log_retention_days", "Chat.PageLogRetentionDays", ConfigConflictKind.PageLogRetention,
				"7", 3, [])
		];
		var cut = RenderChat();
		var row = cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays']");
		var original = row.QuerySelector("input.cfg-num")!.GetAttribute("value");

		await row.QuerySelector("input.cfg-num")!.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "7" });

		cut.WaitForAssertion(() => cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] .cfg-conflict"));
		var callout = cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] .cfg-conflict");
		await Assert.That(callout.TextContent).Contains("3 logged pages are older than 7 days.");
		var (method, body) = _served.ConflictChecks[^1];
		await Assert.That(method).IsEqualTo(HttpMethod.Post);
		await Assert.That(System.Text.Json.JsonDocument.Parse(body).RootElement
			.GetProperty("Chat.PageLogRetentionDays").ToString()).IsEqualTo("7");
		await Assert.That(cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] input.cfg-num").GetAttribute("aria-describedby"))
			.Contains(callout.Id!);
		await Assert.That(cut.FindAll(".cfg-row[data-config-option='Chat.MaxChannels'] .cfg-conflict").Count).IsEqualTo(0);

		await cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] input.cfg-num")
			.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = original });

		cut.WaitForState(() => cut.FindAll(".cfg-conflict").Count == 0, TimeSpan.FromSeconds(5));
	}

	/// <summary>
	/// Moving to another category drops the draft, and the callout with it: back on the first category the option
	/// shows its stored value and no warning about a change that is no longer there.
	/// </summary>
	[Test]
	public async Task AnotherCategory_DropsTheCallout_WithTheDraft()
	{
		_served.Conflicts =
		[
			new ConfigConflictReport("page_log_retention_days", "Chat.PageLogRetentionDays", ConfigConflictKind.PageLogRetention,
				"7", 3, [])
		];
		var cut = RenderChat();
		await cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] input.cfg-num")
			.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "7" });
		cut.WaitForAssertion(() => cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] .cfg-conflict"));

		cut.Render(p => p.Add(x => x.Category, "limit"));
		cut.WaitForAssertion(() => cut.Find(".cfg-row[data-config-option^='Limit.']"), TimeSpan.FromSeconds(5));
		cut.Render(p => p.Add(x => x.Category, "chat"));
		cut.WaitForAssertion(() => cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays']"), TimeSpan.FromSeconds(5));

		await Assert.That(cut.FindAll(".cfg-conflict").Count).IsEqualTo(0);
	}

	/// <summary>A check that fails shows no callout: an older answer would describe a value no longer in the draft.</summary>
	[Test]
	public async Task FailedCheck_ShowsNoCallout()
	{
		_served.Conflicts =
		[
			new ConfigConflictReport("page_log_retention_days", "Chat.PageLogRetentionDays", ConfigConflictKind.PageLogRetention,
				"7", 3, [])
		];
		var cut = RenderChat();
		await cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] input.cfg-num")
			.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "7" });
		cut.WaitForAssertion(() => cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] .cfg-conflict"));

		_served.ConflictFailure = HttpStatusCode.InternalServerError;
		await cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] input.cfg-num")
			.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "3" });

		cut.WaitForState(() => cut.FindAll(".cfg-conflict").Count == 0, TimeSpan.FromSeconds(5));
		await Assert.That(cut.Find(".cfg-row[data-config-option='Chat.PageLogRetentionDays'] input.cfg-num")
			.GetAttribute("value")).IsEqualTo("3");
	}

	/// <summary>The callout lists the largest offenders it was given, with what they measure, and counts the rest.</summary>
	[Test]
	public async Task Callout_ListsTheExamples_AndCountsTheRest()
	{
		var report = new ConfigConflictReport("max_attribute_value_length", "Limit.MaxAttributeValueLength",
			ConfigConflictKind.AttributeValueLength, "1000", 12,
			[new ConfigConflictExample("Notice Board(#45)", "POST`1", 4096), new ConfigConflictExample("Wizard(#1)", "LOG", 1001)]);

		var cut = Render<ConfigConflictCallout>(p => p.Add(x => x.Report, report));

		await Assert.That(cut.Find(".cfg-conflict-summary").TextContent)
			.IsEqualTo("12 attribute values are already longer than 1000 bytes. They keep their values; a write longer than 1000 bytes is refused.");
		var items = cut.FindAll(".cfg-conflict-list li");
		await Assert.That(items.Count).IsEqualTo(2);
		await Assert.That(items[0].TextContent).Contains("Notice Board(#45)");
		await Assert.That(items[0].QuerySelector(".cfg-conflict-attribute")!.TextContent).IsEqualTo("POST`1");
		await Assert.That(items[0].QuerySelector(".cfg-conflict-measure")!.TextContent).IsEqualTo("4096 bytes");
		await Assert.That(cut.Find(".cfg-conflict-more").TextContent).IsEqualTo("and 10 more");
	}
}
