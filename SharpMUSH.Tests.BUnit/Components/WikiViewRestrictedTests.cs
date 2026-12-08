using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Components;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Services;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components;

/// <summary>Answers every page read the way the server answers a reader outside a private page.</summary>
internal sealed class RestrictedWikiHandler : HttpMessageHandler
{
	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
		Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
		{
			Content = new StringContent("""{"restricted":true}""", System.Text.Encoding.UTF8, "application/json")
		});
}

/// <summary>
/// A private page opened by someone who is not one of its members: the view says the page is restricted to its
/// members, and offers neither to create it nor to edit it, even to a reader who may create pages.
/// </summary>
public class WikiViewRestrictedTests : TrackingBunitContext
{
	public WikiViewRestrictedTests()
	{
		Services.AddMudServices();
		var auth = AddAuthorization();
		auth.SetAuthorized("reader");
		auth.SetPolicies("wiki.create");
		JSInterop.Mode = JSRuntimeMode.Loose;

		var apiClient = Track(new HttpClient(new RestrictedWikiHandler()) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(apiClient);
		Services
			.AddSingleton(factory)
			.AddSingleton(sp => new WikiService(sp.GetRequiredService<IHttpClientFactory>(), NullLogger<WikiService>.Instance))
			.AddSingleton<WikiMarkdigPipeline>().AddSingleton<SharpMUSH.Client.Services.SharpCodeHighlighter>()
			.AddSingleton(sp => new CharacterDirectoryService(sp.GetRequiredService<IHttpClientFactory>(), NullLogger<CharacterDirectoryService>.Instance))
			.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
	}

	[Test]
	public async Task APrivatePageSaysItIsRestricted_WithoutOfferingToCreateIt()
	{
		var cut = Render<WikiView>(p => p.Add(x => x.Slug, "council_minutes"));
		cut.WaitForState(() => cut.FindAll(".wiki-restricted").Count == 1, TimeSpan.FromSeconds(5));
		await Assert.That(cut.Markup).Contains("WikiPageRestricted");
		await Assert.That(cut.Markup).DoesNotContain("WikiPageNotExist");
		await Assert.That(cut.Markup).DoesNotContain("CreateThisPage");
		await Assert.That(cut.FindAll(".wiki-load-failed").Count).IsEqualTo(0);
	}
}
