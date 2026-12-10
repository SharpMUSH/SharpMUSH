using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The installed packages' stylesheets as the one sheet the portal links (<see cref="PackageStyles.ReadAsync"/>): each
/// package's CSS applied only inside its own content (<c>[data-package="&lt;id&gt;"]</c>). Anyone
/// may read it, as anyone may read the portal's own CSS. It is checked again on every request (no-cache), and answers
/// 304 while nothing changed.
/// </summary>
[ApiController]
[Route("api/package-styles.css")]
[AllowAnonymous]
public sealed class PackageStylesController(IPackageRegistryService registry) : ControllerBase
{
	[HttpGet]
	public async Task<IActionResult> Get()
	{
		var body = Encoding.UTF8.GetBytes(await PackageStyles.ReadAsync(registry));
		var etag = $"\"{Convert.ToBase64String(SHA256.HashData(body), 0, 12)}\"";
		Response.Headers.CacheControl = "no-cache";
		Response.Headers.ETag = etag;
		if (Request.Headers.IfNoneMatch.Contains(etag))
		{
			return StatusCode(StatusCodes.Status304NotModified);
		}

		return File(body, "text/css; charset=utf-8");
	}
}
