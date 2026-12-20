using System.Text.RegularExpressions;

namespace SharpMUSH.Tests.BUnit.Layout;

/// <summary>
/// README §3's frame, as MainLayout and shell.css compose it: the rail on a desktop and the drawer
/// on touch chrome; the page-sidebar slot; no desktop top bar (Q1) but a slim header on touch chrome;
/// the global TopBar zone as a strip only when it has placements.
/// </summary>
public class ShellFrameTests
{
	private static string Layout() => File.ReadAllText(Path.Join(ClientSource.RazorRoot, "Layout", "MainLayout.razor"));

	private static string Shell() => File.ReadAllText(Path.Join(ClientSource.CssRoot, "shell.css"));

	/// <summary>
	/// The child chain from the shell to Play's root, for both of PlayRoute's shapes: <c>.play-route</c> is the page's
	/// root on /play, and the character theme area around it on /client.
	/// </summary>
	private static string PlayChain(string play) =>
		$".phosphor-shell:has(> .phosphor-content-col > .phosphor-main > .phosphor-page > .play-route > .kit-section-body > {play},\n\t" +
		$"> .phosphor-content-col > .phosphor-main > .phosphor-page > .character-theme-area > .play-route:not([hidden]) > .kit-section-body > {play})";

	/// <summary>The body of the first <c>@media</c> block whose condition starts with <paramref name="condition"/>.</summary>
	private static string MediaBlock(string css, string condition)
	{
		var start = css.IndexOf("\n@media " + condition, StringComparison.Ordinal);
		if (start < 0) return string.Empty;
		var open = css.IndexOf('{', start);
		var depth = 0;
		for (var i = open; i < css.Length; i++)
		{
			if (css[i] == '{') depth++;
			else if (css[i] == '}' && --depth == 0) return css[open..i];
		}
		return string.Empty;
	}

	[Test]
	public async Task TheLayout_HostsTheRail_TheDrawer_AndThePageSidebarSlot()
	{
		var layout = Layout();
		await Assert.That(layout).Contains("<NavRail ");
		await Assert.That(layout).Contains("<NavMenu ");
		await Assert.That(layout).Contains("<SectionOutlet SectionName=\"@PageSidebarSlot.Name\" />");
		await Assert.That(layout).DoesNotContain("PageTitle()").Because("Q1: the page sidebar and banner name the page");
		await Assert.That(layout).Contains("phosphor-topzone").Because("Q1: the global TopBar zone is a strip above main");
	}

	[Test]
	public async Task TheTopBarZone_RendersOnlyWhenItHasPlacements()
	{
		var layout = Layout();
		var zone = Regex.Match(layout, @"@if \((?<cond>[^\n]*WidgetZone\.TopBar[^\n]*)\)\s*\{\s*<div class=""phosphor-topzone"">");
		await Assert.That(zone.Success).IsTrue();
		await Assert.That(zone.Groups["cond"].Value).Contains("Count > 0");
	}

	[Test]
	public async Task TouchChrome_HidesTheRail()
	{
		var touch = MediaBlock(Shell(), "(max-width: 760px), (pointer: coarse)");
		await Assert.That(Regex.IsMatch(touch, @"\.phosphor-rail\s*\{[^}]*display:\s*none")).IsTrue();
	}

	[Test]
	public async Task TheSectionButton_ShowsOnlyWhereThereIsASectionSidebar()
		=> await Assert.That(Shell()).Contains(".phosphor-shell:not(:has(.kit-pagebar)) .phosphor-pagebar-btn");

	[Test]
	public async Task ThePhoneHeader_KeepsTheLanguage()
	{
		// The rail's language picker is desktop chrome; on a phone the header's is the only one.
		var shell = Shell();
		await Assert.That(Regex.IsMatch(shell, @"\.phosphor-lang[^{]*\{[^}]*display:\s*none")).IsFalse();
		await Assert.That(Layout()).Contains("<span class=\"phosphor-lang\"><LanguagePicker />");
	}

	[Test]
	public async Task TheDrawerAndHeader_AreTouchChromeOnly_WhateverThePointer()
	{
		// A wide window with no pointer at all (keyboard-only, some kiosks) matches neither "fine" nor
		// "coarse"; it must still get one navigation, the rail, not the rail plus an in-flow drawer.
		var shell = Shell();
		await Assert.That(Regex.IsMatch(shell, @"(?m)^\.phosphor-sidebar\s*\{[^}]*display:\s*none")).IsTrue();
		await Assert.That(Regex.IsMatch(shell, @"(?m)^\.phosphor-topbar\s*\{[^}]*display:\s*none")).IsTrue();
		var touch = MediaBlock(shell, "(max-width: 760px), (pointer: coarse)");
		await Assert.That(Regex.IsMatch(touch, @"\.phosphor-sidebar\s*\{[^}]*display:\s*flex")).IsTrue();
		await Assert.That(Regex.IsMatch(touch, @"\.phosphor-topbar\s*\{[^}]*display:\s*flex")).IsTrue();
	}

	[Test]
	public async Task TheTouchSectionPanel_HasNoCollapseToggle()
	{
		var touch = MediaBlock(Shell(), "(max-width: 760px), (pointer: coarse)");
		await Assert.That(Regex.IsMatch(touch, @"\.kit-pagebar-toggle\s*\{[^}]*display:\s*none")).IsTrue();
	}

	[Test]
	public async Task PlayFocusMode_TakesTheShellChromeAway_TheTouchHeaderIncluded()
	{
		var rule = Regex.Match(Shell(), Regex.Escape(PlayChain(".play--focus")) + @"\s*:is\((?<parts>[^)]*)\)\s*\{[^}]*display:\s*none");
		await Assert.That(rule.Success).IsTrue();
		foreach (var part in new[] { ".phosphor-rail", ".phosphor-topbar", ".phosphor-topzone", ".phosphor-footer", ".phosphor-widget-aside" })
			await Assert.That(rule.Groups["parts"].Value).Contains(part);
	}

	[Test]
	public async Task OnAShortLandscapeTouchScreen_TheHeaderIsARailDownTheLeft()
	{
		// A sideways phone has width to spare and no height: the touch header's buttons stack down the left
		// edge and the content column steps over by the rail's width, so the page keeps the full height.
		var shell = Shell();
		var block = MediaBlock(shell, "(max-width: 760px) and (orientation: landscape) and (max-height: 32rem)");
		await Assert.That(block).IsNotEmpty();
		await Assert.That(Regex.IsMatch(block, @"\.phosphor-topbar\s*\{[^}]*position:\s*fixed[^}]*flex-direction:\s*column")).IsTrue();
		await Assert.That(Regex.IsMatch(block, @"\.phosphor-content-col\s*\{[^}]*padding-left:\s*calc\(var\(--touch-rail-w\)")).IsTrue();
		await Assert.That(shell).Contains("(max-width: 760px) and (orientation: landscape) and (max-height: 32rem),\n\t(pointer: coarse) and (orientation: landscape) and (max-height: 32rem) {")
			.Because("the same condition as touch chrome, ANDed with the shape");
	}

	[Test]
	public async Task PlaysCard_MergesTheTouchHeaderAway_AndTheDrawerTakesItsButtons()
	{
		// One bar on Play: while the card is mounted the shell's touch header (and its landscape rail) is hidden;
		// the drawer's tools row, hidden elsewhere, carries the header's other buttons. The roster and
		// no-character states have no .play and keep the header.
		var play = PlayChain(".play");
		var shell = Shell();
		await Assert.That(Regex.IsMatch(shell, Regex.Escape(play + " .phosphor-topbar") + @"\s*\{[^}]*display:\s*none")).IsTrue();
		await Assert.That(Regex.IsMatch(shell, Regex.Escape(play + " .phosphor-drawer-tools") + @"\s*\{[^}]*display:\s*flex")).IsTrue();
		await Assert.That(Regex.IsMatch(shell, @"(?m)^\.phosphor-drawer-tools\s*\{[^}]*display:\s*none")).IsTrue();
		var rail = MediaBlock(shell, "(max-width: 760px) and (orientation: landscape) and (max-height: 32rem)");
		await Assert.That(Regex.IsMatch(rail, Regex.Escape(play + " .phosphor-content-col") + @"\s*\{[^}]*padding-left:\s*0")).IsTrue();
		await Assert.That(Layout()).Contains("<CascadingValue Value=\"_shellNavigation\" IsFixed=\"true\">");
	}

	[Test]
	public async Task ClientsPlayArea_RunsTheFullHeight_WithoutThePagesLetterbox()
	{
		// /client holds the page on one theme and puts Play in the character's own (CharacterThemeArea, the page's
		// root there). The letterbox is the page's frame: the shell drops it, so a page theme with one (Directive's
		// haze) neither frames the play area nor takes its height.
		const string client = ".phosphor-shell:has(> .phosphor-content-col > .phosphor-main > .phosphor-page > .character-theme-area)";
		var shell = Shell();
		await Assert.That(Regex.IsMatch(shell, Regex.Escape(client) + @"\s*\{[^}]*--letterbox-h:\s*0px;[^}]*--letterbox-bg:\s*none")).IsTrue();
		var route = File.ReadAllText(Path.Join(ClientSource.RazorRoot, "Pages", "PlayRoute.razor"));
		await Assert.That(Regex.IsMatch(route, @"(?m)^\s*<SharpMUSH\.Client\.Components\.Theme\.CharacterThemeArea\b")).IsTrue()
			.Because("the area is the page's root element, which the shell's child chain names");
	}

	[Test]
	public async Task ClientsPlayArea_UnderTouchChrome_TakesThePagesTextureAndAtmosphereAway()
	{
		// Under touch chrome the character theme area fills the window, so the page's own texture and atmosphere
		// (ThemeTexture, children of the shell) are covered; animating them unseen under the area's made a phone flicker.
		const string client = ".phosphor-shell:has(> .phosphor-content-col > .phosphor-main > .phosphor-page > .character-theme-area > .play-route:not([hidden]) > .kit-section-body > .play)";
		var touch = MediaBlock(Shell(), "(max-width: 760px), (pointer: coarse) {\n\t.phosphor-shell:has");
		await Assert.That(Regex.IsMatch(touch, Regex.Escape(client) + @"\s*>\s*:is\(\.theme-texture, \.theme-atmosphere\)\s*\{[^}]*display:\s*none")).IsTrue();
		await Assert.That(Layout()).Contains("<ThemeTexture />");
	}

	[Test]
	public async Task PlaysShellChain_NamesTheRootsPlayRouteRenders()
	{
		// The shell's Play rules match a child chain, so it has to name the elements PlayRoute actually puts between
		// the page and SectionShell: .play-route around Play, and on /client the character theme area around a
		// .play-route for each character, hidden but for the one in front.
		var route = File.ReadAllText(Path.Join(ClientSource.RazorRoot, "Pages", "PlayRoute.razor"));
		await Assert.That(Regex.IsMatch(route, @"<div class=""play-route\b[^>]*>\s*<Play\b")).IsTrue();
		await Assert.That(Regex.IsMatch(route,
			@"<SharpMUSH\.Client\.Components\.Theme\.CharacterThemeArea\b[^>]*>\s*@foreach[^\n]*\n(?:[^<]*\n)*\s*<div @key=""session"" class=""play-route\b[^>]*hidden=[^>]*>\s*<Play\b")).IsTrue();
		var area = File.ReadAllText(Path.Join(ClientSource.RazorRoot, "Components", "Theme", "CharacterThemeArea.razor"));
		await Assert.That(area).Contains("<div class=\"character-theme-area ");
		var play = File.ReadAllText(Path.Join(ClientSource.RazorRoot, "Pages", "Play.razor"));
		await Assert.That(Regex.IsMatch(play, @"<SectionShell\b[^>]*>\s*<div class=""play\b")).IsTrue();
	}
}
