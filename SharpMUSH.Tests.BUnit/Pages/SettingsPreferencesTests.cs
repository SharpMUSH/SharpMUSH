using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Pages;
using SharpMUSH.Client.Resources;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Pages;

/// <summary>
/// Game preferences lists the groups the game's packages declare, each a link to a page of its own that shows that
/// group alone.
/// </summary>
public class SettingsPreferencesTests : BunitContext
{
	/// <summary>Answers <c>api/preferences</c> with two groups.</summary>
	private sealed class Groups : HttpMessageHandler
	{
		private static PreferenceResponse Switch(string key, string label) =>
			new(key, "boolean", label, string.Empty, JsonSerializer.SerializeToElement(true),
				JsonSerializer.SerializeToElement(true), false, [], null, null, null);

		private static readonly PreferenceGroupResponse[] All =
		[
			new("portal.play", "portal", "account", "Play", "How Play looks.", null,
				[Switch("echo", "Echo what I send")], null),
			new("typing.indicator", "typing", "account", "Typing indicator", "Whether others see when you type.", null,
				[Switch("share", "Show others when I am typing"), Switch("show", "See when others are typing")], null)
		];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(request.RequestUri!.AbsolutePath == "/api/preferences"
				? new HttpResponseMessage(HttpStatusCode.OK)
				{
					Content = new StringContent(JsonSerializer.Serialize(All, JsonSerializerOptions.Web), Encoding.UTF8, "application/json")
				}
				: new HttpResponseMessage(HttpStatusCode.NotFound));
	}

	public SettingsPreferencesTests()
	{
		Services.AddMudServices();
		Services.AddSingleton<IStringLocalizer<SharedResource>, EchoLocalizer<SharedResource>>();
		Services.AddSingleton(Substitute.For<IAccountAuthState>());
		Services.AddHttpClient("api", client => client.BaseAddress = new Uri("https://game.example/"))
			.ConfigurePrimaryHttpMessageHandler(() => new Groups());
		Services.AddSingleton<PreferencesService>();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	[Test]
	public async Task TheListLinksEachGroupToItsOwnPage_AndShowsNoSettings()
	{
		var cut = Render<SettingsPreferences>();
		cut.WaitForElement(".settings-prefs-entry");

		await Assert.That(cut.FindAll("a.settings-prefs-entry").Select(a => a.GetAttribute("href")).ToList())
			.IsEquivalentTo(["/settings/preferences/portal/play", "/settings/preferences/typing/indicator"]);
		await Assert.That(cut.FindAll(".settings-prefs-item")).IsEmpty();
	}

	[Test]
	public async Task AGroupsPage_ShowsThatGroupAlone_WithAWayBack()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "typing").Add(x => x.Name, "indicator"));
		cut.WaitForElement(".settings-prefs-item");

		await Assert.That(cut.FindAll(".settings-prefs-item").Select(li => li.GetAttribute("data-key")).ToList())
			.IsEquivalentTo(["share", "show"]);
		await Assert.That(cut.Find(".kit-page-title").TextContent.Trim()).IsEqualTo("Typing indicator");
		await Assert.That(cut.Find("a.settings-prefs-back").GetAttribute("href")).IsEqualTo("/settings/preferences");
		await Assert.That(cut.FindAll(".settings-prefs-entry")).IsEmpty();
	}

	[Test]
	public async Task AGroupThereIsNot_SaysSo()
	{
		var cut = Render<SettingsPreferences>(p => p.Add(x => x.Package, "typing").Add(x => x.Name, "missing"));
		cut.WaitForAssertion(() => cut.Markup.Contains("PrefGroupMissing").ShouldBeTrue());

		await Assert.That(cut.FindAll(".settings-prefs-item")).IsEmpty();
	}
}

file static class AssertionShim
{
	public static void ShouldBeTrue(this bool value)
	{
		if (!value) throw new InvalidOperationException("Not yet.");
	}
}
