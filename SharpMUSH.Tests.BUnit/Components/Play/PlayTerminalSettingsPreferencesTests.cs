using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using MudBlazor;
using MudBlazor.Services;
using SharpMUSH.Client.Components.Play;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components.Play;

/// <summary>
/// Play's settings menu links a signed-in player to Game preferences, where echo, screen reader mode and the saved
/// log are set. A guest or a visitor cannot open that page, so the menu offers echo and screen reader mode itself.
/// </summary>
public class PlayTerminalSettingsPreferencesTests : BunitContext
{
	public PlayTerminalSettingsPreferencesTests()
	{
		Services.AddMudServices();
		Services.AddEchoLocalizer();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private sealed class Host : ComponentBase
	{
		[Parameter] public bool SignedIn { get; set; }

		protected override void BuildRenderTree(RenderTreeBuilder builder)
		{
			builder.OpenComponent<MudPopoverProvider>(0);
			builder.CloseComponent();
			builder.OpenComponent<PlayTerminalSettings>(1);
			builder.AddAttribute(2, nameof(PlayTerminalSettings.Menu), PlaySettingsMenu.Header);
			builder.AddAttribute(3, nameof(PlayTerminalSettings.Open), true);
			builder.AddAttribute(4, nameof(PlayTerminalSettings.SignedIn), SignedIn);
			builder.CloseComponent();
		}
	}

	[Test]
	public async Task SignedIn_TheMenuLinksToGamePreferences_InsteadOfOfferingTheMovedOptions()
	{
		var cut = Render<Host>(p => p.Add(h => h.SignedIn, true));

		await Assert.That(cut.Find("a.play-cfg-prefs").GetAttribute("href")).IsEqualTo("/settings/preferences/portal/play");
		await Assert.That(cut.FindAll("input[name=echo]")).IsEmpty();
		await Assert.That(cut.FindAll("input[name=screen-reader]")).IsEmpty();
		await Assert.That(cut.FindAll("input[name=keep-logs]")).IsEmpty();
		await Assert.That(cut.FindAll("input[name=input-examples]")).Count().IsEqualTo(1).Because("the menu offers it to everyone, as the issue asked");
	}

	[Test]
	public async Task SignedOut_TheMenuKeepsTheOptions_AndHasNoLink()
	{
		var cut = Render<Host>(p => p.Add(h => h.SignedIn, false));

		await Assert.That(cut.FindAll("a.play-cfg-prefs")).IsEmpty();
		await Assert.That(cut.FindAll("input[name=echo]")).Count().IsEqualTo(1);
		await Assert.That(cut.FindAll("input[name=screen-reader]")).Count().IsEqualTo(1);
		await Assert.That(cut.FindAll("input[name=keep-logs]")).IsEmpty().Because("a guest has no character whose log could be saved");
		await Assert.That(cut.Find("input[name=echo]").HasAttribute("checked")).IsFalse().Because("echo starts off");
	}
}
