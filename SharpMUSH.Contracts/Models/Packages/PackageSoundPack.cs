namespace SharpMUSH.Library.Models.Packages;

/// <summary>
/// One sound pack a <see cref="PackageKind.SoundPack"/> package ships (<c>sound_packs:</c>, format 1.30): named sounds a
/// player can choose for Play's notification sounds and alert rules. It installs beside the sounds the portal makes
/// itself, and only the package changes it.
/// </summary>
/// <param name="Id">The pack's id, a lower-case slug: the first half of what a player's choice names (<c>pack/sound</c>).</param>
/// <param name="Name">The heading of the pack's section in the sound picker.</param>
/// <param name="Sounds">Its sounds, in the order the sound picker shows them.</param>
public sealed record PackageSoundPackSpec(string Id, string Name, IReadOnlyList<PackageSoundSpec> Sounds)
{
	/// <summary>Whether every sound has been read from the package.</summary>
	public bool Loaded => Sounds.All(sound => sound.Content is not null);
}

/// <summary>One sound in a packaged sound pack.</summary>
/// <param name="Id">Its id within the pack, a lower-case slug: the second half of what a player's choice names.</param>
/// <param name="Name">The name its tile in the sound picker shows.</param>
/// <param name="File">Its audio file's path in the package.</param>
public sealed record PackageSoundSpec(string Id, string Name, string File)
{
	/// <summary>The emoji its tile shows (<c>emoji:</c>); null for the picker's own mark.</summary>
	public string? Emoji { get; init; }

	/// <summary>Words a search finds it by besides its name (<c>tags:</c>), lower case.</summary>
	public IReadOnlyList<string> Tags { get; init; } = [];

	/// <summary>The file's bytes, read before the package is planned; null until then.</summary>
	public byte[]? Content { get; init; }

	/// <summary>The type it is served as, from its extension.</summary>
	public string ContentType => PackageSoundTypes.For(File) ?? "application/octet-stream";
}

/// <summary>The audio files a sound pack may carry, by file extension: the ones every current browser plays.</summary>
public static class PackageSoundTypes
{
	/// <summary>Each allowed extension, lower case and without its dot, and the type it is served as.</summary>
	public static readonly IReadOnlyDictionary<string, string> ByExtension = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["mp3"] = "audio/mpeg",
		["ogg"] = "audio/ogg",
		["oga"] = "audio/ogg",
		["opus"] = "audio/ogg",
		["wav"] = "audio/wav",
		["m4a"] = "audio/mp4",
		["webm"] = "audio/webm",
		["flac"] = "audio/flac",
	};

	/// <summary>The type <paramref name="file"/> is served as, or null when its extension is not allowed.</summary>
	public static string? For(string file)
	{
		var dot = file.LastIndexOf('.');
		return dot < 0 ? null : ByExtension.GetValueOrDefault(file[(dot + 1)..].ToLowerInvariant());
	}
}

/// <summary>One packaged sound pack's line in a plan.</summary>
/// <param name="Id">The pack's id.</param>
/// <param name="Name">Its name: the new version's, or the installed one's for a removal.</param>
/// <param name="Action">What the apply does with it.</param>
/// <param name="Sounds">How many sounds the new version carries; 0 for a removal.</param>
/// <param name="Detail">Why it is blocked, or what a removal means for players.</param>
public sealed record PackageSoundPackChange(string Id, string Name, PackageThemeAction Action, int Sounds = 0, string? Detail = null);
