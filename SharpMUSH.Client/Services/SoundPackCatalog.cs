using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services;

/// <summary>
/// The sound packs the game has installed (<c>api/sound-packs</c>), read once on first use and again on
/// <see cref="ReloadAsync"/>. A sound choice names a pack's sound as <c>pack/sound</c>
/// (<see cref="NotificationSoundSettings"/>); this turns one into the address its audio file is served at.
/// </summary>
public sealed class SoundPackCatalog(IHttpClientFactory http, ILogger<SoundPackCatalog> logger)
{
	private IReadOnlyList<SoundPack> _packs = [];
	private Task<bool>? _loaded;

	/// <summary>Every installed pack; empty until the first read answers.</summary>
	public IReadOnlyList<SoundPack> Packs => _packs;

	/// <summary>The packs changed.</summary>
	public event Action? Changed;

	/// <summary>
	/// Reads the packs, once; later calls wait on the same read. A read that fails is forgotten, so the next call reads
	/// again.
	/// </summary>
	public async Task LoadAsync()
	{
		var read = _loaded ??= ReloadAsync();
		if (!await read && ReferenceEquals(_loaded, read)) _loaded = null;
	}

	/// <summary>Reads the packs again. False when the server did not answer with them.</summary>
	public async Task<bool> ReloadAsync()
	{
		switch (await http.CreateClient("api").GetApiAsync<SoundPacksResponse>("api/sound-packs", "The server listed no sound packs."))
		{
			case SoundPacksResponse read:
				_packs = read.Packs;
				Changed?.Invoke();
				return true;
			case ApiFailure failure:
				logger.LogWarning("Could not read the game's sound packs: {Message}", failure.Message);
				return false;
			default:
				return false;
		}
	}

	/// <summary>The pack sound <paramref name="choice"/> names (<c>pack/sound</c>), or null when no installed pack has it.</summary>
	public PackSound? Find(string? choice)
		=> SoundChoice.PackPart(choice) is var (pack, sound)
			? _packs.FirstOrDefault(p => p.Id == pack)?.Sounds.FirstOrDefault(s => s.Id == sound)
			: null;

	/// <summary>
	/// What <c>js/terminal-alerts.js</c> plays for <paramref name="choice"/>: a built-in sound's name, a pack sound's
	/// address, or null for none. A pack sound the game no longer has plays <paramref name="fallback"/>.
	/// </summary>
	public string? Playable(string? choice, string? fallback = null)
		=> SoundChoice.IsPack(choice)
			? Find(choice)?.Address ?? Playable(fallback)
			: SoundChoice.BuiltIn(choice) is var builtIn && builtIn == Models.HighlightSound.None ? null : builtIn.ToString();
}

/// <summary>
/// A notification sound as the settings keep it: one of the portal's own sounds by name (<c>Chime</c>), or an installed
/// pack's sound as <c>pack/sound</c>, both ids lower-case letters, digits and hyphens.
/// </summary>
public static class SoundChoice
{
	public const string None = nameof(Models.HighlightSound.None);

	/// <summary><paramref name="choice"/> names a pack's sound.</summary>
	public static bool IsPack(string? choice) => PackPart(choice) is not null;

	/// <summary>The pack and sound ids <paramref name="choice"/> names, or null when it names no pack sound.</summary>
	public static (string Pack, string Sound)? PackPart(string? choice)
	{
		if (choice?.Split('/') is not [var pack, var sound] || !IsId(pack) || !IsId(sound)) return null;
		return (pack, sound);
	}

	/// <summary>The built-in sound <paramref name="choice"/> names, matched without case; None for anything else.</summary>
	public static Models.HighlightSound BuiltIn(string? choice)
		=> NotificationSounds.Sound(choice, Models.HighlightSound.None);

	/// <summary><paramref name="choice"/> as a choice the settings keep: a pack sound as given, a built-in sound by its own name, else <paramref name="fallback"/>.</summary>
	public static string Normalize(string? choice, string fallback)
		=> IsPack(choice) ? choice!
			: NotificationSounds.Sound(choice, (Models.HighlightSound)(-1)) is var sound && Enum.IsDefined(sound) ? sound.ToString()
			: fallback;

	private static bool IsId(string id)
		=> id.Length is > 0 and <= 40 && id[0] is >= 'a' and <= 'z' && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
