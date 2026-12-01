using System.Text.RegularExpressions;
using Bunit;
using SharpMUSH.Client.Components.Kit;

namespace SharpMUSH.Tests.BUnit.Components.Kit;

/// <summary>
/// The aside card's compact header belongs to the aside alone (#3003). A card nested in its body, such as a schema
/// section in Play's sidebar, keeps a card's header padding and title, so every aside rule reaches its own header
/// through the child combinator, and the header is the section's child for it to reach.
/// </summary>
public class KitCardAsideTests : BunitContext
{
	private static string Css => File.ReadAllText(Path.Join(ClientSource.RazorRoot, "Components/Kit/KitCard.razor.css"));

	[Test]
	public async Task EveryAsideRule_ReachesOnlyItsOwnHeader()
	{
		var selectors = Regex.Matches(Css, @"(?<sel>[^{}]*\.kit-card--aside\b[^{}]*)\{")
			.SelectMany(m => m.Groups["sel"].Value.Split(','))
			.Select(s => Regex.Replace(Regex.Replace(s, @"/\*.*?\*/", "", RegexOptions.Singleline), @"\s+", " ").Trim())
			.Where(s => s.Contains(".kit-card--aside"))
			.ToList();

		await Assert.That(selectors).Contains(".kit-card--aside > .kit-card-head");
		await Assert.That(selectors.Where(s => Regex.IsMatch(s, @"\.kit-card--aside [^>]"))).IsEmpty()
			.Because("a descendant selector also reaches the cards nested in the aside's body");
	}

	[Test]
	public async Task PlaysFirstPanelRule_ReachesOnlyThePanelsOwnHeader()
	{
		var play = File.ReadAllText(Path.Join(ClientSource.RazorRoot, "Pages/Play.razor.css"));
		var rules = Regex.Matches(play, @"\.play-aside-panels[^{]*\.kit-card-head[^{]*\{").Select(m => Regex.Replace(m.Value, @"\s+", " ")).ToList();

		await Assert.That(rules).IsEquivalentTo([".play-aside-panels > ::deep .kit-card:first-child > .kit-card-head {"])
			.Because("a section card nested in a panel is also a first child, and the collapse toggle is beside the panel only");
	}

	[Test]
	public async Task TheHeader_IsTheAsidesChild_AndANestedCardsIsNot()
	{
		var cut = Render<KitCard>(p => p
			.Add(x => x.Aside, true)
			.Add(x => x.Title, "Today's Scenes")
			.AddChildContent<KitCard>(inner => inner.Add(x => x.Title, "Running now")));

		var heads = cut.FindAll(".kit-card--aside > .kit-card-head");
		await Assert.That(heads.Count).IsEqualTo(1);
		await Assert.That(heads[0].TextContent.Trim()).IsEqualTo("Today's Scenes");
	}
}
