using SharpMUSH.Client.Models;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Client.Services;

/// <summary>One sound the sound picker offers.</summary>
/// <param name="Choice">What choosing it keeps (<see cref="SoundChoice"/>).</param>
/// <param name="Name">The pack's name for it; null for one of the portal's own, which the portal names itself.</param>
/// <param name="Emoji">The emoji its tile shows.</param>
/// <param name="Tags">Words a search finds it by besides its name, lower case.</param>
/// <param name="Pack">The installed pack it comes from; null for one of the portal's own.</param>
public sealed record SoundEntry(string Choice, string? Name, string Emoji, IReadOnlyList<string> Tags, SoundPack? Pack);

/// <summary>
/// Every sound a player can choose, for the sound picker: the portal's own, then each installed sound pack's, and the
/// ones the player starred or chose last (<see cref="PlayPreferences.SoundFavorites"/>,
/// <see cref="PlayPreferences.SoundRecent"/>), kept on the account like the rest of Play's settings.
/// </summary>
public sealed class SoundShelf(PlaySettings settings, SoundPackCatalog packs)
{
	/// <summary>The emoji a pack sound that gives none shows.</summary>
	public const string PackEmoji = "🎵";

	/// <summary>The emoji and the search words of each of the portal's own sounds.</summary>
	private static readonly IReadOnlyDictionary<HighlightSound, (string Emoji, string[] Tags)> BuiltIns =
		new Dictionary<HighlightSound, (string, string[])>
		{
			[HighlightSound.None] = ("🔇", ["silent", "off", "mute", "quiet"]),
			[HighlightSound.Chime] = ("🎐", ["notes", "rising", "soft"]),
			[HighlightSound.Ping] = ("📍", ["high", "short", "beep"]),
			[HighlightSound.Knock] = ("🚪", ["tap", "door", "low"]),
			[HighlightSound.Bell] = ("🔔", ["ring", "bright"]),
			[HighlightSound.Pop] = ("🫧", ["bubble", "drop", "short"]),
			[HighlightSound.Rise] = ("🌅", ["up", "sweep", "rising"]),
			[HighlightSound.Chirp] = ("🐦", ["bird", "soft", "nature"]),
			[HighlightSound.Tweet] = ("🐤", ["bird", "soft", "nature"]),
			[HighlightSound.Warble] = ("🪶", ["bird", "trill", "soft", "nature"]),
		};

	/// <summary>The portal's own sounds, <c>None</c> first.</summary>
	public static IReadOnlyList<SoundEntry> BuiltInEntries { get; } = Enum.GetValues<HighlightSound>()
		.Select(sound => new SoundEntry(sound.ToString(), null, BuiltIns[sound].Emoji, BuiltIns[sound].Tags, null))
		.ToList();

	/// <summary>The installed packs' sounds, pack by pack, as <see cref="SoundPackCatalog"/> lists them.</summary>
	public IEnumerable<SoundEntry> PackEntries(SoundPack pack)
		=> pack.Sounds.Select(sound => new SoundEntry($"{pack.Id}/{sound.Id}", sound.Name,
			string.IsNullOrWhiteSpace(sound.Emoji) ? PackEmoji : sound.Emoji, sound.Tags ?? [], pack));

	/// <summary>The installed packs.</summary>
	public IReadOnlyList<SoundPack> Packs => packs.Packs;

	/// <summary>The sound <paramref name="choice"/> names, when the portal or an installed pack has it.</summary>
	public SoundEntry? Find(string? choice)
	{
		if (!SoundChoice.IsPack(choice))
			return BuiltInEntries.FirstOrDefault(entry => entry.Choice == SoundChoice.Normalize(choice, SoundChoice.None));
		var (packId, _) = SoundChoice.PackPart(choice)!.Value;
		return packs.Packs.FirstOrDefault(pack => pack.Id == packId) is { } found
			? PackEntries(found).FirstOrDefault(entry => entry.Choice == choice)
			: null;
	}

	/// <summary>The starred sounds, in the order they were starred; ones no longer installed are left out.</summary>
	public IReadOnlyList<SoundEntry> Favorites => Present(Stored(PlayPreferences.SoundFavorites));

	/// <summary>The sounds chosen last, newest first; ones no longer installed are left out.</summary>
	public IReadOnlyList<SoundEntry> Recent => Present(Stored(PlayPreferences.SoundRecent));

	/// <summary>Whether <paramref name="choice"/> is starred.</summary>
	public bool IsFavorite(string choice) => Stored(PlayPreferences.SoundFavorites).Contains(choice);

	/// <summary>Stars <paramref name="choice"/>, or takes its star off; answers false when the account did not save it.</summary>
	public Task<bool> ToggleFavoriteAsync(string choice)
	{
		var favorites = Stored(PlayPreferences.SoundFavorites);
		if (!favorites.Remove(choice)) favorites.Add(choice);
		return settings.SetAsync(PlayPreferences.SoundFavorites, favorites.TakeLast(PlayPreferences.SoundFavoritesMax).ToList());
	}

	/// <summary>Puts <paramref name="choice"/> first among the sounds chosen last.</summary>
	public Task<bool> NoteChosenAsync(string choice)
	{
		var recent = Stored(PlayPreferences.SoundRecent);
		recent.Remove(choice);
		recent.Insert(0, choice);
		return settings.SetAsync(PlayPreferences.SoundRecent, recent.Take(PlayPreferences.SoundRecentMax).ToList());
	}

	/// <summary>
	/// Whether <paramref name="entry"/> answers <paramref name="query"/>: every word of it starts a word of the sound's
	/// name (<paramref name="name"/>), its pack's name or one of its search words, without case.
	/// </summary>
	public static bool Matches(SoundEntry entry, string name, string? query)
	{
		var words = Words(query);
		if (words.Length == 0) return true;
		var haystack = Words(name).Concat(Words(entry.Pack?.Name)).Concat(entry.Tags.SelectMany(Words)).ToArray();
		return words.All(word => haystack.Any(candidate => candidate.StartsWith(word, StringComparison.OrdinalIgnoreCase)));
	}

	private static string[] Words(string? text)
		=> (text ?? "").Split([' ', '-', '_', ':', '/', '.', ','], StringSplitOptions.RemoveEmptyEntries);

	// The stored list, each entry a sound choice; the value can be edited as JSON elsewhere, so anything else is left out.
	private List<string> Stored(string key)
		=> (settings.Get<List<string?>?>(key, null) ?? [])
			.Select(choice => SoundChoice.Normalize(choice, ""))
			.Where(choice => choice.Length > 0)
			.Distinct(StringComparer.Ordinal)
			.ToList();

	private List<SoundEntry> Present(IEnumerable<string> choices)
		=> choices.Select(Find).OfType<SoundEntry>().ToList();
}
