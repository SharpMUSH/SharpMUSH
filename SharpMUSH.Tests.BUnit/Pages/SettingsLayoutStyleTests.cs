using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Portal;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>One character, and the account's layout style choice as last sent.</summary>
internal sealed class SettingsLayoutChoiceHandler : HttpMessageHandler
{
	public AccountLayoutStyle? Sent { get; private set; }

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath.TrimStart('/');
		if (request.Method == HttpMethod.Get && path == "api/account/characters")
		{
			return new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = JsonContent.Create(new[]
				{
					new { DbrefNumber = 7, CreationTime = 1L, Name = "Iris", Flags = "PLAYER", IsActing = true, ThemeId = (string?)null, Accent = (string?)null, Vision = (string?)null },
				}),
			};
		}

		if (request.Method == HttpMethod.Put && path == "api/layout-styles/mine")
		{
			Sent = await request.Content!.ReadFromJsonAsync<AccountLayoutStyle>(cancellationToken);
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Sent) };
		}

		return new HttpResponseMessage(HttpStatusCode.NotFound);
	}
}

/// <summary>
/// Settings › Theme's layout style row: shown only when staff let players choose, the game default first, and a
/// choice saved to the account and worn at once.
/// </summary>
public class SettingsLayoutStyleTests : TrackingBunitContext
{
	private SettingsLayoutChoiceHandler Seed()
	{
		this.AddAuthorization().SetAuthorized("headwiz");
		var handler = new SettingsLayoutChoiceHandler();
		var client = Track(new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(Arg.Any<string>()).Returns(client);
		var themes = ThemeServiceSubstitute.Create();
		themes.Themes.Returns(BuiltInThemes.All);
		themes.Defaults.Returns(new PortalThemeDefaults(BuiltInThemes.PhosphorId, BuiltInThemes.DaylightId));

		Services
			.AddMudServices()
			.AddSingleton(factory)
			.AddEchoLocalizer()
			.AddSingleton(themes)
			.AddSingleton(sp => new AccountAuthService(factory, sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>(),
				NullLogger<AccountAuthService>.Instance, []));

		JSInterop.Mode = JSRuntimeMode.Loose;
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.loggedOut").SetResult(null);
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.sessionToken").SetResult("session-token-1");
		JSInterop.Setup<string?>("sessionStorage.getItem", "sharpmush.account.username").SetResult("headwiz");
		return handler;
	}

	private async Task OfferAsync(params string[] choosable)
		=> await Services.GetRequiredService<LayoutStyleService>().AdoptAsync(
			new PortalLayoutStylesResponse(BuiltInLayoutStyles.All, "masthead", choosable));

	[Test]
	public async Task NoRowWhenPlayersMayNotChoose()
	{
		Seed();
		await OfferAsync();

		var cut = Render<SettingsTheme>();

		await Assert.That(cut.FindAll("#layout-style")).IsEmpty();
	}

	[Test]
	public async Task AChoiceStaffWithdrewKeepsTheRowToSayWhyEvenWithNothingLeftToChoose()
	{
		Seed();
		await OfferAsync("codex");
		await Services.GetRequiredService<LayoutStyleService>().SetMineAsync("codex");
		await OfferAsync();

		var cut = Render<SettingsTheme>();

		await Assert.That(cut.Find("#layout-style-note").TextContent.Trim()).IsEqualTo("NavLayoutStyleWithdrawn");
		var options = cut.FindAll("#layout-style .settings-theme-option").Select(o => o.GetAttribute("data-layout")).ToList();
		await Assert.That(options).IsEquivalentTo(["default"]);
	}

	[Test]
	public async Task TheGameDefaultComesFirstThenTheTickedStyles()
	{
		Seed();
		await OfferAsync("codex", "console");

		var cut = Render<SettingsTheme>();

		var options = cut.FindAll("#layout-style .settings-theme-option").Select(o => o.GetAttribute("data-layout")).ToList();
		await Assert.That(options).IsEquivalentTo(["default", "codex", "console"]);
		await Assert.That(cut.Find("#layout-style [data-layout='default']").TextContent).Contains("NavThemeGameDefault(Masthead)");
		await Assert.That(cut.Find("#layout-style [data-layout='default'] [role=radio]").GetAttribute("aria-checked")).IsEqualTo("true");
	}

	[Test]
	public async Task ChoosingAStyleSavesItAndThePortalWearsIt()
	{
		var handler = Seed();
		await OfferAsync("codex");
		var cut = Render<SettingsTheme>();
		cut.WaitForElement("[data-character='7']");

		await cut.Find("#layout-style [data-layout='codex'] [role=radio]").ClickAsync(new());

		await Assert.That(handler.Sent?.LayoutId).IsEqualTo("codex");
		var styles = Services.GetRequiredService<LayoutStyleService>();
		await Assert.That(styles.Current.Id).IsEqualTo("codex");
		cut.WaitForAssertion(() => cut.Find("#layout-style [data-layout='codex'] [role=radio]").GetAttribute("aria-checked").ShouldBe("true"));
	}
}

file static class Should
{
	public static void ShouldBe(this string? actual, string expected)
	{
		if (actual != expected) throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
	}
}
