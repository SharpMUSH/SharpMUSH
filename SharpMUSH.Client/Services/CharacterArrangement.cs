using static SharpMUSH.Client.Services.CharacterDirectoryService;

namespace SharpMUSH.Client.Services;

/// <summary>What the Characters page's address asks for: <c>?theme=camelot&amp;group=navy&amp;by=rank&amp;sort=name</c>.</summary>
/// <param name="By">The view shown as cards, or null for the characters themselves.</param>
/// <param name="Sort">The order chosen, or null for the usual one.</param>
/// <param name="Filters">The cards chosen, by view key.</param>
public record CharactersAddress(string Search, bool OnlyOnline, bool OnlyNew, string? By, string? Sort,
	IReadOnlyList<(string View, string Card)> Filters)
{
	public static CharactersAddress Parse(string query)
	{
		var address = new CharactersAddress(string.Empty, false, false, null, null, []);
		var filters = new List<(string, string)>();
		foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			var eq = pair.IndexOf('=');
			var key = Decode(eq < 0 ? pair : pair[..eq]);
			var value = eq < 0 ? string.Empty : Decode(pair[(eq + 1)..]);
			switch (key)
			{
				case "q": address = address with { Search = value }; break;
				case "online": address = address with { OnlyOnline = value == "1" }; break;
				case "new": address = address with { OnlyNew = value == "1" }; break;
				case "by": address = address with { By = value.Length == 0 ? null : value }; break;
				case "sort": address = address with { Sort = value.Length == 0 ? null : value }; break;
				default:
					if (!filters.Any(f => Same(f.Item1, key))) filters.Add((key, value));
					break;
			}
		}
		return address with { Filters = filters };
	}

	/// <summary>The page's address for this, with only what differs from the plain page.</summary>
	public string Href
	{
		get
		{
			var parts = Filters.Select(f => $"{Uri.EscapeDataString(f.View)}={Uri.EscapeDataString(f.Card)}").ToList();
			if (By is not null) parts.Add($"by={Uri.EscapeDataString(By)}");
			if (Sort is not null) parts.Add($"sort={Uri.EscapeDataString(Sort)}");
			if (OnlyOnline) parts.Add("online=1");
			if (OnlyNew) parts.Add("new=1");
			if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"q={Uri.EscapeDataString(Search.Trim())}");
			return parts.Count == 0 ? "/characters" : $"/characters?{string.Join('&', parts)}";
		}
	}

	/// <summary>The address of the characters on one card, among those already chosen.</summary>
	public CharactersAddress Choose(string view, string card) =>
		Without(view) with { By = null, Sort = null, Search = string.Empty, Filters = [.. Without(view).Filters, (view, card)] };

	public CharactersAddress Without(string view) =>
		this with { Filters = Filters.Where(f => !Same(f.View, view)).ToList() };

	private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

	private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
}

/// <summary>A card as the page draws it: the characters on it that the page is showing, and the cards inside it.</summary>
/// <param name="People">Null when the reader may not see who is on it.</param>
public record ShownCard(CharacterCard Card, IReadOnlyList<CharacterSummary>? People, IReadOnlyList<ShownCard> Inside);

/// <summary>One of a view's cards as a choice.</summary>
/// <param name="People">How many characters it would show, or null when the reader may not see who is on it.</param>
public record CardChoice(CharacterCard Card, int? People);

/// <summary>The cards offered as buttons.</summary>
/// <param name="Chosen">The key of the card chosen, or null.</param>
/// <param name="Total">How many cards there are to choose from, with those not among the buttons.</param>
public record CardChoices(IReadOnlyList<CardChoice> Shown, string? Chosen, int Total);

/// <summary>Characters or cards under one heading; an empty heading is not drawn.</summary>
public record Section<T>(string Heading, IReadOnlyList<T> Items);

/// <summary>Turns a view's cards and the character directory into what the Characters page draws.</summary>
public static class CharacterArrangement
{
	/// <summary>The order the package gave: cards under their headings, or characters under their notes.</summary>
	public const string AsListed = "listed";
	public const string ByName = "name";
	public const string BySize = "size";
	public const string ByNewest = "newest";
	public const string ByOnline = "online";

	public static CharacterCard? Find(IReadOnlyList<CharacterCard> cards, string key) =>
		cards.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

	/// <summary>The orders a view's cards can take, the usual one first: largest first, or the package's when it has headings.</summary>
	public static IReadOnlyList<string> CardOrders(IReadOnlyList<CharacterCard> cards) =>
		cards.Any(c => !string.IsNullOrWhiteSpace(c.Heading)) ? [AsListed, BySize, ByName] : [BySize, ByName];

	/// <summary>The orders characters can take, the usual one first. The notes of one chosen card, such as ranks, are an order.</summary>
	public static IReadOnlyList<string> CharacterOrders(CharacterCard? onlyCard) =>
		onlyCard?.Members?.Any(m => Note(m).Length > 0) == true
			? [AsListed, ByName, ByNewest, ByOnline]
			: [ByName, ByNewest, ByOnline];

	/// <summary>
	/// The cards to draw, under their headings when in the package's order. A card none of the
	/// <paramref name="showing"/> characters are on is left out, unless the reader may not see who is on it and
	/// the page is showing everyone (<paramref name="narrowed"/> is false).
	/// </summary>
	public static IReadOnlyList<Section<ShownCard>> Cards(IReadOnlyList<CharacterCard> cards,
		IReadOnlyList<CharacterSummary> showing, bool narrowed, string search, string order)
	{
		var people = showing.ToDictionary(c => c.Objid, StringComparer.Ordinal);
		var byParent = cards.Where(c => ParentOf(cards, c) is not null)
			.ToLookup(c => ParentOf(cards, c)!, StringComparer.OrdinalIgnoreCase);
		var shown = cards.Where(c => ParentOf(cards, c) is null)
			.Select(c => Show(c, false)).OfType<ShownCard>().ToList();

		IEnumerable<ShownCard> Sorted(IEnumerable<ShownCard> beside) => order switch
		{
			ByName => beside.OrderBy(NoValue).ThenBy(c => c.Card.Label, StringComparer.CurrentCultureIgnoreCase),
			BySize => beside.OrderBy(NoValue).ThenByDescending(c => c.People?.Count ?? 0)
				.ThenBy(c => c.Card.Label, StringComparer.CurrentCultureIgnoreCase),
			_ => beside.OrderBy(NoValue),
		};

		return order == AsListed
			? Sorted(shown).GroupBy(c => c.Card.Heading?.Trim() ?? string.Empty)
				.Select(g => new Section<ShownCard>(g.Key, g.ToList())).ToList()
			: shown.Count == 0 ? [] : [new Section<ShownCard>(string.Empty, Sorted(shown).ToList())];

		// A search finds a card by its title, with everyone on it, or by the characters on it.
		ShownCard? Show(CharacterCard card, bool parentFound)
		{
			var term = search.Trim();
			var found = term.Length == 0 || parentFound || card.Label.Contains(term, StringComparison.OrdinalIgnoreCase);
			var on = card.Members?.Select(m => people.GetValueOrDefault(Objid(m))).OfType<CharacterSummary>()
				.Distinct().Where(c => found || c.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
			var inside = Sorted(byParent[card.Key].Select(c => Show(c, found)).OfType<ShownCard>()).ToList();
			var empty = on is null ? narrowed || !found : on.Count == 0;
			return empty && inside.Count == 0 ? null : new ShownCard(card, on, inside);
		}

		static int NoValue(ShownCard card) => card.Card.Key.Length == 0 ? 1 : 0;
	}

	/// <summary>
	/// The largest <paramref name="most"/> cards to choose from, "(not set)" last. Counts are of the
	/// <paramref name="showing"/> characters, who meet every other choice made. The card chosen is always there; a
	/// card that would show nobody is not, nor one inside another card, which the view's cards show.
	/// </summary>
	public static CardChoices Choices(IReadOnlyList<CharacterCard> cards, IReadOnlyList<CharacterSummary> showing,
		bool narrowed, string? chosen, int most)
	{
		var people = showing.Select(c => c.Objid).ToHashSet(StringComparer.Ordinal);
		var picked = chosen is null ? null : Find(cards, chosen);
		var all = cards
			.Select(c => new CardChoice(c, c.Members is null ? null : MembersOf(c).Count(people.Contains)))
			.Where(c => c.Card == picked || (c.People is { } count ? count > 0 : !narrowed))
			.OrderBy(c => c.Card.Key.Length == 0)
			.ThenByDescending(c => c.People ?? 0)
			.ThenBy(c => c.Card.Label, StringComparer.CurrentCultureIgnoreCase)
			.ToList();
		var shown = all.Where(c => ParentOf(cards, c.Card) is null || c.Card == picked).ToList();
		if (shown.Count > most)
		{
			var first = shown.Take(most).ToList();
			if (picked is not null && first.All(c => c.Card != picked)) first[^1] = shown.First(c => c.Card == picked);
			shown = first;
		}
		return new CardChoices(shown, picked?.Key, all.Count);
	}

	/// <summary>The characters to draw, under their notes on <paramref name="onlyCard"/> when in its order.</summary>
	public static IReadOnlyList<Section<CharacterSummary>> Characters(IReadOnlyList<CharacterSummary> showing,
		CharacterCard? onlyCard, Func<CharacterSummary, bool> isOnline, string order)
	{
		if (showing.Count == 0) return [];
		if (order == AsListed && onlyCard?.Members is { } members)
		{
			var people = showing.ToDictionary(c => c.Objid, StringComparer.Ordinal);
			return members.Where(m => people.ContainsKey(Objid(m))).DistinctBy(Objid)
				.GroupBy(Note, m => people[Objid(m)])
				.Select(g => new Section<CharacterSummary>(g.Key, g.ToList())).ToList();
		}
		return
		[
			new Section<CharacterSummary>(string.Empty, (order switch
			{
				ByNewest => showing.OrderByDescending(c => c.Created),
				ByOnline => showing.OrderByDescending(isOnline),
				_ => showing.OrderBy(_ => 0),
			}).ToList())
		];
	}

	/// <summary>The objids of the characters on every one of <paramref name="chosen"/>.</summary>
	public static bool IsOnAll(CharacterSummary character, IEnumerable<IReadOnlySet<string>> chosen) =>
		chosen.All(on => on.Contains(character.Objid));

	public static IReadOnlySet<string> MembersOf(CharacterCard? card) =>
		(card?.Members ?? []).Select(Objid).ToHashSet(StringComparer.Ordinal);

	/// <summary>The card a card is drawn inside; null when there is none, or when following it leads back to the card.</summary>
	private static string? ParentOf(IReadOnlyList<CharacterCard> cards, CharacterCard card)
	{
		if (string.IsNullOrEmpty(card.Parent) || Find(cards, card.Parent) is not { } parent) return null;
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { card.Key };
		for (var above = parent; above is not null;
			above = string.IsNullOrEmpty(above.Parent) ? null : Find(cards, above.Parent))
		{
			if (!seen.Add(above.Key)) return null;
		}
		return parent.Key;
	}

	private static string Objid(IReadOnlyList<string?> member) => member is [{ } objid, ..] ? objid : string.Empty;

	private static string Note(IReadOnlyList<string?> member) => member is [_, { } note, ..] ? note.Trim() : string.Empty;
}
