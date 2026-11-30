using SharpMUSH.Library.API;

namespace SharpMUSH.Library.ExpandedObjectData;

/// <summary>What mu*index last said about the game, kept so the listings page shows it between checks.</summary>
[Serializable]
public record MuIndexListingData(MuIndexListingStatus Status, string? ApiUrl) : AbstractExpandedData;

/// <summary>
/// The game's Intermud-3 settings. The router-issued password is not here: it is the secret
/// <c>intermud.password</c>, so a copy of the world alone cannot speak for the game.
/// </summary>
/// <param name="Enabled">Whether the admin joined the network.</param>
/// <param name="MudName">The name registered with the router.</param>
/// <param name="Router">The router, as <c>*name host port</c>.</param>
/// <param name="MudlistId">The id of the last mud list received.</param>
[Serializable]
public record IntermudListingData(bool Enabled, string MudName, string Router, long MudlistId) : AbstractExpandedData;
