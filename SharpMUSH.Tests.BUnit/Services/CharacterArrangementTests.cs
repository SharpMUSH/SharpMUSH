using SharpMUSH.Client.Services;
using static SharpMUSH.Client.Services.CharacterDirectoryService;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>How the Characters page reads its address, and what it draws from a view's cards.</summary>
public class CharacterArrangementTests
{
	private static readonly CharacterSummary Ann = new("Ann", "#1:1", 300);
	private static readonly CharacterSummary Bea = new("Bea", "#2:2", 100);
	private static readonly CharacterSummary Cal = new("Cal", "#3:3", 200);
	private static readonly CharacterSummary[] Everyone = [Ann, Bea, Cal];

	private static CharacterCard Card(string key, string? heading, string? parent, params (CharacterSummary Who, string Note)[] members) =>
		new(key, key.ToUpperInvariant(), members.Select(m => (IReadOnlyList<string?>)[m.Who.Objid, m.Note]).ToList(), heading, parent);

	private static string Drawn(IReadOnlyList<Section<ShownCard>> sections) => string.Join(" | ", sections.Select(s =>
		$"{s.Heading}: {string.Join(", ", s.Items.Select(Drawn))}"));

	private static string Drawn(ShownCard card) =>
		$"{card.Card.Label}={(card.People is null ? "private" : string.Join("+", card.People.Select(p => p.Name)))}"
		+ (card.Inside.Count == 0 ? "" : $"[{string.Join(", ", card.Inside.Select(Drawn))}]");

	[Test]
	[Arguments("", "/characters")]
	[Arguments("?theme=baker%20street&group=navy", "/characters?theme=baker%20street&group=navy")]
	[Arguments("?q=an&by=theme&sort=name&online=1&new=1", "/characters?by=theme&sort=name&online=1&new=1&q=an")]
	[Arguments("?theme=", "/characters?theme=")]
	[Arguments("?theme=oz&Theme=camelot", "/characters?theme=oz")]
	public async Task AnAddressReadsBackAsItself(string query, string href)
	{
		await Assert.That(CharactersAddress.Parse(query).Href).IsEqualTo(href);
	}

	[Test]
	public async Task ChoosingACardKeepsTheOthersAndReplacesOneOfTheSameView()
	{
		var address = CharactersAddress.Parse("?theme=oz&group=navy&by=theme&sort=size&q=ann");
		await Assert.That(address.Choose("theme", "a&b").Href).IsEqualTo("/characters?group=navy&theme=a%26b");
		await Assert.That(address.Without("GROUP").Filters.Select(f => f.View)).IsEquivalentTo(["theme"]);
	}

	[Test]
	public async Task CardsWithoutHeadingsAreLargestFirstWithNoValueLast()
	{
		CharacterCard[] cards = [Card("", null, null, (Ann, ""), (Bea, "")), Card("oz", null, null, (Cal, "")), Card("camelot", null, null, (Ann, ""), (Cal, ""))];
		await Assert.That(CharacterArrangement.CardOrders(cards)[0]).IsEqualTo(CharacterArrangement.BySize);
		await Assert.That(Drawn(CharacterArrangement.Cards(cards, Everyone, false, "", CharacterArrangement.BySize)))
			.IsEqualTo(": CAMELOT=Ann+Cal, OZ=Cal, =Ann+Bea");
	}

	[Test]
	public async Task HeadingsAndCardsKeepThePackagesOrderWithOneCardInsideAnother()
	{
		CharacterCard[] cards =
		[
			Card("watch", "Orders", null, (Ann, "Captain")),
			Card("patrol", "Orders", "watch", (Bea, "")),
			Card("house", "Houses", null) with { Members = null },
			Card("lost", "Orders", "nowhere", (Cal, "")),
		];
		await Assert.That(CharacterArrangement.CardOrders(cards)[0]).IsEqualTo(CharacterArrangement.AsListed);
		await Assert.That(Drawn(CharacterArrangement.Cards(cards, Everyone, false, "", CharacterArrangement.AsListed)))
			.IsEqualTo("Orders: WATCH=Ann[PATROL=Bea], LOST=Cal | Houses: HOUSE=private");
	}

	[Test]
	public async Task NarrowedCardsLeaveOutTheEmptyAndThePrivate()
	{
		CharacterCard[] cards = [Card("a", null, null, (Ann, "")), Card("b", null, null, (Bea, "")), Card("c", null, null) with { Members = null }];
		await Assert.That(Drawn(CharacterArrangement.Cards(cards, [Ann], true, "", CharacterArrangement.ByName))).IsEqualTo(": A=Ann");
	}

	[Test]
	public async Task CardsInsideACardTakeTheOrderAndEachCharacterCountsOnce()
	{
		CharacterCard[] cards = [Card("top", null, null, (Ann, "Captain"), (Ann, "Crew")), Card("zeta", null, "top", (Bea, "")),
			Card("alpha", null, "top", (Cal, "")), Card("empty", null, null)];
		await Assert.That(Drawn(CharacterArrangement.Cards(cards, Everyone, false, "", CharacterArrangement.ByName)))
			.IsEqualTo(": TOP=Ann[ALPHA=Cal, ZETA=Bea]");
	}

	[Test]
	public async Task ASearchFindsACardByItsTitleOrItsCharacters()
	{
		CharacterCard[] cards = [Card("bea-fans", null, null, (Ann, ""), (Cal, "")), Card("oz", null, null, (Bea, ""), (Cal, "")), Card("other", null, null, (Cal, ""))];
		await Assert.That(Drawn(CharacterArrangement.Cards(cards, Everyone, false, "bea", CharacterArrangement.ByName)))
			.IsEqualTo(": BEA-FANS=Ann+Cal, OZ=Bea");
	}

	[Test]
	[Arguments(null, "b 2, a 1, 5")]
	[Arguments("inner", "b 2, inner 1, 5")]
	[Arguments("none", "b 2, none 0, 6")]
	[Arguments("gone", "b 2, a 1, 5")]
	public async Task TheLargestCardsAreChoicesAndTheOneChosenIsAlwaysThere(string? chosen, string expected)
	{
		CharacterCard[] cards = [Card("", null, null, (Ann, ""), (Bea, ""), (Cal, "")), Card("a", null, null, (Ann, "")),
			Card("b", null, null, (Ann, ""), (Cal, "")), Card("inner", null, "b", (Cal, "")), Card("none", null, null),
			Card("private", null, null) with { Members = null }];
		var choices = CharacterArrangement.Choices(cards, Everyone, false, chosen, 2);
		await Assert.That(string.Join(", ", choices.Shown.Select(c => $"{c.Card.Key} {c.People}")) + $", {choices.Total}").IsEqualTo(expected);
		await Assert.That(choices.Chosen).IsEqualTo(chosen == "gone" ? null : chosen);
	}

	[Test]
	public async Task CardsInsideEachOtherInACircleAreDrawnOnce()
	{
		CharacterCard[] cards = [Card("a", null, "b", (Ann, "")), Card("b", null, "a", (Bea, "")), Card("self", null, "self", (Cal, ""))];
		await Assert.That(Drawn(CharacterArrangement.Cards(cards, Everyone, false, "", CharacterArrangement.ByName)))
			.IsEqualTo(": A=Ann, B=Bea, SELF=Cal");
	}

	[Test]
	public async Task CharactersStandUnderTheirNotesInThePackagesOrder()
	{
		var card = Card("navy", null, null, (Cal, "Captain"), (Ann, "Crew"), (Bea, "Captain"));
		await Assert.That(CharacterArrangement.CharacterOrders(card)[0]).IsEqualTo(CharacterArrangement.AsListed);
		var sections = CharacterArrangement.Characters([Ann, Cal], card, _ => false, CharacterArrangement.AsListed);
		await Assert.That(string.Join(" | ", sections.Select(s => $"{s.Heading}: {string.Join("+", s.Items.Select(c => c.Name))}")))
			.IsEqualTo("Captain: Cal | Crew: Ann");
	}

	[Test]
	[Arguments(CharacterArrangement.ByName, "Ann+Bea+Cal")]
	[Arguments(CharacterArrangement.ByNewest, "Ann+Cal+Bea")]
	[Arguments(CharacterArrangement.ByOnline, "Cal+Ann+Bea")]
	public async Task CharactersSort(string order, string expected)
	{
		var sections = CharacterArrangement.Characters(Everyone, null, c => c == Cal, order);
		await Assert.That(string.Join("+", sections.Single().Items.Select(c => c.Name))).IsEqualTo(expected);
	}
}
