using Bunit;
using Microsoft.AspNetCore.Components;
using MudBlazor.Services;
using SharpMUSH.Client.Components.Kit;

namespace SharpMUSH.Tests.BUnit.Components.Kit;

/// <summary>
/// The portal's picker, with plain words for items: sections with a jump button each, a search that leaves out the
/// sections it finds nothing in, the current item marked, and a pick reported.
/// </summary>
public class PickerTests : BunitContext
{
	public PickerTests()
	{
		Services.AddMudServices();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private static readonly IReadOnlyList<PickerSection<string>> Fruit =
	[
		new("red", "Red", ["apple", "cherry"], Mark: "🍎"),
		new("yellow", "Yellow", ["banana", "lemon"], Mark: "🍋", Note: "Picked ripe")
	];

	private IRenderedComponent<Picker<string>> Show(IReadOnlyList<PickerSection<string>> sections, Action<string>? picked = null)
		=> Render<Picker<string>>(p => p
			.Add(x => x.Sections, sections)
			.Add(x => x.Key, item => item)
			.Add(x => x.Matches, (item, query) => item.Contains(query, StringComparison.OrdinalIgnoreCase))
			.Add(x => x.TileContent, item => (RenderFragment)(b => b.AddContent(0, item)))
			.Add(x => x.Current, "lemon")
			.Add(x => x.OnPick, (string item) => picked?.Invoke(item))
			.Add(x => x.SearchLabel, "Search")
			.Add(x => x.SectionsLabel, "Sections")
			.Add(x => x.CurrentLabel, "Chosen")
			.Add(x => x.NoMatch, query => $"Nothing for {query}"));

	private static string[] Keys(IRenderedComponent<Picker<string>> cut)
		=> cut.FindAll(".picker-tile").Select(t => t.GetAttribute("data-key")!).ToArray();

	[Test]
	public async Task EachSectionHasAHeading_AndAButtonThatJumpsToIt()
	{
		var cut = Show(Fruit);

		await Assert.That(cut.FindAll(".picker-heading").Select(h => h.TextContent).ToArray()).IsEquivalentTo(new[] { "Red", "Yellow" });
		await Assert.That(cut.FindAll(".picker-rail-button").Select(b => b.GetAttribute("aria-label")).ToArray()).IsEquivalentTo(new[] { "Red", "Yellow" });
		await Assert.That(cut.Find(".picker-note").TextContent).IsEqualTo("Picked ripe");

		await cut.Find(".picker-rail-button[data-rail=yellow]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
		await Assert.That(JSInterop.Invocations.Any(i => i.Identifier == "SharpMUSH.Picker.show" && (string?)i.Arguments[1] == "yellow")).IsTrue();
	}

	[Test]
	public async Task OneSection_NeedsNoJumpButtons()
	{
		var cut = Show([Fruit[0]]);

		await Assert.That(cut.FindAll(".picker-rail")).IsEmpty();
		await Assert.That(Keys(cut)).IsEquivalentTo(new[] { "apple", "cherry" });
	}

	[Test]
	public async Task TheSearch_LeavesOutWhatItDoesNotFind_AndSaysWhenItFindsNothing()
	{
		var cut = Show(Fruit);
		var search = () => cut.FindComponent<MudBlazor.MudTextField<string>>().Instance;

		await cut.InvokeAsync(() => search().ValueChanged.InvokeAsync("an"));
		await Assert.That(Keys(cut)).IsEquivalentTo(new[] { "banana" });
		await Assert.That(cut.FindAll(".picker-section").Select(s => s.GetAttribute("data-section")).ToArray()).IsEquivalentTo(new[] { "yellow" });

		await cut.InvokeAsync(() => search().ValueChanged.InvokeAsync("kiwi"));
		await Assert.That(cut.Find(".picker-empty").TextContent).IsEqualTo("Nothing for kiwi");
	}

	[Test]
	public async Task TheCurrentItemIsMarked_AndClickingATilePicksIt()
	{
		string? picked = null;
		var cut = Show(Fruit, item => picked = item);

		var current = cut.Find(".picker-tile-current");
		await Assert.That(current.GetAttribute("data-key")).IsEqualTo("lemon");
		await Assert.That(current.QuerySelector(".picker-tile-choose")!.GetAttribute("aria-current")).IsEqualTo("true");
		await Assert.That(current.TextContent).Contains("Chosen");

		await cut.Find(".picker-tile[data-key=cherry] .picker-tile-choose").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
		await Assert.That(picked).IsEqualTo("cherry");
	}

	[Test]
	public async Task ThePickerAttachesItsKeys_AndStartsOnTheCurrentTile()
	{
		Show(Fruit);

		await Assert.That(JSInterop.Invocations.Select(i => i.Identifier).ToArray())
			.Contains("SharpMUSH.Picker.attach").And.Contains("SharpMUSH.Picker.start");
	}
}
