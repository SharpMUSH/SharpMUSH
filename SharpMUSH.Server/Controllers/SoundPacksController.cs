using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The sound packs staff installed as packages. Reading is anonymous, since a guest's Play plays sounds too; a pack
/// changes only through the package that installed it.
/// </summary>
[ApiController]
[Route("api/sound-packs")]
public class SoundPacksController(SoundPackService packs) : ControllerBase
{
	[HttpGet]
	[AllowAnonymous]
	public async Task<ActionResult<SoundPacksResponse>> Get() => Ok(await packs.GetPacksAsync());
}
