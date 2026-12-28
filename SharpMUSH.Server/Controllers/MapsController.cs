using System.Globalization;
using System.Text.Json;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The World map's reads, as the account session's character (<see cref="WorldMapReader"/>).
///
/// Routes:
///   GET api/maps          — every map the character may see
///   GET api/maps/{dbref}  — one map's rooms and exits
///   GET api/maps/{dbref}/now — who is where on it, and what packages mark its rooms with
///   GET api/maps/{dbref}/cells?level=&amp;left=&amp;bottom=&amp;right=&amp;top= — a window of a stored map's places (<see cref="IWorldMapSource"/>)
///   GET api/maps/{dbref}/pictures?level=&amp;left=&amp;top=&amp;right=&amp;bottom= — the pictures a tile set draws a window of them with
///   POST api/maps/{dbref}/pictures — the same pictures with a builder's plan applied
///   POST api/maps/{dbref}/effects — how the effects a builder is trying lie over those pictures
///   GET api/maps/route/{dbref} — the way from where the character stands to a room, across maps
///   GET api/maps/views    — the views plugins add to the page (the <c>engine/map-view</c> slot)
///   GET api/maps/overlays — what plugins draw on the flat map (the <c>engine/map-overlay</c> slot)
///   GET api/maps/marker?picture=&amp;size= — the picture that marks the character's own room, or how another would look
///   GET api/maps/here     — where the character stands, and the map that is on
///   GET api/maps/description/{dbref} — the attribute a look shows as a room's description to the character
///
/// A map, its cells, its pictures and trial layers take a <c>reality</c>, a layer the character perceives the map in, to draw it
/// in that one rather than the one they last chose.
///
/// An app the player allowed (<c>api/oauth</c>) may read them with its access token when it holds the <c>commands</c>
/// scope: a map shows only what the character could find by walking the rooms.
/// </summary>
[ApiController]
[Route("api/maps")]
[Authorize(Policy = DelegatedPolicies.Commands)]
public class MapsController(
	IMediator mediator,
	IPermissionService permissions,
	IRealityPolicy reality,
	IAttributeService attributes,
	IVisibleWorldProjection projection,
	IConnectionService connections,
	ILookService look,
	IOptionsWrapper<SharpMUSHOptions> configuration,
	ICommandPermission commands,
	IEnumerable<IWorldMapSource> sources,
	IRealityLayers realities,
	MapViewCatalog views,
	MapEffectCatalog effects,
	MapPictureService pictures,
	MapMarkService marks) : ControllerBase
{
	private WorldMapReader Reader => new(mediator, permissions, reality, attributes, connections, sources, realities);

	[HttpGet]
	public async Task<IActionResult> List(CancellationToken ct)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		Response.Headers.CacheControl = "no-store";
		return Ok(await Reader.ListAsync(viewer, ct));
	}

	[HttpGet("views")]
	public ActionResult<IReadOnlyList<MapViewDto>> GetViews() => Ok(views.Offered);

	[HttpGet("overlays")]
	public async Task<ActionResult<IReadOnlyList<MapOverlayDto>>> GetOverlays() => Ok(await views.OverlaysAsync());

	[HttpGet("{dbref:int}")]
	public async Task<IActionResult> Get(int dbref, [FromQuery] string? reality = null, CancellationToken ct = default)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		Response.Headers.CacheControl = "no-store";
		return await Reader.ReadAsync(viewer, dbref, ct, asked: reality) switch
		{
			MapDto { CanEdit: true } map => Ok(await MarkedAsync(map) with
			{
				Marker = await pictures.MarkerAsync(viewer),
				BuildsLeft = await BuildingHelpers.BuildsLeftAsync(mediator, configuration, viewer),
				Tiles = map.Tiles is { } set ? set with { PackageEffects = await effects.PackagesAsync() } : null,
			}),
			MapDto map => Ok(await MarkedAsync(map) with { Marker = await pictures.MarkerAsync(viewer) }),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"#{dbref} is not a map you may see."))
		};

		// A sign on a room that the viewer may not see is left out with the room.
		async Task<MapDto> MarkedAsync(MapDto map) => await marks.ReadAsync(viewer, dbref, ct) is { Count: > 0 } given
			? map with { Rooms = [.. map.Rooms.Select(room => given.TryGetValue(int.Parse(room.Id.AsSpan(1), CultureInfo.InvariantCulture), out var here) ? room with { Marks = [.. room.Marks, .. here] } : room)] }
			: map;
	}

	/// <summary>Who is where on a map, and what packages mark its rooms with. A page with the map open asks for this again and again, so the rest of the map is not read.</summary>
	[HttpGet("{dbref:int}/now")]
	public async Task<IActionResult> GetNow(int dbref, [FromQuery] string? reality = null, CancellationToken ct = default)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		Response.Headers.CacheControl = "no-store";
		return await Reader.NowAsync(viewer, dbref, await marks.ReadAsync(viewer, dbref, ct), ct, asked: reality) switch
		{
			MapNowDto now => Ok(now),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"#{dbref} is not a map you may see."))
		};
	}

	[HttpGet("{dbref:int}/cells")]
	public async Task<IActionResult> GetCells(int dbref, [FromQuery] int level, [FromQuery] int left, [FromQuery] int bottom,
		[FromQuery] int right, [FromQuery] int top, [FromQuery] string? reality = null, CancellationToken ct = default)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		var window = new MapWindow(level, left, bottom, right, top);
		if (right < left || top < bottom || window.Cells > MapWindow.MaxCells)
			return BadRequest(new ApiErrorDto($"A window is at most {MapWindow.MaxCells} cells, with right at least left and top at least bottom."));
		Response.Headers.CacheControl = "no-store";
		return await Reader.CellsAsync(viewer, dbref, window, ct, asked: reality) switch
		{
			MapCellsDto cells => Ok(cells),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"#{dbref} is not a map of places you may see."))
		};
	}

	/// <summary>Which places of a window one character has seen, or are marked as seen for everyone when none is named, for whoever controls the map.</summary>
	[HttpGet("{dbref:int}/seen")]
	public async Task<IActionResult> GetSeen(int dbref, [FromQuery] int level, [FromQuery] int left, [FromQuery] int bottom,
		[FromQuery] int right, [FromQuery] int top, [FromQuery] string? character = null, [FromQuery] string? reality = null, CancellationToken ct = default)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		var window = new MapWindow(level, left, bottom, right, top);
		if (right < left || top < bottom || window.Cells > MapWindow.MaxCells) return BadRequest(WindowError);
		Response.Headers.CacheControl = "no-store";
		return await Reader.MarksAsync(viewer, dbref, window, character?.Trim() ?? "", ct, asked: reality) switch
		{
			MapMarksDto marks => Ok(marks),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"#{dbref} is not a map you control, or there is no such character."))
		};
	}

	/// <summary>Whether a window's pictures can be drawn: a place a million and more out is a pixel no number holds, at some sizes.</summary>
	private static bool Drawn(MapWindow window)
	{
		const int far = int.MaxValue / 1024;
		return window.Right >= window.Left && window.Top >= window.Bottom && window.Left >= -far && window.Bottom >= -far
			&& window.Right <= far && window.Top <= far && window.Cells <= MapWindow.MaxCells;
	}

	private static ApiErrorDto WindowError => new($"A window is at most {MapWindow.MaxCells} cells, with right at least left and top at least bottom.");

	/// <summary>
	/// How the effects a builder is trying lie over a window of a map's pictures, before the map has them. Nothing is changed.
	/// </summary>
	[HttpPost("{dbref:int}/effects")]
	[RequestSizeLimit(MaxEffectsBytes)]
	public async Task<IActionResult> TryEffects(int dbref, [FromBody] MapEffectsRequest tried, CancellationToken ct = default)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		if (!Drawn(new(tried.Level, tried.Left, tried.Bottom, tried.Right, tried.Top))) return BadRequest(WindowError);
		if (tried.Effects.Count > MapEffectSpec.Most) return BadRequest(new ApiErrorDto($"A map has at most {MapEffectSpec.Most} effects."));
		// JSON may hold null where an effect's text belongs.
		if (tried.Effects.Values.Any(text => (string?)text is null)) return BadRequest(new ApiErrorDto("An effect needs text."));
		return await pictures.TryEffectsAsync(Reader, viewer, dbref, tried, ct) switch
		{
			MapEffectsDto laid => Ok(laid),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"#{dbref} is not a map you may edit that a tile set draws."))
		};
	}

	/// <summary>The most one trial of effects may take: every effect a map may have, each with every place it may list.</summary>
	private const int MaxEffectsBytes = 1 << 20;

	/// <summary>
	/// The pictures that cover a window of cells of a stored map drawn with a tile set, at a size for a screen on which a place
	/// takes <paramref name="detail"/> pixels. Each is served by <see cref="MapPicturesController"/>. <paramref name="tiles"/> and
	/// <paramref name="seed"/> show a builder of the map how it would look with them, and <paramref name="edge"/> with the ground
	/// that effect, or <c>none</c>, puts past its edge. <paramref name="details"/> are the heights, pictures and other details the builder has
	/// painted on places (<see cref="MapDetails.Write"/>), and <paramref name="own"/> the pictures of the map's own among them, a JSON object of
	/// <c>MAP`PICTURES</c> values by id. <paramref name="types"/> is another, of what terrain types are drawn as, <paramref name="heights"/> one of how high they are, and <paramref name="rooms"/> one of what rooms and exits are drawn as, by dbref.
	/// <paramref name="spacing"/> is how many tiles apart the rooms are. <paramref name="apart"/> lists what stands
	/// on the ground, such as trees, instead of drawing it in the pictures. <paramref name="open"/> takes the roofs off the buildings that
	/// these rooms are in, by dbref with commas between them, or off every one with <c>all</c>; the viewer's own building is always open.
	/// </summary>
	[HttpGet("{dbref:int}/pictures")]
	public async Task<IActionResult> GetPictures(int dbref, [FromQuery] int level, [FromQuery] int left, [FromQuery] int bottom,
		[FromQuery] int right, [FromQuery] int top, [FromQuery] int detail = 0, [FromQuery] string? tiles = null, [FromQuery] int? seed = null, [FromQuery] bool apart = false, [FromQuery] string? edge = null,
		[FromQuery] string? details = null, [FromQuery] string? own = null, [FromQuery] string? types = null, [FromQuery] string? rooms = null, [FromQuery] string? heights = null, [FromQuery] int? spacing = null, [FromQuery] string? reality = null, [FromQuery] string? open = null, CancellationToken ct = default)
	{
		return await PicturesAsync(dbref, new(level, left, bottom, right, top), detail, Look(level, tiles, seed, edge, details, own, types, rooms, heights) with { Spacing = spacing }, apart, reality, open, ct);
	}

	/// <summary>The same pictures with a builder's plan applied. For a viewer who may not edit the map, the plan is ignored.</summary>
	[HttpPost("{dbref:int}/pictures")]
	[RequestSizeLimit(MaxEffectsBytes)]
	public async Task<IActionResult> TryPictures(int dbref, [FromBody] MapPicturesRequest tried, CancellationToken ct = default) =>
		(tried.Ground is null ? new MapGround(tried.Level, new Dictionary<(int X, int Y), string?>()) : MapGround.Read(tried.Ground, tried.Level)) switch
		{
			MapGround ground => await PicturesAsync(dbref, new(tried.Level, tried.Left, tried.Bottom, tried.Right, tried.Top), tried.Detail,
				Look(tried.Level, tried.Tiles, tried.Seed, tried.Edge, tried.Details, tried.Own, tried.Types, tried.Rooms, tried.Heights) with { Ground = ground, Spacing = tried.Spacing }, false, tried.Reality, tried.Open, ct),
			Error<string> error => BadRequest(new ApiErrorDto(error.Value)),
		};

	private static MapLook Look(int level, string? tiles, int? seed, string? edge, string? details, string? own, string? types, string? rooms, string? heights) =>
		new(tiles, seed, Edge: edge, Details: details is null ? null : MapDetails.Read(details, level), Pictures: Given(own), Types: Given(types), Rooms: Given(rooms), Heights: Given(heights));

	private async Task<IActionResult> PicturesAsync(int dbref, MapWindow window, int detail, MapLook look, bool apart, string? reality, string? open, CancellationToken ct)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		if (!Drawn(window)) return BadRequest(WindowError);
		Response.Headers.CacheControl = "no-store";
		return await pictures.ListAsync(Reader, viewer, dbref, window, detail, look, apart, ct, reality, MapOpen.Read(open)) switch
		{
			MapPicturesDto found => Ok(found),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"#{dbref} is not a map you may see that a tile set draws."))
		};
	}

	/// <summary>The JSON object of texts <paramref name="own"/> writes; null when it writes none.</summary>
	private static IReadOnlyDictionary<string, string>? Given(string? own)
	{
		if (string.IsNullOrEmpty(own)) return null;
		try
		{
			return JsonSerializer.Deserialize<Dictionary<string, string?>>(own)?.Where(entry => entry.Value is not null).ToDictionary(entry => entry.Key, entry => entry.Value!);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>
	/// The marker <paramref name="picture"/> makes at <paramref name="size"/>, to look at before choosing it, or without them
	/// the one the character has. The choice itself is the preference group <see cref="MapPreferences.GroupId"/>.
	/// </summary>
	[HttpGet("marker")]
	public async Task<IActionResult> GetMarker([FromQuery] string? picture, [FromQuery] double size = 1, CancellationToken ct = default)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		Response.Headers.CacheControl = "no-store";
		// An empty parameter is read as null too, and asks for the crystal.
		return Ok(Request.Query.ContainsKey(nameof(picture)) ? await pictures.MarkerAsync(picture ?? "", size) : await pictures.MarkerAsync(viewer));
	}

	[HttpGet("here")]
	public async Task<IActionResult> Here(CancellationToken ct)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		Response.Headers.CacheControl = "no-store";
		return Ok(await Reader.HereAsync(viewer, ct) with
		{
			CanBuild = !await viewer.IsGuest() && await commands.CanRunAsync(viewer, "@CREATE"),
		});
	}

	[HttpGet("route/{dbref:int}")]
	public async Task<IActionResult> GetRoute(int dbref, CancellationToken ct)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		Response.Headers.CacheControl = "no-store";
		return await Reader.RouteAsync(viewer, dbref, ct) switch
		{
			MapRouteDto route => Ok(route),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"No route you may see leads to #{dbref}."))
		};
	}

	[HttpGet("description/{dbref:int}")]
	public async Task<IActionResult> GetDescription(int dbref, CancellationToken ct)
	{
		if (await User.ResolveExecutorAsync(projection, ct) is not { } viewer) return Unauthorized();
		Response.Headers.CacheControl = "no-store";
		return await Reader.RoomAsync(viewer, dbref, ct) switch
		{
			AnySharpObject room => Ok(new MapDescriptionDto(await look.RoomDescriptionAttributeAsync(viewer, room))),
			SharpMUSH.Library.DiscriminatedUnions.NotFound => NotFound(new ApiErrorDto($"#{dbref} is not a room you may see."))
		};
	}
}
