using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// The portal's layout styles (the built-in ones, those staff made and those layout style packages installed, stored as
/// server data), the game's default, the ones players may choose, and each account's own choice.
/// </summary>
public interface IPortalLayoutStyleService
{
	/// <summary>Every layout style, built-in ones first, with the default and the ones players may choose.</summary>
	ValueTask<PortalLayoutStylesResponse> GetLayoutsAsync();

	/// <summary>Adds a layout style, with an id made from its name.</summary>
	ValueTask<Result<PortalLayoutStyle>> CreateAsync(PortalLayoutStyleRequest request);

	/// <summary>Replaces a staff-made layout style. A built-in or packaged one is refused.</summary>
	ValueTask<FoundResult<PortalLayoutStyle>> UpdateAsync(string id, PortalLayoutStyleRequest request);

	/// <summary>Removes a staff-made layout style. The default, a built-in and a packaged one are refused.</summary>
	ValueTask<FoundResult<PortalLayoutStylesResponse>> DeleteAsync(string id);

	/// <summary>Makes a layout style the one everybody sees until they choose.</summary>
	ValueTask<FoundResult<PortalLayoutStylesResponse>> SetDefaultAsync(string id);

	/// <summary>Sets the layout styles players may choose from; an id the game does not have is refused.</summary>
	ValueTask<Result<PortalLayoutStylesResponse>> SetChoosableAsync(IReadOnlyList<string> ids);

	/// <summary>
	/// The account's own layout style, or null when it chose none or the style is gone. A style staff stopped offering is
	/// still returned; the portal places the account in the default and tells the player.
	/// </summary>
	ValueTask<AccountLayoutStyle> GetAccountChoiceAsync(string accountId);

	/// <summary>Stores the account's own layout style; null clears it. One players may not choose is refused.</summary>
	ValueTask<Result<AccountLayoutStyle>> SetAccountChoiceAsync(string accountId, string? layoutId);
}
