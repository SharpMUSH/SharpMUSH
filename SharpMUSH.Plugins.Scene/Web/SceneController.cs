using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Plugins.Scene.Web;

/// <summary>
/// Read-only REST API for the graph-native Scene System, consumed by the Blazor WASM
/// portal (which has no local scene service of its own). Writes happen exclusively through
/// the game (the wizard-only <c>@scene</c> command / softcode) — these endpoints only read.
///
/// <para>Phase 9: this controller moved OUT of <c>SharpMUSH.Server</c> into the Scene plugin. It is
/// discovered through the MVC ApplicationPart the plugin registers in its
/// <c>IServiceRegistrar.RegisterServices</c> (<c>AddControllers().AddApplicationPart(thisAssembly)</c>),
/// so the route <c>api/scenes</c> is served identically — but the host carries no scene controller, and
/// removing the plugin removes the scene REST surface entirely.</para>
///
/// Routes:
///   GET /api/scenes?filter=active|recent|scheduled[&amp;count=] — list scene DTOs
///   GET /api/scenes?participant=#N[&amp;count=] — the scenes that character is a member of, newest first
///   ...&amp;offset=N&amp;state=live|upcoming|finished&amp;search=text — narrow and page any list
///   GET /api/scenes?filter=scheduled|upcoming&amp;from=&lt;unix-ms&gt; — only the scenes due then or later
///   ...&amp;detail=verse&amp;value=Marvel — only the scenes giving that detail that value
///   GET /api/scenes/types                 — the pose types, the ones that did not read, and the caller's hidden ones, reading and playing
///   GET /api/scenes/details               — the scene details the game defines, and the ones that did not read
///   GET /api/scenes/details/values        — the values the listed details have, and how many scenes give each
///   GET /api/scenes/pose-actions          — the buttons packages put on each pose, and the ones that did not read
///   GET /api/scenes/partners?participant=#N[&amp;count=] — who shares the most of those scenes with them
///   GET /api/scenes/{id}                  — one scene DTO (404 if missing / not visible)
///   GET /api/scenes/{id}/poses[?count=]   — ordered pose DTOs; the whole log is streamed in pages
///   GET /api/scenes/{id}/members          — member DTOs
///   GET /api/scenes/{id}/invitations      — the players invited who have not joined
///   GET /api/scenes/{id}/cast             — distinct display personas (strings)
///   GET /api/scenes/{id}/tags             — distinct pose tags (strings)
///
/// VISIBILITY: <see cref="SceneVisibility.CanSeeAsync"/>. A scene that is not hidden is readable with
/// <c>scene.view</c>; a hidden one (private and invite-only, or private and ended) only by its owner, a member or an
/// invited player. The caller's character dbref is taken from the account session (the same
/// <c>character_dbref</c> claim the host's SignalR routing uses); an anonymous caller sees only
/// public scenes. An app the player allowed <c>scenes.read</c> reads as the character its token acts for
/// (<see cref="SceneAppReadAttribute"/>), and sees hidden scenes as a wizard only when it was allowed <c>game</c> too.
/// <see cref="ISceneService"/> is registered by the plugin's <c>IServiceRegistrar</c> over the active
/// provider's host-shared storage accessor, so it is injected directly here.
/// </summary>
[ApiController]
[Route("api/scenes")]
[AllowAnonymous]
[SceneAppRead]
public class SceneController(ISceneService sceneService, ISceneReadAccess readAccess) : ControllerBase
{
	/// <summary>A player invited to a scene who has not joined it.</summary>
	public record SceneInvitationDto(string PlayerDbref, string PlayerName);

	/// <summary>Scene data returned by the API. Timestamps are UTC Unix-millis (long).</summary>
	public record SceneDto(
		string Id,
		string Status,
		bool IsPublic,
		bool IsTempRoom,
		long? ScheduledFor,
		long StartedAt,
		long LastActivityAt,
		int PoseCount,
		string? OwnerDbref,
		string OwnerName,
		string? StarterDbref,
		string StarterName,
		string? RoomDbref,
		string RoomName,
		IReadOnlyDictionary<string, string> Meta);

	/// <summary>One pose (the projected current edit). Timestamps are UTC Unix-millis (long).</summary>
	public record ScenePoseDto(
		string Id,
		string SceneId,
		string? AuthorDbref,
		string AuthorName,
		string ShowAsName,
		string? OriginDbref,
		string OriginName,
		string Source,
		IReadOnlyList<string> Tags,
		IReadOnlyDictionary<string, string> Meta,
		long CreatedAt,
		bool IsDeleted,
		string Content,
		string Markup,
		int EditCount,
		long? LastEditedAt,
		string? LastEditorDbref,
		string? LastEditorName,
		string Type);

	/// <summary>Someone who shares scenes with a character: how many of the caller-visible ones.</summary>
	public record ScenePartnerDto(string Dbref, string Name, int Scenes);

	/// <summary>A player's participation edge. Timestamp is UTC Unix-millis (long).</summary>
	public record SceneMemberDto(
		string SceneId,
		string? MemberDbref,
		string MemberName,
		string Role,
		string ShowAs,
		bool IsCurrent,
		long GrantedAt);

	private static SceneDto ToDto(Contracts.Scene s) => new(
		s.Id, s.Status, s.IsPublic, s.IsTempRoom, s.ScheduledFor, s.StartedAt, s.LastActivityAt,
		s.PoseCount, s.OwnerDbref, s.OwnerName, s.StarterDbref, s.StarterName, s.RoomDbref, s.RoomName, s.Meta);

	private static ScenePoseDto ToDto(ScenePose p) => new(
		p.Id, p.SceneId, p.AuthorDbref, p.AuthorName, p.ShowAsName, p.OriginDbref, p.OriginName,
		p.Source, p.Tags, p.Meta, p.CreatedAt, p.IsDeleted, p.Content, p.Markup, p.EditCount,
		p.LastEditedAt, p.LastEditorDbref, p.LastEditorName, p.Type);

	private static SceneMemberDto ToDto(SceneMember m) => new(
		m.SceneId, m.MemberDbref, m.MemberName, m.Role, m.ShowAs, m.IsCurrent, m.GrantedAt);

	/// <summary>
	/// The caller's acting character, from the <c>character_dbref</c> claim. Null when the caller is
	/// anonymous, carries no character, or carries an unparseable one — such callers may only see
	/// public scenes.
	/// </summary>
	private DBRef? CallerRef => SceneVisibility.ActingCharacter(User);

	/// <summary>The caller's character in its canonical spelling, for the service calls that take a string.</summary>
	private string? CallerDbref => CallerRef?.ToString();

	/// <summary>
	/// True when <paramref name="scene"/> is visible to the caller: it is public and the caller holds
	/// <c>scene.view</c>, the caller owns it, or the caller is a member of it. Non-public scenes require an
	/// authenticated character. The rule itself lives in <see cref="SceneVisibility"/> because the scene hub
	/// asks the same question of the same scenes, and two copies of it would drift.
	/// </summary>
	private async Task<bool> CanSeeAsync(Contracts.Scene scene) =>
		await SceneVisibility.CanSeeAsync(sceneService, scene, CallerRef, await MayReadAsync(),
			_seesEvery ??= SceneAppAccess.MaySeeEvery(User) && await readAccess.SeesEveryAsync(CallerRef, HttpContext.RequestAborted));

	private bool? _mayRead;

	/// <summary>Whether the caller is a wizard, who sees every scene; asked once per request.</summary>
	private bool? _seesEvery;

	/// <summary>Whether the caller holds <c>scene.view</c>, asked once per request.</summary>
	private async ValueTask<bool> MayReadAsync() =>
		_mayRead ??= await readAccess.MayReadAsync(CallerRef, HttpContext.RequestAborted);

	/// <summary>
	/// GET /api/scenes?filter=active|recent|scheduled&amp;count=50
	/// Lists scenes by filter (recent-first; scheduled sorted by ScheduledFor ascending),
	/// restricted to scenes the caller may see. <c>count</c> caps the number returned. <c>state</c> keeps the
	/// scenes in one state (<see cref="MatchesState"/>), <c>search</c> those whose title, pitch or room holds
	/// the text, <c>detail</c> and <c>value</c> those giving that detail that value (one of its values, for a
	/// detail that takes several), and <c>offset</c> skips that many of the scenes left, for a list read a page
	/// at a time. <c>from</c> (UTC Unix-millis) keeps, of the schedule (<c>scheduled</c> or <c>upcoming</c>), the
	/// scenes due then or later, leaving out the ones with no time; other lists ignore it. <c>sort</c> names a detail
	/// to order the scenes by instead, earliest first: by the number in the key
	/// the detail sorts by (<see cref="SceneDetail.Sort"/>), else by its own value; a scene with none comes last. A
	/// character's timeline is its scenes sorted by <c>icdate</c>.
	/// </summary>
	[HttpGet]
	public async Task<IActionResult> ListScenes([FromQuery] string filter = "recent", [FromQuery] int count = 50,
		[FromQuery] string? participant = null, [FromQuery] int offset = 0, [FromQuery] string? state = null,
		[FromQuery] string? search = null, [FromQuery] string? detail = null, [FromQuery] string? value = null,
		[FromQuery] string? sort = null, [FromQuery] long? from = null, [FromServices] IServiceProvider? services = null)
	{
		if (!IsKnownState(state))
		{
			return BadRequest(new { error = "state must be live, upcoming or finished." });
		}

		if (string.IsNullOrWhiteSpace(detail) != string.IsNullOrWhiteSpace(value))
		{
			return BadRequest(new { error = "detail and value go together." });
		}

		var given = string.IsNullOrWhiteSpace(detail) ? null : await DetailAsync(services, detail);
		var order = string.IsNullOrWhiteSpace(sort) ? null : await DetailAsync(services, sort);
		var hidden = await HiddenKeysAsync(services);
		Func<Contracts.Scene, bool> match = scene => MatchesState(scene, state) && MatchesSearch(scene, search, hidden)
			&& (given is null || SceneDetails.Values(given, scene.Meta.GetValueOrDefault(given.Key, "")).Contains(value!.Trim(), StringComparer.OrdinalIgnoreCase));
		if (participant is not null)
		{
			return DBRef.TryParse(participant, out var member) && member is { } who
				? Ok((await VisibleScenesAsync("mine", who.ToString(), count, offset, match, order)).Select(ToDto))
				: BadRequest(new { error = "participant must be a dbref such as #42." });
		}

		// Every returned scene is gated through CanSeeAsync so non-public scenes never leak to non-members.
		var since = filter.Trim().ToLowerInvariant() is "scheduled" or "upcoming" ? from : null;
		return Ok((await VisibleScenesAsync(filter, CallerDbref, count, offset, match, order, since)).Select(ToDto));
	}

	/// <summary>The keys of the details kept for code only, which a search never reads.</summary>
	private static async Task<IReadOnlySet<string>> HiddenKeysAsync(IServiceProvider? services) =>
		services is null
			? new HashSet<string>()
			: (await SceneLogger.DetailsAsync(services)).Details.Where(d => d.Hidden).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);

	/// <summary>
	/// <paramref name="scenes"/> in <paramref name="detail"/>'s order, earliest first: by the number in the key it sorts
	/// by, else in its own value, then by its value as text; a scene with neither comes last. Scenes that tie keep the
	/// order they came in.
	/// </summary>
	private static IEnumerable<Contracts.Scene> SortedBy(IEnumerable<Contracts.Scene> scenes, SceneDetail detail) =>
		scenes
			.Select(scene => (Scene: scene,
				Number: SceneDetails.SortValue(scene.Meta.GetValueOrDefault(detail.Sort.Length > 0 ? detail.Sort : detail.Key)),
				Text: scene.Meta.GetValueOrDefault(detail.Key, "").Trim()))
			.OrderBy(s => s.Number is null && s.Text.Length == 0)
			.ThenBy(s => s.Number is null)
			.ThenBy(s => s.Number)
			.ThenBy(s => s.Text, StringComparer.OrdinalIgnoreCase)
			.Select(s => s.Scene);

	/// <summary>
	/// The detail <paramref name="key"/> names, as the catalogue lists it; one it does not list takes a single value, as
	/// the portal shows it, and so does every key when there is no catalogue to read.
	/// </summary>
	private static async Task<SceneDetail> DetailAsync(IServiceProvider? services, string key)
	{
		var normal = key.Trim().ToLowerInvariant();
		var catalogue = services is null ? SceneDetailCatalogue.Empty : await SceneLogger.DetailsAsync(services);
		return catalogue.Details.FirstOrDefault(d => d.Key == normal) ?? new SceneDetail(normal, normal, "", [], false, false, "", 0);
	}

	private static bool IsKnownState(string? state) =>
		string.IsNullOrWhiteSpace(state) || state.Trim().ToLowerInvariant() is "live" or "upcoming" or "finished";

	/// <summary>
	/// <c>live</c> is a running scene, <c>upcoming</c> one waiting to run (not started yet, or paused), and
	/// <c>finished</c> one that ended. No state keeps every scene.
	/// </summary>
	private static bool MatchesState(Contracts.Scene scene, string? state) =>
		(state?.Trim().ToLowerInvariant()) switch
		{
			"live" => scene.Status == "active",
			"upcoming" => scene.Status is "new" or "scheduled" or "paused",
			"finished" => scene.Status == "finished",
			_ => true,
		};

	/// <summary>
	/// The scene's title, pitch, room name or one of its details holds <paramref name="search"/>, ignoring case, so
	/// searching for a verse finds the scenes set in it.
	/// </summary>
	private static bool MatchesSearch(Contracts.Scene scene, string? search, IReadOnlySet<string> hidden)
	{
		if (string.IsNullOrWhiteSpace(search)) return true;

		var text = search.Trim();
		return Holds(scene.RoomName)
			|| (scene.Meta.TryGetValue("title", out var title) && Holds(title))
			|| (scene.Meta.TryGetValue("summary", out var pitch) && Holds(pitch))
			|| scene.Meta.Any(m => SceneDetails.Normalize(m.Key) is string && !hidden.Contains(m.Key) && Holds(m.Value));

		bool Holds(string? value) => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
	}

	/// <summary>The pose types, the <c>TYPE`</c> attributes that did not read as one, and the types the caller hides while reading and while playing.</summary>
	public record PoseTypesDto(IReadOnlyList<PoseType> Types, IReadOnlyList<PoseTypeProblem> Problems,
		IReadOnlyList<string> HiddenReading, IReadOnlyList<string> HiddenPlaying);

	/// <summary>
	/// The pose types the Scene Logger defines, in order, the <c>TYPE`</c> attributes that did not read as one,
	/// and the types the caller's character hides (<c>+scene/hide</c>) while reading a scene and while playing in one,
	/// or the ones that start hidden there for a caller with none. Empty lists when the scene package is not installed; the portal then draws every pose in character.
	/// </summary>
	[HttpGet("types")]
	public async Task<IActionResult> GetTypes([FromServices] IServiceProvider services)
	{
		var catalogue = await SceneLogger.CatalogueAsync(services);
		return Ok(new PoseTypesDto(catalogue.Types, catalogue.Problems,
			await SceneLogger.HiddenForAsync(services, catalogue, CallerRef, PoseTypes.Reading),
			await SceneLogger.HiddenForAsync(services, catalogue, CallerRef, PoseTypes.Playing)));
	}

	/// <summary>
	/// The scene details the game defines, the <c>DETAIL`</c> attributes that did not read as one, whether the game
	/// has private scenes (<c>+config scene/private-scenes</c>), and the route that answers when players are free (the
	/// <c>scene/free-times</c> slot), or null when no package answers it.
	/// </summary>
	public record SceneDetailsDto(IReadOnlyList<SceneDetail> Details, IReadOnlyList<SceneDetailProblem> Problems, bool PrivateScenes = true,
		string? FreeTimes = null);

	/// <summary>
	/// The scene details the Scene Logger defines, in order, and the <c>DETAIL`</c> attributes that did not read as
	/// one. Empty lists when the scene package is not installed; the portal then shows a scene's details by their keys.
	/// </summary>
	[HttpGet("details")]
	public async Task<IActionResult> GetDetails([FromServices] IServiceProvider services)
	{
		var catalogue = await SceneLogger.DetailsAsync(services);
		return Ok(new SceneDetailsDto(catalogue.Details, catalogue.Problems, await SceneLogger.PrivateScenesAsync(services),
			await SceneLogger.FreeTimesRouteAsync(services)));
	}

	/// <summary>The pose actions packages add, and the <c>ACTION`</c> attributes that did not read as one.</summary>
	public record PoseActionsDto(IReadOnlyList<PoseAction> Actions, IReadOnlyList<PoseActionProblem> Problems);

	/// <summary>
	/// The buttons the packages filling the scene package's <c>scene/pose-actions</c> slot put on each pose of a
	/// story, in the slot's order, and the <c>ACTION`</c> attributes that did not read as one. Empty lists when the
	/// scene package is not installed or no package fills the slot; the portal then draws no buttons.
	/// </summary>
	[HttpGet("pose-actions")]
	public async Task<IActionResult> GetPoseActions([FromServices] IServiceProvider services)
	{
		var catalogue = await SceneLogger.PoseActionsAsync(services);
		return Ok(new PoseActionsDto(catalogue.Actions, catalogue.Problems));
	}

	/// <summary>One value a listed detail has, and how many scenes the caller may see give it.</summary>
	public record SceneDetailValueDto(string Value, int Scenes);

	/// <summary>The values one listed detail has, most scenes first.</summary>
	public record SceneDetailValuesDto(string Key, IReadOnlyList<SceneDetailValueDto> Values);

	/// <summary>The most values <see cref="GetDetailValues"/> returns for one detail.</summary>
	public const int MaxDetailValues = 50;

	/// <summary>
	/// For each detail the catalogue lists (<c>listed</c>), in its order, the values the scenes the caller may see give
	/// it, each with how many scenes: most first, then by value. A value is counted once per scene, and spelled as it
	/// was first seen. The portal's sidebar browses scenes by these.
	/// </summary>
	[HttpGet("details/values")]
	public async Task<IActionResult> GetDetailValues([FromServices] IServiceProvider services)
	{
		var listed = (await SceneLogger.DetailsAsync(services)).Details.Where(d => d.Listed && !d.Hidden).ToList();
		if (listed.Count == 0) return Ok(Array.Empty<SceneDetailValuesDto>());

		var counts = listed.ToDictionary(d => d.Key, _ => new Dictionary<string, (string Value, int Scenes)>(StringComparer.OrdinalIgnoreCase));
		foreach (var scene in await sceneService.ListScenesAsync("recent", CallerDbref, count: int.MaxValue))
		{
			var given = listed
				.Select(d => (Detail: d, Values: SceneDetails.Values(d, scene.Meta.GetValueOrDefault(d.Key, ""))))
				.Where(d => d.Values.Count > 0)
				.ToList();
			if (given.Count == 0 || !await CanSeeAsync(scene)) continue;

			foreach (var (detail, values) in given)
			{
				var tally = counts[detail.Key];
				foreach (var one in values.Distinct(StringComparer.OrdinalIgnoreCase))
				{
					tally[one] = tally.TryGetValue(one, out var seen) ? seen with { Scenes = seen.Scenes + 1 } : (one, 1);
				}
			}
		}

		return Ok(listed.Select(d => new SceneDetailValuesDto(d.Key, [
			.. counts[d.Key].Values
				.OrderByDescending(v => v.Scenes)
				.ThenBy(v => v.Value, StringComparer.OrdinalIgnoreCase)
				.Take(MaxDetailValues)
				.Select(v => new SceneDetailValueDto(v.Value, v.Scenes))
		])));
	}

	/// <summary>
	/// GET /api/scenes/partners?participant=#42&amp;count=6
	/// The characters who share the most of <paramref name="participant"/>'s last 50 caller-visible
	/// scenes with them, most shared first (ties by name), without the character itself. The profile's
	/// "Often plays with" card. Counted from membership edges, so a character who only watched is counted.
	/// </summary>
	[HttpGet("partners")]
	public async Task<IActionResult> GetPartners([FromQuery] string participant, [FromQuery] int count = 6)
	{
		if (!DBRef.TryParse(participant, out var parsed) || parsed is not { } who)
		{
			return BadRequest(new { error = "participant must be a dbref such as #42." });
		}

		var shared = new Dictionary<int, (string Dbref, string Name, int Scenes)>();
		foreach (var scene in await VisibleScenesOfAsync(who, 50))
		{
			if (await sceneService.GetMembersAsync(scene.Id) is not IReadOnlyList<SceneMember> members) continue;

			foreach (var member in members.DistinctBy(m => m.MemberDbref))
			{
				if (!DBRef.TryParse(member.MemberDbref, out var memberRef) || memberRef is not { } other
					|| other.SameObjectAs(who)) continue;

				var entry = shared.TryGetValue(other.Number, out var seen)
					? seen with { Scenes = seen.Scenes + 1 }
					: ($"#{other.Number}", member.MemberName, 1);
				shared[other.Number] = entry;
			}
		}

		return Ok(shared.Values
			.OrderByDescending(p => p.Scenes)
			.ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
			.Take(Math.Clamp(count, 0, MaxListCount))
			.Select(p => new ScenePartnerDto(p.Dbref, p.Name, p.Scenes)));
	}

	/// <summary>The scenes <paramref name="member"/> belongs to, newest first, that the caller may see.</summary>
	private Task<List<Contracts.Scene>> VisibleScenesOfAsync(DBRef member, int count) =>
		VisibleScenesAsync("mine", member.ToString(), count, 0, null);

	/// <summary>The most scenes one list request returns, whatever <c>count</c> asks for.</summary>
	public const int MaxListCount = 200;

	/// <summary>
	/// The <paramref name="count"/> scenes of <paramref name="filter"/> that the caller may see and that
	/// <paramref name="match"/> keeps, after the first <paramref name="offset"/> of them. The service's own
	/// <c>count</c> cuts the list before visibility is known, so when the first window holds fewer such scenes
	/// than wanted, and the service had more to give, the whole list is read once more — newer scenes the
	/// caller cannot open never push the older ones it can out of the answer. Two reads at most: the store
	/// reads every index entry on each call whatever the count, so widening step by step repeated that read
	/// once per doubling.
	/// </summary>
	private async Task<List<Contracts.Scene>> VisibleScenesAsync(string filter, string? viewer, int count, int offset,
		Func<Contracts.Scene, bool>? match, SceneDetail? order = null, long? from = null)
	{
		var wanted = Math.Clamp(count, 0, MaxListCount);
		var skip = Math.Clamp(offset, 0, int.MaxValue - MaxListCount);
		var needed = skip + wanted;
		var seen = new Dictionary<string, bool>(StringComparer.Ordinal);

		// Another order needs every scene before it can say which come first.
		if (order is not null)
		{
			needed = int.MaxValue;
			var all = await TakeVisibleAsync(await sceneService.ListScenesAsync(filter, viewer, fromUtcMillis: from, count: int.MaxValue));
			return SortedBy(all, order).Skip(skip).Take(wanted).ToList();
		}

		var ask = Math.Max(1, needed);
		var scenes = await sceneService.ListScenesAsync(filter, viewer, fromUtcMillis: from, count: ask);
		var visible = await TakeVisibleAsync(scenes);
		if (visible.Count < needed && scenes.Count >= ask)
		{
			// A second read may hold a scene changed since the first, so each is judged again as it is now.
			seen.Clear();
			visible = await TakeVisibleAsync(await sceneService.ListScenesAsync(filter, viewer, fromUtcMillis: from, count: int.MaxValue));
		}

		return visible.Skip(skip).ToList();

		async Task<List<Contracts.Scene>> TakeVisibleAsync(IReadOnlyList<Contracts.Scene> listed)
		{
			var taken = new List<Contracts.Scene>(Math.Min(listed.Count, needed));
			foreach (var scene in listed)
			{
				if (taken.Count >= needed) break;
				if (match is not null && !match(scene)) continue;
				if (!seen.TryGetValue(scene.Id, out var canSee))
				{
					seen[scene.Id] = canSee = await CanSeeAsync(scene);
				}

				if (canSee) taken.Add(scene);
			}

			return taken;
		}
	}

	/// <summary>
	/// GET /api/scenes/{id}
	/// Returns one scene, or 404 when it does not exist or the caller may not see it.
	/// </summary>
	[HttpGet("{id}")]
	public async Task<IActionResult> GetScene(string id)
	{
		if (await sceneService.GetSceneAsync(id) is not Contracts.Scene scene) return NotFound();

		return await CanSeeAsync(scene) ? Ok(ToDto(scene)) : NotFound();
	}

	/// <summary>Poses read per storage transaction while streaming a scene's whole log.</summary>
	public const int PoseStreamPageSize = 100;

	/// <summary>
	/// GET /api/scenes/{id}/poses?count=
	/// Returns the scene's poses in chain order, or 404 when the scene is missing or not visible. With
	/// <c>count</c>, only the last <c>count</c>, read at once. Without it the whole log is streamed as the
	/// JSON array is written: <see cref="PoseStreamPageSize"/> poses per storage read, each read closed
	/// before its poses are sent, so a slow client never holds a read transaction open.
	/// </summary>
	/// <remarks>
	/// The stream is not one snapshot. A pose edited, moved or deleted while the log is being sent shows as
	/// it was when its page was read, and a pose added at the end before the last page is included.
	/// </remarks>
	[HttpGet("{id}/poses")]
	public async Task<IActionResult> GetPoses(string id, [FromQuery] int? count = null)
	{
		if (await sceneService.GetSceneAsync(id) is not Contracts.Scene scene || !await CanSeeAsync(scene)) return NotFound();

		if (count is not null)
		{
			return await sceneService.GetPosesAsync(id, count: count) is IReadOnlyList<ScenePose> poses
				? Ok(poses.Select(ToDto))
				: NotFound();
		}

		return Ok(StreamPosesAsync(id, HttpContext.RequestAborted));
	}

	/// <summary>The scene's poses page by page; ends early if the scene disappears mid-stream.</summary>
	private async IAsyncEnumerable<ScenePoseDto> StreamPosesAsync(string id,
		[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
	{
		long? after = null;
		do
		{
			ct.ThrowIfCancellationRequested();
			if (await sceneService.GetPosePageAsync(id, after, PoseStreamPageSize) is not ScenePosePage page) yield break;
			foreach (var pose in page.Poses)
			{
				yield return ToDto(pose);
			}

			after = page.Next;
		} while (after is not null);
	}

	/// <summary>
	/// GET /api/scenes/{id}/members
	/// Returns the scene's members, or 404 when the scene is missing or not visible.
	/// </summary>
	[HttpGet("{id}/members")]
	public async Task<IActionResult> GetMembers(string id)
	{
		if (await sceneService.GetSceneAsync(id) is not Contracts.Scene scene || !await CanSeeAsync(scene)) return NotFound();

		return await sceneService.GetMembersAsync(id) is IReadOnlyList<SceneMember> members
			? Ok(members.Select(ToDto))
			: NotFound();
	}

	/// <summary>
	/// GET /api/scenes/{id}/invitations
	/// Returns the players invited to the scene who have not joined it, or 404 when the scene is missing or not visible.
	/// </summary>
	[HttpGet("{id}/invitations")]
	public async Task<IActionResult> GetInvitations(string id)
	{
		if (await sceneService.GetSceneAsync(id) is not Contracts.Scene scene || !await CanSeeAsync(scene)) return NotFound();

		return await sceneService.GetInvitationsAsync(id) is IReadOnlyList<SceneInvitation> invited
			? Ok(invited.Select(i => new SceneInvitationDto(i.PlayerDbref, i.PlayerName)))
			: NotFound();
	}

	/// <summary>
	/// GET /api/scenes/{id}/cast
	/// Returns the distinct display personas used in the scene, or 404 when missing / not visible.
	/// </summary>
	[HttpGet("{id}/cast")]
	public async Task<IActionResult> GetCast(string id)
	{
		if (await sceneService.GetSceneAsync(id) is not Contracts.Scene scene || !await CanSeeAsync(scene)) return NotFound();

		return await sceneService.GetCastAsync(id) is IReadOnlyList<string> cast
			? Ok(cast)
			: NotFound();
	}

	/// <summary>
	/// GET /api/scenes/{id}/tags
	/// Returns the distinct opaque tags across the scene's poses, or 404 when missing / not visible.
	/// </summary>
	[HttpGet("{id}/tags")]
	public async Task<IActionResult> GetTags(string id)
	{
		if (await sceneService.GetSceneAsync(id) is not Contracts.Scene scene || !await CanSeeAsync(scene)) return NotFound();

		return await sceneService.GetTagsAsync(id) is IReadOnlyList<string> tags
			? Ok(tags)
			: NotFound();
	}
}
