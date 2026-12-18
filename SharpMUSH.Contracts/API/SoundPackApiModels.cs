using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.API;

/// <summary>
/// A sound pack the game has installed from a package (<c>kind: sound_pack</c>): named sounds a player can choose for
/// Play's notification sounds and alert rules, beside the ones the portal makes itself.
/// </summary>
/// <param name="Id">The pack's id: what a choice of one of its sounds starts with (<c>pack/sound</c>).</param>
/// <param name="Name">The heading of its section in the sound picker.</param>
/// <param name="Package">The package that installed it, and the only thing that changes it.</param>
/// <param name="Sounds">Its sounds, in the order the sound picker shows them.</param>
/// <param name="Credits">Who made it and under what licence, as the package says; null when it says nothing.</param>
public sealed record SoundPack(string Id, string Name, string Package, IReadOnlyList<PackSound> Sounds, PackageCredits? Credits = null);

/// <summary>One sound in an installed sound pack.</summary>
/// <param name="Id">Its id within the pack.</param>
/// <param name="Name">The name its tile in the sound picker shows.</param>
/// <param name="Address">Where the game serves the audio file.</param>
/// <param name="Emoji">The emoji the sound picker's tile shows; null when the pack gives none.</param>
/// <param name="Tags">Words the sound picker's search finds it by besides its name.</param>
public sealed record PackSound(string Id, string Name, string Address, string? Emoji = null, IReadOnlyList<string>? Tags = null);

/// <summary>Every sound pack the game has installed, in the order they were installed.</summary>
public sealed record SoundPacksResponse(IReadOnlyList<SoundPack> Packs);
