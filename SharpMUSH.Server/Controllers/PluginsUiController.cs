using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// Serves a managed plugin's compiled UI assembly bytes to the WASM client so it can
/// <c>Assembly.Load(bytes)</c> a plugin-shipped Blazor component (Phase: compiled components).
///
/// <para>Two defenses: (1) the <c>allow_browser_code</c> gate — when off, the endpoint 404s as if it did not
/// exist, matching the registry overlay that also omits Component-kind apps; (2) the bytes are re-verified
/// against the Phase-4 install-time SHA-256 sidecar before serving, so an unknown/unlisted assembly or a
/// tampered file 404s rather than reaching the browser.</para>
///
/// <para>What a shipped plugin adds to the World map is the server's own code, so it is served whatever the gate says, and only the
/// assembly it names (<see cref="MapViewCatalog.ShippedAssembly"/>).</para>
///
/// Route: <c>GET /api/plugins/{pluginId}/ui/{assembly}</c>
/// </summary>
[ApiController]
[Route("api/plugins")]
public sealed class PluginsUiController(
	IPluginUiAssemblyProvider provider,
	MapViewCatalog mapViews,
	PluginMapEffectCatalog mapEffects,
	IOptionsWrapper<SharpMUSHOptions> options) : ControllerBase
{
	[HttpGet("{pluginId}/ui/{assembly}")]
	[AllowAnonymous]
	public async Task<IActionResult> GetUiAssembly(string pluginId, string assembly, CancellationToken cancellationToken)
	{
		if (mapViews.ShippedAssembly(pluginId, assembly) is { } shipped)
		{
			// Asked for again each time, so a new build of the server is not drawn by the last one's view.
			Response.Headers.CacheControl = "no-cache";
			return PhysicalFile(shipped, "application/wasm");
		}

		// Gate: when browser code is not allowed, the UI-assembly surface does not exist (404, not 403, so it
		// leaks nothing about what a plugin ships).
		if (!options.CurrentValue.Database.AllowBrowserCode)
		{
			return NotFound();
		}

		return await provider.GetVerifiedAssemblyAsync(pluginId, assembly, cancellationToken) is byte[] bytes
			? File(bytes, "application/wasm")
			: NotFound();
	}

	/// <summary>
	/// The script of a plugin's map effect (<c>engine/map-effect-kind</c>). A shipped plugin's is the server's own code; an installed
	/// one's is held to the same gate and hash as its assemblies, and only a <c>.js</c> file is given.
	/// </summary>
	[HttpGet("{pluginId}/map/{script}")]
	[AllowAnonymous]
	public async Task<IActionResult> GetMapScript(string pluginId, string script, CancellationToken cancellationToken)
	{
		Response.Headers.CacheControl = "no-cache";
		if (mapEffects.ShippedScript(pluginId, script) is { } shipped) return PhysicalFile(shipped, ScriptType);
		if (!options.CurrentValue.Database.AllowBrowserCode || !script.EndsWith(".js", StringComparison.OrdinalIgnoreCase)) return NotFound();
		return await provider.GetVerifiedAssemblyAsync(pluginId, script, cancellationToken) is byte[] bytes ? File(bytes, ScriptType) : NotFound();
	}

	private const string ScriptType = "text/javascript; charset=utf-8";
}
