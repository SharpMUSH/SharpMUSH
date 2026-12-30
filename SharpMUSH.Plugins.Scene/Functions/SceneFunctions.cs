using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Scene.Commands;
using SharpMUSH.Plugins.Scene.Web;

namespace SharpMUSH.Plugins.Scene.Functions;

/// <summary>
/// The <c>scene…</c> softcode functions — the Phase-5 plugin counterpart of the engine's former
/// <c>Functions</c> partial. Reads are <c>Regular</c>; writes are <c>WizardOnly|HasSideFX</c> and honour
/// the engine's <c>FunctionSideEffects</c> config. Every function resolves <c>ISceneService</c> (and, where
/// needed, <c>IMediator</c> / the config) from <c>parser.ServiceProvider</c> at call time — the supported,
/// unload-friendly plugin pattern.
/// </summary>
public static class SceneFunctions
{
	private const string SceneNotFound = "#-1 NOT FOUND";
	private const string ScenePermission = "#-1 PERMISSION";
	private const string NoSuchType = "#-1 NO SUCH POSE TYPE";
	private const string NoSuchField = "#-1 UNKNOWN TYPE FIELD";
	private const string NoSuchDetail = "#-1 NO SUCH SCENE DETAIL";
	private const string NoSuchDetailField = "#-1 UNKNOWN DETAIL FIELD";

	/// <summary>
	/// Returns true when the viewer may see this scene: a wizard or anyone holding <c>scene.manage</c> or
	/// <c>control.all</c> (the staff the package lets change any scene) always, anyone else by
	/// <see cref="SceneVisibility.CanSeeAsync"/>, the rule the REST and hub surfaces use (a scene that is not hidden
	/// with <c>scene.view</c>, and every scene to its owner and members).
	/// </summary>
	private static async ValueTask<bool> SceneVisibleToAsync(ISceneService service, Contracts.Scene scene, IMUSHCodeParser parser)
	{
		var mediator = parser.ServiceProvider.GetRequiredService<IMediator>();
		// The viewer is the ENACTOR (%#, the player asking) — not the executor. Verbs run via the WIZARD
		// Scene Logger $-commands, so keying on the executor would make every read see the logger's view;
		// keying on the enactor gives each player their own visibility (a member sees their own scene).
		var enactor = await parser.CurrentState.KnownEnactorObject(mediator);

		if (await enactor.IsWizard()
			|| await ScenePermissions.HoldsAsync(enactor, ScenePermissions.Manage, ExecutionBudget.CurrentToken)
			|| await ScenePermissions.HoldsAsync(enactor, "control.all", ExecutionBudget.CurrentToken)) return true;

		var mayRead = await ScenePermissions.AllowsAsync(enactor, ScenePermissions.View, ExecutionBudget.CurrentToken);
		return await SceneVisibility.CanSeeAsync(service, scene, enactor.Object().DBRef, mayRead);
	}

	private static async ValueTask<string> ViewerDbrefAsync(IMUSHCodeParser parser)
	{
		var mediator = parser.ServiceProvider.GetRequiredService<IMediator>();
		// The enactor (%#) is the viewer — see SceneVisibleToAsync. Used by scenelist() to scope the
		// browser to the asking player's scenes rather than the Scene Logger's.
		var enactor = await parser.CurrentState.KnownEnactorObject(mediator);
		return enactor.Object().DBRef.ToString();
	}

	/// <summary>
	/// Broadcasts a successful pose write on <c>game.scene.{id}</c>, as the <c>@scene</c> switches do, and
	/// answers the pose id. Without it a pose recorded or edited by softcode never reached a live view.
	/// </summary>
	private static async ValueTask<CallState> PublishedAsync(IMUSHCodeParser parser, string eventType, ScenePose pose)
	{
		await SceneBroadcast.PublishSceneEventAsync(parser, pose.SceneId, eventType, pose);
		return new CallState(pose.Id);
	}

	/// <summary>Guard for side-effect (write) functions: false ⇒ side effects are disabled in config.</summary>
	private static bool SideEffectsEnabled(IMUSHCodeParser parser)
		=> parser.ServiceProvider.GetRequiredService<IOptionsWrapper<SharpMUSHOptions>>()
			.CurrentValue.Function.FunctionSideEffects;

	/// <summary>
	/// scene(&lt;id&gt;[, &lt;field&gt;])
	/// Returns a field of a scene. Fields: status (default), id, public, istemp,
	/// scheduledfor, startedat, lastactivityat, posecount, owner, ownername,
	/// starter, startername, room, roomname, title, summary, details (the details it has a value for), tags (the
	/// distinct tags its poses carry), cast (the distinct names its poses were shown as), invited (the dbrefs of the
	/// players invited who have not joined), or any meta key. A detail the catalogue lists reads empty while it is unset.
	/// </summary>
	[SharpFunction(Name = "scene", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["id", "field"])]
	public static async ValueTask<CallState> Scene(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var field = args.TryGetValue("1", out var fieldArg)
			? fieldArg.Message.ToPlainText().Trim().ToLowerInvariant()
			: "status";

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		if (await service.GetSceneAsync(id) is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		if (!await SceneVisibleToAsync(service, scene, parser))
		{
			return new CallState(ScenePermission);
		}

		return field switch
		{
			"status" => new CallState(scene.Status),
			"joinpolicy" => new CallState(scene.Meta.GetValueOrDefault("joinpolicy", "open")),
			"playercap" => new CallState(scene.Meta.GetValueOrDefault("playercap", "0")),
			"id" => new CallState(scene.Id),
			"public" => new CallState(scene.IsPublic ? "1" : "0"),
			"hidden" => new CallState(scene.IsHidden ? "1" : "0"),
			"istemp" => new CallState(scene.IsTempRoom ? "1" : "0"),
			"scheduledfor" => new CallState(scene.ScheduledFor?.ToString() ?? string.Empty),
			"startedat" => new CallState(scene.StartedAt.ToString()),
			"lastactivityat" => new CallState(scene.LastActivityAt.ToString()),
			"posecount" => new CallState(scene.PoseCount.ToString()),
			"owner" => new CallState(scene.OwnerDbref ?? string.Empty),
			"ownername" => new CallState(scene.OwnerName),
			"starter" => new CallState(scene.StarterDbref ?? string.Empty),
			"startername" => new CallState(scene.StarterName),
			// Objid, unlike owner/starter above: a stored room reference keeps its creation stamp so a
			// recycled dbref cannot match it. Compare it against objid(loc(...)), since loc() answers
			// with the bare dbref. owner/starter stay bare because the scene package's FUN`OWNS
			// compares them against %#, which is the short form.
			"room" => new CallState(await SceneLocate.ObjIdOrSelfAsync(parser, scene.RoomDbref)),
			"roomname" => new CallState(scene.RoomName),
			"details" => new CallState(string.Join(" ", DetailKeys(scene, await SceneLogger.DetailsAsync(parser.ServiceProvider)))),
			"tags" => new CallState(await service.GetTagsAsync(id) is IReadOnlyList<string> tags ? string.Join(" ", tags) : string.Empty),
			"cast" => new CallState(await service.GetCastAsync(id) is IReadOnlyList<string> cast ? string.Join(" ", cast) : string.Empty),
			"invited" => new CallState(await service.GetInvitationsAsync(id) is IReadOnlyList<SceneInvitation> invited
				? string.Join(" ", invited.Select(i => i.PlayerDbref))
				: string.Empty),
			_ when scene.Meta.TryGetValue(field, out var metaVal) => new CallState(metaVal),
			// A detail the game lists reads empty until it is set, as an attribute does.
			_ => (await SceneLogger.DetailsAsync(parser.ServiceProvider)).Details.Any(d => d.Key == field)
				? CallState.Empty
				: new CallState("#-1 UNKNOWN SCENE FIELD"),
		};
	}

	/// <summary>
	/// The details <paramref name="scene"/> has a value for: the catalogue's in its order, then any other key a player
	/// set, by name. A built-in field kept in the bag (the title, the pitch) is not a detail, and neither is one the
	/// catalogue keeps hidden: scene(&lt;id&gt;,&lt;key&gt;) still reads it.
	/// </summary>
	internal static IEnumerable<string> DetailKeys(Contracts.Scene scene, SceneDetailCatalogue catalogue)
	{
		var hidden = catalogue.Details.Where(d => d.Hidden).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
		var set = scene.Meta.Where(m => !string.IsNullOrWhiteSpace(m.Value) && SceneDetails.Normalize(m.Key) is string && !hidden.Contains(m.Key))
			.Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
		var listed = catalogue.Details.Select(d => d.Key).Where(set.Contains).ToList();
		return listed.Concat(set.Except(listed).Order(StringComparer.Ordinal));
	}

	/// <summary>
	/// scenelist([&lt;filter&gt;][, &lt;arg&gt;][, &lt;arg&gt;])
	/// Returns a space-separated list of scene ids the reader may see, at most 50, the most recent. Filter: active |
	/// finished | recent | scheduled | upcoming | room | mine | shared (default recent). upcoming is scheduled without the
	/// scenes that never started and are more than an hour past their time. What follows the filter depends on it:
	/// <list type="bullet">
	/// <item>active, finished, scheduled, upcoming: &lt;from&gt;, &lt;to&gt;, UTC-millis bounds that window the list.</item>
	/// <item>room: &lt;room&gt; (here when omitted), every active scene in it, latest activity first.</item>
	/// <item>mine: &lt;player&gt;, whose scenes rather than the reader's, every one of them.</item>
	/// <item>shared: &lt;player&gt;[, &lt;other&gt;], the scenes both belong to (the reader and &lt;player&gt; when
	/// there is one name), found among the first one's newest 200.</item>
	/// </list>
	/// </summary>
	[SharpFunction(Name = "scenelist", MinArgs = 0, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["filter", "arg", "arg"])]
	public static async ValueTask<CallState> SceneList(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var filter = args.TryGetValue("0", out var filterArg)
			? filterArg.Message.ToPlainText().Trim().ToLowerInvariant()
			: "recent";
		if (filter.Length == 0)
		{
			filter = "recent";
		}

		var first = args.TryGetValue("1", out var firstArg) ? firstArg.Message.ToPlainText().Trim() : string.Empty;
		var second = args.TryGetValue("2", out var secondArg) ? secondArg.Message.ToPlainText().Trim() : string.Empty;
		return filter switch
		{
			"room" => await VisibleAsync(parser, await ServiceOf(parser).ListActiveScenesInRoomAsync(
				await SceneLocate.ObjectOrSelf(parser, first.Length == 0 ? "here" : first))),
			"mine" => await MineAsync(parser, first),
			"shared" => await SharedAsync(parser, first, second),
			_ => await WindowedAsync(parser, filter, first, second),
		};
	}

	/// <summary>scenelist(&lt;filter&gt;, &lt;from&gt;, &lt;to&gt;): the filter's 50 most recent, inside the window when one is given.</summary>
	private static async ValueTask<CallState> WindowedAsync(IMUSHCodeParser parser, string filter, string fromText, string toText)
	{
		long? from = null, to = null;
		if (fromText.Length > 0)
		{
			if (!long.TryParse(fromText, out var parsed)) return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "SCENELIST"));
			from = parsed;
		}

		if (toText.Length > 0)
		{
			if (!long.TryParse(toText, out var parsed)) return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "SCENELIST"));
			to = parsed;
		}

		return await VisibleAsync(parser, await ServiceOf(parser).ListScenesAsync(filter, await ViewerDbrefAsync(parser), from, to));
	}

	/// <summary>scenelist(mine[, &lt;player&gt;]): the reader's 50 most recent, or every scene of the player's.</summary>
	private static async ValueTask<CallState> MineAsync(IMUSHCodeParser parser, string player)
	{
		if (player.Length == 0)
		{
			return await VisibleAsync(parser, await ServiceOf(parser).ListScenesAsync("mine", await ViewerDbrefAsync(parser)));
		}

		// A player's whole history, which a timeline is drawn from, not the 50 most recent.
		return await MemberAsync(parser, player) is { } member
			? await VisibleAsync(parser, await ServiceOf(parser).ListScenesAsync("mine", member, count: int.MaxValue))
			: new CallState(ErrorMessages.Returns.NoSuchPlayer);
	}

	/// <summary>scenelist(shared, &lt;player&gt;[, &lt;other&gt;]): the scenes both belong to, from the first one's newest 200.</summary>
	private static async ValueTask<CallState> SharedAsync(IMUSHCodeParser parser, string player, string other)
	{
		var (firstName, secondName) = other.Length == 0 ? (string.Empty, player) : (player, other);
		var first = firstName.Length == 0 ? await ViewerDbrefAsync(parser) : await MemberAsync(parser, firstName);
		if (first is null || await MemberAsync(parser, secondName) is not { } second)
		{
			return new CallState(ErrorMessages.Returns.NoSuchPlayer);
		}

		var service = ServiceOf(parser);
		var both = new List<Contracts.Scene>();
		foreach (var scene in await service.ListScenesAsync("mine", first, count: SharedScanLimit))
		{
			if (await service.GetMemberAsync(scene.Id, second) is SceneMember)
			{
				both.Add(scene);
			}
		}

		return await VisibleAsync(parser, both);
	}

	/// <summary>How many of the first player's scenes scenelist(shared) reads, newest first.</summary>
	private const int SharedScanLimit = 200;

	private static ISceneService ServiceOf(IMUSHCodeParser parser) => parser.ServiceProvider.GetRequiredService<ISceneService>();

	/// <summary>The objid of the player <paramref name="name"/> names, or null when it names none.</summary>
	private static async ValueTask<string?> MemberAsync(IMUSHCodeParser parser, string name)
		=> name.Length == 0 ? null : await SceneLocate.ObjIdAsync(parser, await SceneLocate.PlayerAsync(parser, name));

	/// <summary>The ids of the scenes in <paramref name="scenes"/> the reader may see.</summary>
	private static async ValueTask<CallState> VisibleAsync(IMUSHCodeParser parser, IReadOnlyList<Contracts.Scene> scenes)
	{
		var service = ServiceOf(parser);
		// Every other read function gates on SceneVisibleToAsync, so a private scene answers
		// #-1 PERMISSION — but the storage's `active`/`finished`/`recent`/`scheduled` filters carry no
		// visibility clause at all, so an ungated listing handed any player the id of every private
		// scene in the game and let them count them. Ids are cheap to try; filter the listing through
		// the same predicate the field reads use, so what a player can list is exactly what they can read.
		var visible = new List<string>(scenes.Count);
		foreach (var scene in scenes)
		{
			if (await SceneVisibleToAsync(service, scene, parser))
			{
				visible.Add(scene.Id);
			}
		}

		return new CallState(string.Join(" ", visible));
	}

	/// <summary>
	/// scenewhere(&lt;roomDbref&gt;[, &lt;player&gt;])
	/// Returns the id of the room's most recently active scene, or #-1 NOT FOUND. With a player, the active scene
	/// in the room that player is focused on comes first.
	/// </summary>
	[SharpFunction(Name = "scenewhere", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["roomDbref", "player"])]
	public static async ValueTask<CallState> SceneWhere(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var roomArg = args[0].Message.ToPlainText().Trim();
		var room = await SceneLocate.ObjectOrSelf(parser, roomArg);
		var playerArg = args.TryGetValue("1", out var second) ? second.Message.ToPlainText().Trim() : string.Empty;
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var found = playerArg.Length == 0
			? await service.GetActiveSceneInRoomAsync(room)
			: await SceneLocate.PlayerAsync(parser, playerArg) is { } player
				? await SceneInRoom.ForPlayerAsync(service, room, player)
				: new NotFound();
		if (found is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		if (!await SceneVisibleToAsync(service, scene, parser))
		{
			return new CallState(ScenePermission);
		}

		return new CallState(scene.Id);
	}

	/// <summary>
	/// sceneposes(&lt;id&gt;[, &lt;authorDbref&gt;][, &lt;count&gt;][, &lt;types&gt;])
	/// Returns a space-separated list of pose ids in pose order, optionally
	/// filtered to one author and to some pose types, and limited to the last &lt;count&gt; of those.
	/// </summary>
	[SharpFunction(Name = "sceneposes", MinArgs = 1, MaxArgs = 4,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["scene", "authorDbref", "count", "types"])]
	public static async ValueTask<CallState> ScenePoses(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();

		string? author = null;
		if (args.TryGetValue("1", out var authorArg))
		{
			var authorText = authorArg.Message.ToPlainText().Trim();
			if (authorText.Length > 0)
			{
				author = await SceneLocate.PlayerOrSelf(parser, authorText);
			}
		}

		int? count = null;
		if (args.TryGetValue("2", out var countArg))
		{
			var countText = countArg.Message.ToPlainText().Trim();
			if (countText.Length > 0)
			{
				if (!int.TryParse(countText, out var parsedCount) || parsedCount < 1)
				{
					return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "SCENEPOSES"));
				}
				count = parsedCount;
			}
		}

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		if (await service.GetSceneAsync(id) is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		if (!await SceneVisibleToAsync(service, scene, parser))
		{
			return new CallState(ScenePermission);
		}

		var types = args.TryGetValue("3", out var typesArg)
			? typesArg.Message.ToPlainText().Split(' ', StringSplitOptions.RemoveEmptyEntries)
			: [];

		// The count is of the poses that are left, so with types it is taken after them.
		if (await service.GetPosesAsync(id, author, types.Length == 0 ? count : null) is not IReadOnlyList<ScenePose> poses)
		{
			return new CallState(SceneNotFound);
		}

		var chosen = types.Length == 0
			? poses
			: poses.Where(pose => types.Contains(pose.Type, StringComparer.OrdinalIgnoreCase)).TakeLast(count ?? int.MaxValue);
		return new CallState(string.Join(" ", chosen.Select(p => p.Id)));
	}

	/// <summary>
	/// scenepose(&lt;scene&gt;, &lt;poseId&gt;[, &lt;field&gt;])
	/// Returns a field of a pose; an empty &lt;scene&gt; finds the pose by its id alone. Fields: content (default), markup, id, scene,
	/// author, authorname, showas, origin, originname, source, tags, createdat,
	/// deleted, editcount, edits (its version ids, oldest first), lasteditedat, lasteditor, lasteditorname, or any meta key.
	/// <para><c>content</c> is the pose as it was written, colours, boxes and pictures included, so a
	/// recall prints it the way the room saw it and lays it out again at the reader's width;
	/// <c>markup</c> is the same pose serialised.</para>
	/// </summary>
	[SharpFunction(Name = "scenepose", MinArgs = 2, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["scene", "poseId", "field"])]
	public static async ValueTask<CallState> ScenePoseFn(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var sceneId = args["0"].Message.ToPlainText().Trim();
		var poseId = args["1"].Message.ToPlainText().Trim();
		var field = args.TryGetValue("2", out var fieldArg)
			? fieldArg.Message.ToPlainText().Trim().ToLowerInvariant()
			: "content";

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		// An empty scene looks the pose up by its id alone, in whatever scene it is. The scene is still checked
		// for visibility before any field is read.
		if (sceneId.Length == 0 && await service.GetPoseAsync(poseId) is ScenePose located)
		{
			sceneId = located.SceneId;
		}

		if (await service.GetSceneAsync(sceneId) is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		if (!await SceneVisibleToAsync(service, scene, parser))
		{
			return new CallState(ScenePermission);
		}

		if (await service.GetPoseAsync(poseId) is not ScenePose pose || pose.SceneId != sceneId)
		{
			return new CallState(SceneNotFound);
		}

		if (field == "edits")
		{
			return await service.GetPoseEditsAsync(poseId) is IReadOnlyList<ScenePoseEdit> edits
				? new CallState(string.Join(" ", edits.Select(e => e.Id)))
				: new CallState(SceneNotFound);
		}

		return field switch
		{
			"content" => new CallState(Written(pose)),
			"markup" => new CallState(pose.Markup),
			"id" => new CallState(pose.Id),
			"scene" => new CallState(pose.SceneId),
			"author" => new CallState(pose.AuthorDbref ?? string.Empty),
			"authorname" => new CallState(pose.AuthorName),
			"showas" => new CallState(pose.ShowAsName),
			"origin" => new CallState(pose.OriginDbref ?? string.Empty),
			"originname" => new CallState(pose.OriginName),
			"source" => new CallState(pose.Source),
			"type" => new CallState(pose.Type),
			"tags" => new CallState(string.Join(" ", pose.Tags)),
			"createdat" => new CallState(pose.CreatedAt.ToString()),
			"deleted" => new CallState(pose.IsDeleted ? "1" : "0"),
			"editcount" => new CallState(pose.EditCount.ToString()),
			"lasteditedat" => new CallState(pose.LastEditedAt?.ToString() ?? string.Empty),
			"lasteditor" => new CallState(pose.LastEditorDbref ?? string.Empty),
			"lasteditorname" => new CallState(pose.LastEditorName ?? string.Empty),
			_ => new CallState(pose.Meta.TryGetValue(field, out var metaVal)
				? metaVal
				: "#-1 UNKNOWN POSE FIELD"),
		};
	}

	/// <summary>The pose as styled text: its stored markup, or its plain text when that is not markup.</summary>
	private static MString Written(ScenePose pose)
	{
		if (pose.Markup.Length == 0) return MarkupText.Plain(pose.Content);
		try
		{
			return MarkupTextSerializer.Deserialize(pose.Markup);
		}
		catch (System.Text.Json.JsonException)
		{
			return MarkupText.Plain(pose.Content);
		}
	}

	/// <summary>
	/// scenemembers(&lt;scene&gt;[, &lt;role&gt;])
	/// Returns a space-separated list of member dbrefs, optionally filtered to one role.
	/// </summary>
	[SharpFunction(Name = "scenemembers", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["scene", "role"])]
	public static async ValueTask<CallState> SceneMembers(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		string? role = null;
		if (args.TryGetValue("1", out var roleArg))
		{
			var roleText = roleArg.Message.ToPlainText().Trim();
			if (roleText.Length > 0)
			{
				role = roleText;
			}
		}

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		if (await service.GetSceneAsync(id) is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		if (!await SceneVisibleToAsync(service, scene, parser))
		{
			return new CallState(ScenePermission);
		}

		if (await service.GetMembersAsync(id, role) is not IReadOnlyList<SceneMember> members)
		{
			return new CallState(SceneNotFound);
		}

		return new CallState(string.Join(" ", members.Select(m => m.MemberDbref ?? m.MemberName)));
	}

	/// <summary>
	/// scenemember(&lt;scene&gt;, &lt;player&gt;[, &lt;field&gt;])
	/// Returns a field of a player's membership. Fields: role (default), showas,
	/// current, grantedat, name.
	/// </summary>
	[SharpFunction(Name = "scenemember", MinArgs = 2, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["scene", "player", "field"])]
	public static async ValueTask<CallState> SceneMemberFn(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var playerArg = args["1"].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, playerArg);
		var field = args.TryGetValue("2", out var fieldArg)
			? fieldArg.Message.ToPlainText().Trim().ToLowerInvariant()
			: "role";

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		if (await service.GetSceneAsync(id) is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		if (!await SceneVisibleToAsync(service, scene, parser))
		{
			return new CallState(ScenePermission);
		}

		if (await service.GetMemberAsync(id, player) is not SceneMember member)
		{
			return new CallState(SceneNotFound);
		}

		return field switch
		{
			"role" => new CallState(member.Role),
			"showas" => new CallState(member.ShowAs),
			"current" => new CallState(member.IsCurrent ? "1" : "0"),
			"grantedat" => new CallState(member.GrantedAt.ToString()),
			"name" => new CallState(member.MemberName),
			_ => new CallState("#-1 UNKNOWN MEMBER FIELD"),
		};
	}

	/// <summary>
	/// scenefocus(&lt;player&gt;)
	/// Returns the id of the player's currently-focused scene, or #-1 NOT FOUND.
	/// </summary>
	[SharpFunction(Name = "scenefocus", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["player"])]
	public static async ValueTask<CallState> SceneFocus(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var playerArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, playerArg);
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		if (await service.GetCurrentSceneAsync(player) is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		if (!await SceneVisibleToAsync(service, scene, parser))
		{
			return new CallState(ScenePermission);
		}

		return new CallState(scene.Id);
	}

	/// <summary>
	/// scenetype([&lt;key&gt;[, &lt;field&gt;[, &lt;json&gt;]]])
	/// With no key, the pose types the Scene Logger defines, in their order, as a space-separated list of keys.
	/// Otherwise one field of a pose type: label (the default), presentation, tone, icon, hidden (where a reader who has
	/// not chosen starts with it hidden: <c>reading</c>, <c>playing</c>, both or empty) or order. The field
	/// <c>check</c> is empty when &lt;json&gt; would read as pose type &lt;key&gt;, and otherwise <c>#-1</c> and the
	/// reason, as <c>@scene/types</c> would give it: how the scene package refuses a bad edit before writing it.
	/// </summary>
	[SharpFunction(Name = "scenetype", MinArgs = 0, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["key", "field", "json"])]
	public static async ValueTask<CallState> SceneType(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var key = args.TryGetValue("0", out var keyArg) ? keyArg.Message.ToPlainText().Trim() : string.Empty;
		var field = args.TryGetValue("1", out var fieldArg)
			? fieldArg.Message.ToPlainText().Trim().ToLowerInvariant()
			: "label";

		if (field == "check")
		{
			var json = args.TryGetValue("2", out var jsonArg) ? jsonArg.Message.ToPlainText() : string.Empty;
			return PoseTypes.Read(key, json) switch
			{
				PoseType => CallState.Empty,
				Error<string> error => new CallState($"#-1 {error.Value}"),
			};
		}

		var catalogue = await SceneLogger.CatalogueAsync(parser.ServiceProvider);
		if (key.Length == 0)
		{
			return new CallState(string.Join(" ", catalogue.Types.Select(t => t.Key)));
		}

		var lowered = key.ToLowerInvariant();
		if (catalogue.Types.FirstOrDefault(t => t.Key == lowered) is not { } type)
		{
			return new CallState(NoSuchType);
		}

		return new CallState(field switch
		{
			"label" => type.Label,
			"presentation" => type.Presentation,
			"tone" => type.Tone,
			"icon" => type.Icon,
			"hidden" => string.Join(" ", type.HiddenContexts),
			"order" => type.Order.ToString(System.Globalization.CultureInfo.InvariantCulture),
			_ => NoSuchField,
		});
	}

	/// <summary>
	/// scenedetail([&lt;key&gt;[, &lt;field&gt;[, &lt;value&gt;]]])
	/// With no key, the scene details the Scene Logger defines, in their order, as a space-separated list of keys.
	/// Otherwise one field of a scene detail: label (the default), hint, choices (split by |), many, listed, tone,
	/// order, hidden or sort. Two fields take a third argument and need no listed key:
	/// <list type="bullet">
	/// <item><c>check</c> is empty when &lt;value&gt; would read as the JSON of detail &lt;key&gt;; otherwise <c>#-1</c>
	/// and the reason. How the scene package refuses a bad catalogue edit before writing it.</item>
	/// <item><c>value</c> is &lt;value&gt; as detail &lt;key&gt; keeps it: trimmed, several values joined by |, each
	/// written as its choice is. A key the catalogue does not list keeps the value trimmed. <c>#-1</c> and the reason
	/// for a key that can't be a detail or a value the detail does not allow.</item>
	/// </list>
	/// </summary>
	[SharpFunction(Name = "scenedetail", MinArgs = 0, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["key", "field", "value"])]
	public static async ValueTask<CallState> SceneDetailFn(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var key = args.TryGetValue("0", out var keyArg) ? keyArg.Message.ToPlainText() : string.Empty;
		var field = args.TryGetValue("1", out var fieldArg)
			? fieldArg.Message.ToPlainText().Trim().ToLowerInvariant()
			: "label";
		var value = args.TryGetValue("2", out var valueArg) ? valueArg.Message.ToPlainText() : string.Empty;

		switch (field)
		{
			case "check":
				return SceneDetails.Read(key.Trim(), value) switch
				{
					SceneDetail => CallState.Empty,
					Error<string> error => new CallState($"#-1 {error.Value}"),
				};
			case "value":
				return SceneDetails.Normalize(key) switch
				{
					string normal => await KeptValueAsync(parser, normal, value),
					Error<string> error => new CallState($"#-1 {error.Value}"),
				};
		}

		var catalogue = await SceneLogger.DetailsAsync(parser.ServiceProvider);
		var lowered = key.Trim().ToLowerInvariant();
		if (lowered.Length == 0)
		{
			return new CallState(string.Join(" ", catalogue.Details.Select(d => d.Key)));
		}

		if (catalogue.Details.FirstOrDefault(d => d.Key == lowered) is not { } detail)
		{
			return new CallState(NoSuchDetail);
		}

		return new CallState(field switch
		{
			"label" => detail.Label,
			"hint" => detail.Hint,
			"choices" => string.Join(SceneDetails.Separator, detail.Choices),
			"many" => detail.Many ? "1" : "0",
			"listed" => detail.Listed ? "1" : "0",
			"tone" => detail.Tone,
			"order" => detail.Order.ToString(System.Globalization.CultureInfo.InvariantCulture),
			"hidden" => detail.Hidden ? "1" : "0",
			"sort" => detail.Sort,
			_ => NoSuchDetailField,
		});
	}

	private static async ValueTask<CallState> KeptValueAsync(IMUSHCodeParser parser, string key, string value)
	{
		var catalogue = await SceneLogger.DetailsAsync(parser.ServiceProvider);
		var accepted = catalogue.Details.FirstOrDefault(d => d.Key == key) is { } detail
			? SceneDetails.Accept(detail, value)
			: value.Trim();
		return accepted switch
		{
			string kept => new CallState(kept),
			Error<string> error => new CallState($"#-1 {error.Value}"),
		};
	}

	/// <summary>
	/// scenecreate(&lt;room&gt;, &lt;owner&gt;[, &lt;title&gt;[, &lt;pitch&gt;[, &lt;scheduledfor&gt;[, &lt;public&gt;[, &lt;joinpolicy&gt;]]]]])
	/// Creates a scene; returns the new scene id. Privacy and join policy are stored with it, so a hidden
	/// scene is never visible, even for a moment.
	/// </summary>
	[SharpFunction(Name = "scenecreate", MinArgs = 2, MaxArgs = 7,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["room", "owner", "title", "pitch", "scheduledfor", "public", "joinpolicy"])]
	public static async ValueTask<CallState> SceneCreate(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var room = await SceneLocate.ObjectOrSelf(parser, args["0"].Message.ToPlainText().Trim());
		var owner = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var title = args.TryGetValue("2", out var titleArg)
			? titleArg.Message.ToPlainText()
			: string.Empty;

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var pitch = args.TryGetValue("3", out var pitchArg) ? pitchArg.Message.ToPlainText() : "";
		long? scheduled = null;
		if (args.TryGetValue("4", out var scheduledArg) && scheduledArg.Message.ToPlainText().Trim().Length > 0)
		{
			if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(pitch)
				|| !long.TryParse(scheduledArg.Message.ToPlainText(), out var when) || when <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
				return new CallState("#-1 A scheduled scene needs a title, pitch and future UTC millisecond time.");
			scheduled = when;
		}
		// Read as sceneset() reads public: empty keeps the default, public.
		var isPublic = !args.TryGetValue("5", out var publicArg)
			|| publicArg.Message.ToPlainText().Trim().ToLowerInvariant() is "" or "1" or "true" or "yes" or "on";
		var joinPolicy = args.TryGetValue("6", out var policyArg) ? policyArg.Message.ToPlainText().Trim().ToLowerInvariant() : "";
		if (joinPolicy is not ("" or "open" or "invite-only"))
			return new CallState("#-1 A new scene's join policy is open or invite-only.");
		var scene = await service.CreateSceneAsync(room, owner, title, pitch, scheduled, isPublic, joinPolicy is "" ? null : joinPolicy);
		await SceneStatusEvent.CreatedAsync(parser, scene);
		return new CallState(scene.Id);
	}

	/// <summary>Saves a pending invitation without adding the player to the scene; wizard-only package primitive.</summary>
	[SharpFunction(Name = "sceneinvite", MinArgs = 2, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "player"])]
	public static async ValueTask<CallState> SceneInvite(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser)) return new CallState(ErrorMessages.Returns.NoSideFx);
		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		return await service.InvitePlayerAsync(id, player) switch
		{
			None => new CallState(id),
			Error<string> error => new CallState($"#-1 {error.Value}"),
			_ => new CallState(SceneNotFound)
		};
	}

	/// <summary>Withdraws a player's pending invitation; wizard-only package primitive.</summary>
	[SharpFunction(Name = "sceneuninvite", MinArgs = 2, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "player"])]
	public static async ValueTask<CallState> SceneUninvite(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser)) return new CallState(ErrorMessages.Returns.NoSideFx);
		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		switch (await service.UninvitePlayerAsync(id, player))
		{
			case None:
				// Withdrawing can remove a seatless membership (an RSVP), which the room's cast shows.
				await SceneRoomRefresh.AfterMembershipAsync(parser, service, id);
				return new CallState(id);
			case Error<string> error:
				return new CallState($"#-1 {error.Value}");
			default:
				return new CallState(SceneNotFound);
		}
	}

	/// <summary>Accepts a player under the scene joining policy; returns the scene id or an error.</summary>
	[SharpFunction(Name = "scenejoin", MinArgs = 2, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "player"])]
	public static async ValueTask<CallState> SceneJoin(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser)) return new CallState(ErrorMessages.Returns.NoSideFx);
		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var result = await service.JoinSceneAsync(id, player);
		if (result is SceneMember)
		{
			await SceneRoomRefresh.AfterMembershipAsync(parser, service, id);
			return new CallState(id);
		}
		return result switch
		{
			Error<string> error => new CallState($"#-1 {error.Value}"),
			_ => new CallState(SceneNotFound)
		};
	}

	/// <summary>
	/// sceneset(&lt;id&gt;, &lt;key&gt;, &lt;value&gt;)
	/// Sets one scene metadata key; returns the scene id on success.
	/// </summary>
	[SharpFunction(Name = "sceneset", MinArgs = 3, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "key", "value"])]
	public static async ValueTask<CallState> SceneSet(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var key = args["1"].Message.ToPlainText().Trim();
		var value = args["2"].Message.ToPlainText();

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var roomBefore = await SceneRoomRefresh.RoomOfAsync(service, id);
		var statusBefore = SceneStatusEvent.IsStatus(key) ? await SceneStatusEvent.StatusOfAsync(service, id) : string.Empty;
		var valueBefore = await SceneChangeEvent.ValueBeforeAsync(service, id, key);
		var result = await service.SetSceneMetaAsync(id, key, value);
		if (result is Error<string> refused)
		{
			return new CallState($"#-1 {refused.Value}");
		}

		if (result is not Contracts.Scene scene)
		{
			return new CallState(SceneNotFound);
		}

		SceneActivity.AfterSet(parser, key, statusBefore, scene);
		await SceneRoomRefresh.AfterSetAsync(parser, key, roomBefore, scene);
		await SceneStatusEvent.AfterSetAsync(parser, key, statusBefore, scene);
		await SceneChangeEvent.AfterSetAsync(parser, key, valueBefore, scene);
		return new CallState(scene.Id);
	}

	/// <summary>
	/// sceneaddpose(&lt;id&gt;, &lt;author&gt;, &lt;showas&gt;, &lt;origin&gt;, &lt;type&gt;, &lt;source&gt;, &lt;tags&gt;, &lt;content&gt;)
	/// Appends a pose to the scene; returns the new pose id. Tags is a single
	/// space-separated argument; content is the last argument.
	/// </summary>
	[SharpFunction(Name = "sceneaddpose", MinArgs = 8, MaxArgs = 8,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "author", "showas", "origin", "type", "source", "tags", "content"])]
	public static async ValueTask<CallState> SceneAddPose(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var author = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var showAs = args["2"].Message.ToPlainText();
		var origin = await SceneLocate.ObjectOrSelf(parser, args["3"].Message.ToPlainText().Trim());
		var type = args["4"].Message.ToPlainText();
		var source = args["5"].Message.ToPlainText();
		var tagsText = args["6"].Message.ToPlainText().Trim();
		var content = MarkupTextSerializer.Serialize(args["7"].Message);

		var tags = tagsText.Length == 0
			? Array.Empty<string>()
			: tagsText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var result = await service.AddPoseAsync(id, author, showAs, origin, type, source, tags, content);

		return result switch
		{
			ScenePose pose => await PublishedAsync(parser, "pose", pose),
			NotFound => new CallState(SceneNotFound),
			Error<string> error => new CallState($"#-1 {error.Value}"),
		};
	}

	/// <summary>
	/// scenesetpose(&lt;poseId&gt;, &lt;key&gt;, &lt;value&gt;)
	/// Sets one pose metadata key; returns the pose id on success.
	/// </summary>
	[SharpFunction(Name = "scenesetpose", MinArgs = 3, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["poseId", "key", "value"])]
	public static async ValueTask<CallState> SceneSetPose(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var poseId = args["0"].Message.ToPlainText().Trim();
		var key = args["1"].Message.ToPlainText().Trim();
		var value = args["2"].Message.ToPlainText();

		if (key.Equals("type", StringComparison.OrdinalIgnoreCase) && PoseTypes.Normalize(value) is Error<string> invalid)
		{
			return new CallState($"#-1 {invalid.Value}");
		}

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		return await service.SetPoseMetaAsync(poseId, key, value) is ScenePose pose
			? new CallState(pose.Id)
			: new CallState(SceneNotFound);
	}

	/// <summary>
	/// sceneeditpose(&lt;poseId&gt;, &lt;editor&gt;, &lt;content&gt;)
	/// Edits a pose's content (appends a new version); returns the pose id on success.
	/// </summary>
	[SharpFunction(Name = "sceneeditpose", MinArgs = 3, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["poseId", "editor", "content"])]
	public static async ValueTask<CallState> SceneEditPose(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var poseId = args["0"].Message.ToPlainText().Trim();
		var editor = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var content = MarkupTextSerializer.Serialize(args["2"].Message);

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		return await service.EditPoseAsync(poseId, editor, content) switch
		{
			ScenePose pose => await PublishedAsync(parser, "edit", pose),
			Error<string> error => new CallState("#-1 " + error.Value),
			_ => new CallState(SceneNotFound)
		};
	}

	/// <summary>
	/// sceneundo(&lt;poseId&gt;)
	/// Moves a pose's current-edit pointer to the previous version; returns the pose id.
	/// </summary>
	[SharpFunction(Name = "sceneundo", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["poseId"])]
	public static async ValueTask<CallState> SceneUndo(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var poseId = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var result = await service.UndoPoseAsync(poseId);

		return result switch
		{
			ScenePose pose => await PublishedAsync(parser, "edit", pose),
			NotFound => new CallState(SceneNotFound),
			Error<string> error => new CallState(error.Value),
		};
	}

	/// <summary>
	/// sceneredo(&lt;poseId&gt;)
	/// Moves a pose's current-edit pointer to the next version; returns the pose id.
	/// </summary>
	[SharpFunction(Name = "sceneredo", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["poseId"])]
	public static async ValueTask<CallState> SceneRedo(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var poseId = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var result = await service.RedoPoseAsync(poseId);

		return result switch
		{
			ScenePose pose => await PublishedAsync(parser, "edit", pose),
			NotFound => new CallState(SceneNotFound),
			Error<string> error => new CallState(error.Value),
		};
	}

	/// <summary>
	/// scenemovepose(&lt;poseId&gt;, &lt;after&gt;)
	/// Re-links a pose to follow &lt;after&gt; in the pose chain (empty after = front);
	/// returns the pose id on success.
	/// </summary>
	[SharpFunction(Name = "scenemovepose", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["poseId", "after"])]
	public static async ValueTask<CallState> SceneMovePose(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var poseId = args["0"].Message.ToPlainText().Trim();
		var after = args.TryGetValue("1", out var afterArg)
			? afterArg.Message.ToPlainText().Trim()
			: string.Empty;

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var result = await service.MovePoseAsync(poseId, after);

		return result switch
		{
			ScenePose pose => await PublishedAsync(parser, "move", pose),
			NotFound => new CallState(SceneNotFound),
			Error<string> error => new CallState(error.Value),
		};
	}

	/// <summary>
	/// scenedelpose(&lt;poseId&gt;)
	/// Soft-deletes a pose; returns the pose id on success.
	/// </summary>
	[SharpFunction(Name = "scenedelpose", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["poseId"])]
	public static async ValueTask<CallState> SceneDelPose(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var poseId = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();
		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		return await service.DeletePoseAsync(poseId) is ScenePose pose
			? await PublishedAsync(parser, "delete", pose)
			: new CallState(SceneNotFound);
	}

	/// <summary>
	/// sceneaddmember(&lt;id&gt;, &lt;player&gt;, &lt;role&gt;)
	/// Adds or updates a member; returns the player's member dbref on success.
	/// </summary>
	[SharpFunction(Name = "sceneaddmember", MinArgs = 3, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "player", "role"])]
	public static async ValueTask<CallState> SceneAddMember(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var role = args["2"].Message.ToPlainText().Trim();

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var result = await service.AddMemberAsync(id, player, role);
		if (result is Error<string> refused)
		{
			return new CallState($"#-1 {refused.Value}");
		}

		if (result is not SceneMember member)
		{
			return new CallState(SceneNotFound);
		}

		await SceneRoomRefresh.AfterMembershipAsync(parser, service, id);
		return new CallState(member.MemberDbref ?? member.MemberName);
	}

	/// <summary>
	/// sceneunmember(&lt;id&gt;, &lt;player&gt;)
	/// Removes all of a player's membership to a scene; returns the scene id on success.
	/// </summary>
	[SharpFunction(Name = "sceneunmember", MinArgs = 2, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "player"])]
	public static async ValueTask<CallState> SceneUnMember(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		if (await service.RemoveMemberAsync(id, player) is NotFound)
		{
			return new CallState(SceneNotFound);
		}

		await SceneRoomRefresh.AfterMembershipAsync(parser, service, id);
		return new CallState(id);
	}

	/// <summary>
	/// scenesetfocus(&lt;player&gt;[, &lt;id&gt;])
	/// Sets the player's focused scene (empty id clears focus); returns the id (or
	/// empty when cleared) on success.
	/// </summary>
	[SharpFunction(Name = "scenesetfocus", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["player", "id"])]
	public static async ValueTask<CallState> SceneSetFocus(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var player = await SceneLocate.PlayerOrSelf(parser, args["0"].Message.ToPlainText().Trim());
		var id = args.TryGetValue("1", out var idArg)
			? idArg.Message.ToPlainText().Trim()
			: string.Empty;

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var focusBefore = await SceneRoomRefresh.FocusOfAsync(service, player);
		if (await service.SetFocusAsync(player, id) is NotFound)
		{
			return new CallState(SceneNotFound);
		}

		await SceneRoomRefresh.AfterFocusAsync(parser, service, player, focusBefore,
			await SceneRoomRefresh.FocusOfAsync(service, player));
		return new CallState(id);
	}

	/// <summary>
	/// sceneshowas(&lt;id&gt;, &lt;player&gt;, &lt;name&gt;)
	/// Sets the player's per-scene display persona; returns the new persona on success.
	/// </summary>
	[SharpFunction(Name = "sceneshowas", MinArgs = 3, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["id", "player", "name"])]
	public static async ValueTask<CallState> SceneShowAs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var id = args["0"].Message.ToPlainText().Trim();
		var player = await SceneLocate.PlayerOrSelf(parser, args["1"].Message.ToPlainText().Trim());
		var name = args["2"].Message.ToPlainText();

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();
		return await service.SetShowAsAsync(id, player, name) is SceneMember member
			? new CallState(member.ShowAs)
			: new CallState(SceneNotFound);
	}

	/// <summary>
	/// sceneplot(&lt;op&gt;, &lt;plot&gt;[, &lt;id&gt;])
	/// Manages plots. op: create/update (plot = "title|description|owner",
	/// id = existing plot id when updating), link/unlink (plot = plot id, id =
	/// scene id). Returns the plot id.
	/// </summary>
	[SharpFunction(Name = "sceneplot", MinArgs = 2, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.WizardOnly | FunctionFlags.HasSideFX,
		ParameterNames = ["op", "plot", "id"])]
	public static async ValueTask<CallState> ScenePlotFn(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!SideEffectsEnabled(parser))
		{
			return new CallState(ErrorMessages.Returns.NoSideFx);
		}

		var args = parser.CurrentState.ArgumentList;
		var op = args["0"].Message.ToPlainText().Trim().ToLowerInvariant();
		var plot = args["1"].Message.ToPlainText().Trim();
		var id = args.TryGetValue("2", out var idArg)
			? idArg.Message.ToPlainText().Trim()
			: string.Empty;

		var service = parser.ServiceProvider.GetRequiredService<ISceneService>();

		switch (op)
		{
			case "create":
			case "update":
				{
					var parts = plot.Split('|');
					var title = parts.Length > 0 ? parts[0] : string.Empty;
					var description = parts.Length > 1 ? parts[1] : string.Empty;
					var owner = parts.Length > 2 ? await SceneLocate.PlayerOrSelf(parser, parts[2]) : string.Empty;
					var plotId = string.IsNullOrEmpty(id) ? null : id;
					var result = await service.UpsertPlotAsync(plotId, title, description, owner);
					return new CallState(result.Id);
				}
			case "link":
				{
					var result = await service.LinkSceneToPlotAsync(plot, id);
					return result is NotFound
						? new CallState(SceneNotFound)
						: new CallState(plot);
				}
			case "unlink":
				{
					var result = await service.UnlinkSceneFromPlotAsync(plot, id);
					return result is NotFound
						? new CallState(SceneNotFound)
						: new CallState(plot);
				}
			default:
				return new CallState(string.Format(ErrorMessages.Returns.BadArgumentFormat, "SCENEPLOT"));
		}
	}
}
