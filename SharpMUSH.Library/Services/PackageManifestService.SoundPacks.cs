using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>sound_packs:</c> block of a <c>kind: sound_pack</c> package (format 1.30).</summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>kind: sound_pack</c> and <c>sound_packs:</c>.</summary>
	public static PackageFormatVersion SoundPackFormat { get; } = new(1, 30);

	/// <summary>The most sound packs one package may ship.</summary>
	public const int MaxPackageSoundPacks = 10;

	/// <summary>The most sounds one pack may carry.</summary>
	public const int MaxPackSounds = 40;

	/// <summary>The longest name a sound may have.</summary>
	public const int MaxSoundNameLength = 40;

	/// <summary>The longest emoji a sound may show, in UTF-16 units: room for a joined sequence such as 🧑‍🚀.</summary>
	public const int MaxSoundEmojiLength = 16;

	/// <summary>The most search words one sound may give.</summary>
	public const int MaxSoundTags = 8;

	/// <summary>The longest search word.</summary>
	public const int MaxSoundTagLength = 24;

	private static readonly IReadOnlySet<string> KnownSoundPackKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"id", "name", "sounds"
	};

	private static readonly IReadOnlySet<string> KnownSoundKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"id", "name", "file", "emoji", "tags"
	};

	/// <summary>
	/// Reads <c>sound_packs:</c>: required for a sound pack package, forbidden otherwise. Each pack names its id and
	/// name and lists its sounds, each with an id, a name, an audio file in the package (read later,
	/// <see cref="PackageThemeFiles"/>), and optionally an emoji and search words for the sound picker.
	/// </summary>
	private static IReadOnlyList<PackageSoundPackSpec> ReadSoundPacks(
		Dictionary<string, object?> doc, PackageKind kind, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		var present = doc.TryGetValue("sound_packs", out var node) && node is not null;
		if (kind != PackageKind.SoundPack)
		{
			if (present)
			{
				issues.Add(PackageManifestIssue.Error("sound_packs", "'sound_packs' is only valid when 'kind: sound_pack'."));
			}

			return [];
		}

		if (format.Major == SoundPackFormat.Major && format.Minor < SoundPackFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Error("kind",
				$"'kind: sound_pack' needs format {SoundPackFormat} or later; set format: \"{SoundPackFormat}\"."));
		}

		foreach (var key in ThemeForbiddenKeys.Concat(["themes", "layout_styles", "preferences", "commands", "slots", "contributes"])
			.Where(doc.ContainsKey))
		{
			issues.Add(PackageManifestIssue.Error(key, $"A sound pack package ships sounds only. Remove '{key}'."));
		}

		if (!present)
		{
			issues.Add(PackageManifestIssue.Error("sound_packs", "A sound pack package requires a 'sound_packs' list."));
			return [];
		}

		if (node is not List<object> { Count: > 0 } list)
		{
			issues.Add(PackageManifestIssue.Error("sound_packs", "'sound_packs' must be a list of at least one sound pack."));
			return [];
		}

		if (list.Count > MaxPackageSoundPacks)
		{
			issues.Add(PackageManifestIssue.Error("sound_packs",
				$"A package ships at most {MaxPackageSoundPacks} sound packs; this one lists {list.Count}."));
			return [];
		}

		var packs = new List<PackageSoundPackSpec>();
		foreach (var (entry, path) in Entries(doc, "sound_packs", "sound_packs", KnownSoundPackKeys, issues))
		{
			if (ReadSoundPack(entry, path, issues) is not { } pack)
			{
				continue;
			}

			if (packs.Any(p => p.Id == pack.Id))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.id", $"Sound pack '{pack.Id}' is listed twice."));
				continue;
			}

			if (packs.Any(p => string.Equals(p.Name, pack.Name, StringComparison.OrdinalIgnoreCase)))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.name", $"Two sound packs are named '{pack.Name}'."));
				continue;
			}

			packs.Add(pack);
		}

		return packs;
	}

	private static PackageSoundPackSpec? ReadSoundPack(Dictionary<string, object?> entry, string path, List<PackageManifestIssue> issues)
	{
		var ok = true;
		var id = (entry.GetValueOrDefault("id") as string)?.Trim();
		if (!IsSoundId(id))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.id",
				$"'{id}' is not a sound pack id: lower-case letters, digits and hyphens, starting with a letter, at most {MaxThemeIdLength} long."));
			ok = false;
		}

		var name = Collapse(entry.GetValueOrDefault("name") as string);
		if (name.Length is 0 or > PortalThemeNameLimit)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.name", $"A sound pack's name is 1 to {PortalThemeNameLimit} characters."));
			ok = false;
		}

		if (entry.GetValueOrDefault("sounds") is not List<object> { Count: > 0 } list)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.sounds", "'sounds' must be a list of at least one sound."));
			return null;
		}

		if (list.Count > MaxPackSounds)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.sounds", $"A sound pack carries at most {MaxPackSounds} sounds; this one lists {list.Count}."));
			return null;
		}

		var sounds = new List<PackageSoundSpec>();
		foreach (var (raw, soundPath) in Entries(entry, "sounds", $"{path}.sounds", KnownSoundKeys, issues))
		{
			if (ReadSound(raw, soundPath, issues) is not { } sound)
			{
				ok = false;
				continue;
			}

			if (sounds.Any(s => s.Id == sound.Id))
			{
				issues.Add(PackageManifestIssue.Error($"{soundPath}.id", $"Sound '{sound.Id}' is listed twice in the pack."));
				ok = false;
				continue;
			}

			sounds.Add(sound);
		}

		return ok ? new PackageSoundPackSpec(id!, name, sounds) : null;
	}

	private static PackageSoundSpec? ReadSound(Dictionary<string, object?> entry, string path, List<PackageManifestIssue> issues)
	{
		var ok = true;
		var id = (entry.GetValueOrDefault("id") as string)?.Trim();
		if (!IsSoundId(id))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.id",
				$"'{id}' is not a sound id: lower-case letters, digits and hyphens, starting with a letter, at most {MaxThemeIdLength} long."));
			ok = false;
		}

		var name = Collapse(entry.GetValueOrDefault("name") as string);
		if (name.Length is 0 or > MaxSoundNameLength)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.name", $"A sound's name is 1 to {MaxSoundNameLength} characters."));
			ok = false;
		}

		var fileNode = entry.GetValueOrDefault("file");
		var file = PackageFilePath.Normalize(fileNode as string);
		if (file is null || PackageSoundTypes.For(file) is null || !PackageThemeFiles.SafePath().IsMatch(file))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.file",
				$"'{fileNode}' is not an audio file in the package: a relative path of {SafePathCharacters} ending in "
				+ $"{string.Join(", ", PackageSoundTypes.ByExtension.Keys.Select(e => "." + e))}."));
			ok = false;
		}

		var emoji = (entry.GetValueOrDefault("emoji") as string)?.Trim();
		if (emoji is not null && (emoji.Length is 0 or > MaxSoundEmojiLength || !EmojiCharacters(emoji)))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.emoji",
				$"'{emoji}' is not an emoji: one emoji, at most {MaxSoundEmojiLength} characters, no letters, digits or spaces "
				+ "(a digit only as a keycap, such as 1️⃣)."));
			ok = false;
		}

		var tags = new List<string>();
		foreach (var tag in ReadStringList(entry, "tags", issues).Select(tag => Collapse(tag).ToLowerInvariant()))
		{
			if (tag.Length is 0 or > MaxSoundTagLength)
			{
				issues.Add(PackageManifestIssue.Error($"{path}.tags", $"A search word is 1 to {MaxSoundTagLength} characters."));
				ok = false;
			}
			else if (!tags.Contains(tag))
			{
				tags.Add(tag);
			}
		}

		if (tags.Count > MaxSoundTags)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.tags", $"A sound gives at most {MaxSoundTags} search words."));
			ok = false;
		}

		return ok ? new PackageSoundSpec(id!, name, file!) { Emoji = emoji, Tags = tags } : null;
	}

	private static bool IsSoundId(string? id)
		=> !string.IsNullOrEmpty(id) && ThemeIdRegex().IsMatch(id) && id.Length <= MaxThemeIdLength;

	private static string Collapse(string? text)
		=> string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

	/// <summary>
	/// No letters, spaces or bare digits: a digit is allowed only as the start of a keycap emoji (1️⃣, a digit then
	/// U+20E3, with U+FE0F between them or not).
	/// </summary>
	private static bool EmojiCharacters(string emoji)
	{
		for (var i = 0; i < emoji.Length; i++)
		{
			var c = emoji[i];
			if (char.IsWhiteSpace(c) || char.IsAsciiLetter(c)) return false;
			if (char.IsAsciiDigit(c) && !IsKeycap(emoji, i + 1)) return false;
		}

		return true;

		static bool IsKeycap(string text, int at)
			=> at < text.Length && (text[at] == '\u20E3' || (text[at] == '\uFE0F' && at + 1 < text.Length && text[at + 1] == '\u20E3'));
	}
}
