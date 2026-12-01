using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components.Schema;
using SharpMUSH.Client.Models.Applications;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>
/// An application whose host already heads it with its name (Play's sidebar card) shows that name once (#3002): the
/// renderers leave out the document's title, and keep every heading below it. Without the host's title, the page keeps
/// the document's title.
/// </summary>
public class SchemaHostTitleTests : TrackingBunitContext
{
	public SchemaHostTitleTests()
	{
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(Track(new HttpClient { BaseAddress = new Uri("https://localhost:8081/") }));
		Services.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton(sp => new SchemaAppService(sp.GetRequiredService<IHttpClientFactory>(), NullLogger<SchemaAppService>.Instance))
			.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private static PortalSchemaDocument Scenes(string kind) => new(
		Kind: kind,
		SchemaVersion: 1,
		Title: "Today's Scenes",
		DataSource: null,
		Pages:
		[
			new SchemaPage("now", "Now", 1, [new SchemaSection("Running now", 1, null, [new SchemaElement(Kind: "markdown", Value: "Tavern brawl")])], null, null),
			new SchemaPage("later", "Later", 2, [new SchemaSection("Upcoming", 1, null, [new SchemaElement(Kind: "markdown", Value: "Moot at dusk")])], null, null),
		],
		Actions: null);

	[Test]
	public async Task AView_TitledByItsHost_LeavesOutTheDocumentTitle_AndKeepsTheHeadingsBelowIt()
	{
		var cut = Render<SchemaViewRenderer>(p => p.Add(x => x.Document, Scenes("view")).Add(x => x.TitledByHost, true));

		await Assert.That(cut.FindAll(".schema-title")).IsEmpty();
		await Assert.That(cut.Markup).DoesNotContain("Today's Scenes");
		await Assert.That(cut.FindAll(".schema-page-title").Select(h => h.TextContent)).IsEquivalentTo(["Now", "Later"]);
		await Assert.That(cut.FindAll(".kit-card-title").Select(h => h.TextContent)).IsEquivalentTo(["Running now", "Upcoming"]);
	}

	[Test]
	public async Task AView_OnItsOwnPage_KeepsTheDocumentTitle()
	{
		var cut = Render<SchemaViewRenderer>(p => p.Add(x => x.Document, Scenes("view")));

		await Assert.That(cut.Find("h2.schema-title").TextContent).IsEqualTo("Today's Scenes");
		await Assert.That(cut.FindAll(".kit-card-title").Count).IsEqualTo(2);
	}

	[Test]
	public async Task AView_TitledByItsHost_WithNothingElseToShow_SaysSo()
	{
		var empty = Scenes("view") with { Pages = [new SchemaPage("now", null, 1, [], null, null)] };

		var cut = Render<SchemaViewRenderer>(p => p.Add(x => x.Document, empty).Add(x => x.TitledByHost, true));

		await Assert.That(cut.Markup).Contains("WidNothingToDisplay").Because("the hidden title is not something to show");
	}

	[Test]
	public async Task AForm_TitledByItsHost_LeavesOutTheDocumentTitle()
	{
		var titled = Render<SchemaFormRenderer>(p => p.Add(x => x.Document, Scenes("form")).Add(x => x.TitledByHost, true));
		var standalone = Render<SchemaFormRenderer>(p => p.Add(x => x.Document, Scenes("form")));

		await Assert.That(titled.Markup).DoesNotContain("Today's Scenes");
		await Assert.That(standalone.Markup).Contains("Today's Scenes");
	}
}
