using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using SharpMUSH.Client.Components.Play;
using SharpMUSH.Client.Models;

namespace SharpMUSH.Tests.BUnit.Components.Play;

/// <summary>
/// README §5.6 Here (boards 01, 10): characters as portrait tiles, then objects as square thumbnails.
/// A character with a profile opens the sheet; anything else runs its <c>cmd</c>.
/// </summary>
public class HereCardTests : TrackingBunitContext
{
	public HereCardTests()
	{
		Services.AddLocalization();
		Services.AddMudServices();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private static RoomOccupant Player(string name, string dbref, string? image = null, string? status = "active", bool profile = true, bool you = false) =>
		new(dbref, name, $"look {dbref}", $"{dbref}:1", "player", null, image is null ? null : new ImageRef(image, name, null, null, null),
			status, 0, profile, you, []);

	private static readonly RoomOccupant Bundle = new("#1142", "Oilcloth bundle", "look #1142", "#1142:1", "thing", null,
		new ImageRef("/api/wiki-assets/o/bundle.jpg", null, null, null, null), null, null, false, false, []);

	private IRenderedComponent<HereCard> RenderHere(IReadOnlyList<RoomOccupant> occupants, Action<RoomOccupant>? onCharacter = null,
		Action<string>? onCommand = null) =>
		Render<HereCard>(p => p.Add(x => x.Occupants, occupants)
			.Add(x => x.OnCharacter, o => onCharacter?.Invoke(o))
			.Add(x => x.OnCommand, c => onCommand?.Invoke(c)));

	[Test]
	public async Task TheViewerComesFirst_ThenCharacters_ThenObjects()
	{
		var cut = RenderHere([Bundle, Player("Tomas Reyes", "#312", "/t.jpg"), Player("Ilsa Varn", "#313", you: true), Player("Wren Halloway", "#314", status: "away")]);
		await Assert.That(cut.Find(".kit-card-title").TextContent).IsEqualTo("Here · 4");
		var labels = cut.FindAll(".here-grid .kit-portrait-label, .here-grid .here-thing-label").Select(e => e.TextContent.Trim()).ToList();
		await Assert.That(labels).IsEquivalentTo(new[] { "Ilsa Varn", "Tomas Reyes", "Wren Halloway", "Oilcloth bundle" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>The viewer's own tile is ringed in the accent; "you" and their status are only in its accessible name.</summary>
	[Test]
	public async Task TheViewer_IsHighlighted_AndKeepsTheirStatus()
	{
		var cut = RenderHere([Player("Tomas Reyes", "#312"), Player("Ilsa Varn", "#313", status: "away", you: true)]);
		var tiles = cut.FindAll(".kit-portrait");
		await Assert.That(tiles[0].ClassList.Contains("kit-portrait--highlight")).IsTrue();
		await Assert.That(tiles[0].GetAttribute("aria-label")).IsEqualTo("Ilsa Varn · you · away");
		await Assert.That(tiles[0].QuerySelector(".kit-portrait-label--dim")!.TextContent.Trim()).IsEqualTo("Ilsa Varn");
		await Assert.That(tiles[1].ClassList.Contains("kit-portrait--highlight")).IsFalse();
		await Assert.That(cut.FindAll(".here-empty")).IsEmpty();
	}

	[Test]
	public async Task APortrait_ShowsThePicture_AndDimsTheNameWhenNotActive()
	{
		var cut = RenderHere([Player("Tomas Reyes", "#312", "/t.jpg"), Player("Wren Halloway", "#314", status: "idle 14m")]);
		var tiles = cut.FindAll(".kit-portrait");
		await Assert.That(tiles[0].QuerySelector("img")!.GetAttribute("src")).IsEqualTo("/t.jpg");
		await Assert.That(tiles[0].QuerySelector(".kit-portrait-label--dim")).IsNull();
		await Assert.That(tiles[1].QuerySelector(".kit-portrait-fallback")!.TextContent).IsEqualTo("WH");
		await Assert.That(tiles[1].QuerySelector(".kit-portrait-label--dim")!.TextContent.Trim()).IsEqualTo("Wren Halloway");
		await Assert.That(tiles[1].GetAttribute("aria-label")).IsEqualTo("Wren Halloway · idle 14m");
		await Assert.That(tiles[1].GetAttribute("title")).IsEqualTo("Wren Halloway · idle 14m");
		await Assert.That(tiles[0].HasAttribute("title")).IsFalse();
		await Assert.That(tiles[0].GetAttribute("aria-label")).IsEqualTo("Tomas Reyes");
	}

	[Test]
	public async Task AStatus_IsNotWrittenOut_AndABlankName_IsUntitled()
	{
		var cut = RenderHere([Player("The Foo", "#312", status: "away"), Player(" ", "#313")]);
		var tiles = cut.FindAll(".kit-portrait");
		await Assert.That(tiles[0].QuerySelector(".kit-portrait-name")!.TextContent).IsEqualTo("The Foo");
		await Assert.That(tiles[0].QuerySelector(".kit-portrait-status")).IsNull();
		await Assert.That(tiles[1].QuerySelector(".kit-portrait-name")!.TextContent).IsEqualTo("Untitled");
		await Assert.That(tiles[1].QuerySelector(".kit-portrait-status")).IsNull();
	}

	[Test]
	public async Task ACharacterWithAProfile_OpensTheSheet_OneWithout_RunsItsCommand()
	{
		RoomOccupant? opened = null;
		string? ran = null;
		var cut = RenderHere([Player("Tomas Reyes", "#312"), Player("Pell Marsh", "#320", profile: false)], o => opened = o, c => ran = c);
		await cut.FindAll(".kit-portrait")[0].ClickAsync();
		await Assert.That(opened?.Name).IsEqualTo("Tomas Reyes");
		await Assert.That(ran).IsNull();
		await cut.FindAll(".kit-portrait")[1].ClickAsync();
		await Assert.That(ran).IsEqualTo("look #320");
	}

	[Test]
	public async Task AnObject_IsASquareThumbnail_ThatRunsItsCommand()
	{
		string? ran = null;
		var cut = RenderHere([Bundle], onCommand: c => ran = c);
		var thing = cut.Find("button.here-thing");
		await Assert.That(thing.QuerySelector("img")!.GetAttribute("src")).IsEqualTo("/api/wiki-assets/o/bundle.jpg");
		await thing.ClickAsync();
		await Assert.That(ran).IsEqualTo("look #1142");
	}

	/// <summary>A short description is under the name, and whole in the tooltip and the accessible name.</summary>
	[Test]
	public async Task AShortDescription_IsUnderTheName_ForPeopleAndThings()
	{
		var cut = RenderHere([Player("Tomas Reyes", "#312") with { Short = "a sunburnt sailor" }, Player("Pell Marsh", "#320"), Bundle with { Short = "tied with string" }]);
		var tiles = cut.FindAll(".kit-portrait");
		await Assert.That(tiles[0].QuerySelector(".kit-portrait-note")!.TextContent).IsEqualTo("a sunburnt sailor");
		await Assert.That(tiles[0].GetAttribute("title")!).Contains("a sunburnt sailor");
		await Assert.That(tiles[0].GetAttribute("aria-label")!).StartsWith("Tomas Reyes").And.Contains("a sunburnt sailor");
		await Assert.That(tiles[1].QuerySelector(".kit-portrait-note")).IsNull();
		var thing = cut.Find("button.here-thing");
		await Assert.That(thing.QuerySelector(".here-thing-note")!.TextContent).IsEqualTo("tied with string");
		await Assert.That(thing.GetAttribute("aria-label")!).IsEqualTo($"{Bundle.Name} · tied with string");
	}

	[Test]
	public async Task AVersionOneRow_IsAPortraitThatRunsItsCommand()
	{
		string? ran = null;
		var v1 = new RoomOccupant("#5", "Bob", "look #5", null, null, null, null, null, null, false, false, []);
		var cut = RenderHere([v1], onCommand: c => ran = c);
		await cut.Find(".kit-portrait").ClickAsync();
		await Assert.That(ran).IsEqualTo("look #5");
		await Assert.That(cut.Find(".kit-portrait-fallback").TextContent).IsEqualTo("B");
	}

	[Test]
	public async Task AloneInTheRoom_ShowsTheViewer_AndSaysNobodyElseIsHere()
	{
		var cut = RenderHere([Player("Ilsa Varn", "#313", you: true)]);
		await Assert.That(cut.Find(".kit-card-title").TextContent).IsEqualTo("Here · 1");
		await Assert.That(cut.Find(".here-grid .kit-portrait-name").TextContent).IsEqualTo("Ilsa Varn");
		await Assert.That(cut.Find(".here-empty .kit-empty-text").TextContent).IsEqualTo("Nobody else is here.");
	}

	/// <summary>Alone in a room, the card offers WHO, which says where everyone else is.</summary>
	[Test]
	public async Task AloneInTheRoom_OffersWho()
	{
		string? ran = null;
		var cut = RenderHere([Player("Ilsa Varn", "#313", you: true)], onCommand: c => ran = c);
		await cut.Find(".here-empty .kit-empty-action button").ClickAsync();
		await Assert.That(ran).IsEqualTo("WHO");
	}

	[Test]
	public async Task NobodyHere_SaysSo()
	{
		var cut = RenderHere([]);
		await Assert.That(cut.Find(".kit-card-title").TextContent).IsEqualTo("Here · 0");
		await Assert.That(cut.Find(".here-empty").TextContent).Contains("Connect to see who");
	}

	[Test]
	public async Task ARightClickOnACharacter_OffersLook_PeekProfile_GoToCharacter_AndPage()
	{
		RoomOccupant? opened = null;
		RoomOccupant? paged = null;
		string? ran = null;
		var tomas = Player("Tomas Reyes", "#312") with { Actions = [new OccupantAction("Page", "page #312=")] };
		var cut = Render<HereCard>(p => p.Add(x => x.Occupants, [tomas])
			.Add(x => x.OnCharacter, o => opened = o)
			.Add(x => x.OnCommand, c => ran = c)
			.Add(x => x.OnPage, o => paged = o));

		await Assert.That(cut.Find(".kit-context").HasAttribute("data-context-menu")).IsTrue();
		await cut.Find(".kit-rowmenu-hidden").ClickAsync();
		var items = cut.FindAll(".kit-rowmenu-item");
		await Assert.That(items.Select(i => i.TextContent.Trim()).ToList())
			.IsEquivalentTo(["Look", "Peek profile", "Go to character", "Page"]);

		await cut.FindAll(".kit-rowmenu-item")[0].ClickAsync();
		await Assert.That(ran).IsEqualTo("look #312");
		await cut.Find(".kit-rowmenu-hidden").ClickAsync();
		await cut.FindAll(".kit-rowmenu-item")[1].ClickAsync();
		await Assert.That(opened?.Name).IsEqualTo("Tomas Reyes");
		await cut.Find(".kit-rowmenu-hidden").ClickAsync();
		await cut.FindAll(".kit-rowmenu-item")[3].ClickAsync();
		await Assert.That(paged?.Name).IsEqualTo("Tomas Reyes");
		await cut.Find(".kit-rowmenu-hidden").ClickAsync();
		await cut.FindAll(".kit-rowmenu-item")[2].ClickAsync();
		await Assert.That(Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri).EndsWith("/character/Tomas%20Reyes");
	}

	[Test]
	public async Task TheViewersOwnTile_OffersNoPage_AndAnObjectHasNoMenu()
	{
		var me = Player("Ash", "#5", you: true) with { Actions = [new OccupantAction("Page", "page #5=")] };
		var cut = Render<HereCard>(p => p.Add(x => x.Occupants, [me, Bundle])
			.Add(x => x.OnCharacter, _ => { })
			.Add(x => x.OnPage, _ => { }));

		await Assert.That(cut.FindAll(".kit-context").Count).IsEqualTo(1);
		await cut.Find(".kit-rowmenu-hidden").ClickAsync();
		await Assert.That(cut.FindAll(".kit-rowmenu-item").Select(i => i.TextContent.Trim()).ToList())
			.IsEquivalentTo(["Look", "Peek profile", "Go to character"]);
	}
}
