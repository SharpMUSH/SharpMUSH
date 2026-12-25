using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.API;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The World map's drawn pictures and the tile sets that draw them.
///
/// Routes:
///   GET api/map-pictures/{name}.webp — a picture <c>api/maps/{dbref}/pictures</c> listed
///   GET api/tile-maps — the tile sets the game has installed, those for its genre first, and the kinds of effect packages and plugins bring
///   GET api/tile-maps/{package}/{set}/preview.webp — a small picture of made-up land drawn with one
///   GET api/tile-maps/{package}/{set}/grounds.webp — a picture of each ground and road of one, side by side
///   GET api/tile-maps/{package}/{set}/pictures — what of it may stand on a place of any map, on the sheet pictures.webp
///
/// Reading is anonymous: a picture's name cannot be guessed, is given only to someone who may see that part of the map, and
/// changes with what is in it, so a browser may keep the picture for good.
/// </summary>
[ApiController]
[AllowAnonymous]
public class MapPicturesController(MapPictureService pictures, TileMapService tiles, MapEffectCatalog effects,
	IOptionsWrapper<SharpMUSHOptions> options) : ControllerBase
{
	private const string Webp = "image/webp";
	private const string Forever = "public, max-age=31536000, immutable";

	[HttpGet("api/map-pictures/{name}.webp")]
	public async Task<IActionResult> GetPicture(string name, CancellationToken ct) => Picture(await pictures.PictureAsync(name, ct));

	[HttpGet("api/tile-maps")]
	public async Task<ActionResult<TileMapsResponse>> GetSets()
		=> Ok(await tiles.ListAsync([.. Reported("GENRE"), .. Reported("SUBGENRE")]) with { EffectKinds = await effects.ExtraAsync() });

	[HttpGet("api/tile-maps/{package}/{set}/preview.webp")]
	public async Task<IActionResult> GetPreview(string package, string set) => Picture(await tiles.PreviewAsync($"{package}/{set}"));

	[HttpGet("api/tile-maps/{package}/{set}/grounds.webp")]
	public async Task<IActionResult> GetGroundsSheet(string package, string set) => Picture(await tiles.GroundsSheetAsync($"{package}/{set}"));

	[HttpGet("api/tile-maps/{package}/{set}/pictures")]
	public async Task<IActionResult> GetPictures(string package, string set) =>
		await tiles.PicturesAsync($"{package}/{set}") is TilePicturesDto found ? Ok(found) : NotFound();

	[HttpGet("api/tile-maps/{package}/{set}/pictures.webp")]
	public async Task<IActionResult> GetPicturesSheet(string package, string set) => Picture(await tiles.PicturesSheetAsync($"{package}/{set}"));

	/// <summary>What the game's MSSP report gives for <paramref name="variable"/>.</summary>
	private string[] Reported(string variable) => options.CurrentValue.Mssp.Variables
		.FirstOrDefault(pair => string.Equals(pair.Key, variable, StringComparison.OrdinalIgnoreCase)).Value ?? [];

	private IActionResult Picture(SharpMUSH.Library.DiscriminatedUnions.Found<byte[]> found)
	{
		if (found is not byte[] bytes) return NotFound();
		Response.Headers.CacheControl = Forever;
		return File(bytes, Webp);
	}
}
