using System.Buffers.Binary;
using System.Text.Json;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Plugins.Storage;
using SharpMUSH.Library.Plugins.Storage.Lightning;
using SceneModel = SharpMUSH.Plugins.Scene.Models.Scene;
using OkNone = SharpMUSH.Library.DiscriminatedUnions.None;

namespace SharpMUSH.Plugins.Scene.Storage;

/// <summary>
/// Lightning (LMDB) storage for the Scene System, written against the host-shared
/// <see cref="ILightningStorageAccessor"/> only — the plugin references neither the provider assembly nor
/// LightningDB. There is one ordered byte-keyed map per concern, so the scene graph is spelled out as explicit keys and
/// index rows this class maintains on every write.
/// </summary>
/// <remarks>
/// <para><b>Tables.</b> All plugin-owned and opened once in the constructor —
/// <see cref="ILightningStorageAccessor.OpenTable"/> must never run inside a write job, so it happens
/// there and nowhere else:</para>
/// <list type="table">
///   <item><term><c>scene</c></term><description>scene id → <see cref="SceneRecord"/> JSON.</description></item>
///   <item><term><c>scene.idx</c> (duplicates)</term><description>every listing the contract defines, keyed
///   <c>&lt;kind&gt;\0&lt;discriminator&gt;</c> → scene id: <c>all\0</c> (recent), <c>status\0&lt;status&gt;</c>
///   (active/finished), <c>sched\0</c> (scheduled), <c>room\0&lt;dbref&gt;</c> (a room's scenes, for
///   <c>scenewhere</c>), <c>member\0&lt;dbref&gt;</c> (mine) and <c>plot\0&lt;plotId&gt;</c> (a plot's scenes).</description></item>
///   <item><term><c>scene.part</c></term><description><c>Keys.Composite(sceneId, dbref)</c> →
///   <see cref="SceneMemberRecord"/> JSON, carrying the member's name snapshot. The scene id leads, so one
///   prefix scan is a scene's whole cast.</description></item>
///   <item><term><c>scene.pose</c></term><description><c>Keys.Composite(sceneId, "", seq)</c> →
///   <see cref="ScenePoseRecord"/> JSON. The big-endian <c>seq</c> IS the pose's order — what the other
///   providers keep as a <c>pose_next</c> linked list — so a prefix scan yields a scene's poses in chain
///   order with no traversal.</description></item>
///   <item><term><c>scene.pose.idx</c></term><description>pose id → that pose's <c>scene.pose</c> key. Poses
///   are addressed globally by id (<c>sceneeditpose</c>, <c>sceneundo</c>, …) but stored under their scene.</description></item>
///   <item><term><c>scene.log</c></term><description><c>Keys.Composite(poseId, "", seq)</c> →
///   <see cref="ScenePoseEditRecord"/> JSON: a pose's content-version log, oldest first. The pose record's
///   <c>CurrentEditSeq</c> is the <c>current_edit</c> pointer undo/redo moves.</description></item>
///   <item><term><c>scene.plot</c></term><description>plot id → <see cref="ScenePlotRecord"/> JSON.</description></item>
///   <item><term><c>scene.meta</c></term><description>counters: <c>scene_id</c> and <c>pose_id</c> (the
///   1-based id sequences), and <c>poseseq\0&lt;sceneId&gt;</c>, a scene's pose-order sequence.</description></item>
///   <item><term><c>obj</c></term><description>NOT plugin-owned — the provider's own object table, which
///   <c>OpenTable</c> hands back because it is already open. See the name-snapshot note below.</description></item>
/// </list>
///
/// <para><b>Ids.</b> Scene and pose ids are 1-based decimal strings drawn from the <c>scene.meta</c>
/// counters. Plot and pose-edit ids are GUIDs (<c>"N"</c>). Every id leaves this class bare, with no table prefix: players
/// type scene ids and they are a path segment in <c>/scenes/{id}/live</c>.</para>
///
/// <para><b>Name snapshots.</b> Taken at write time by reading the live object out of the provider's own
/// <c>obj</c> table at <c>Keys.Dbref(n)</c> and lifting one property, <c>Name</c>, off its JSON. That is a
/// deliberate coupling to the provider's <c>ObjectRecord</c> shape: the plugin cannot name that type (it
/// lives in <c>SharpMUSH.Database.Lightning</c>, which the plugin must not reference) and the accessor
/// hands out bytes, not records. The coupling costs one property name — renaming <c>ObjectRecord.Name</c>
/// empties every snapshot taken here, which is why <see cref="ObjectNameRecord"/> says so where it is
/// declared. The provider serializes with <c>PropertyNamingPolicy = Unspecified</c>, so the field is
/// PascalCase and <see cref="JsonOptions"/> matches it.</para>
///
/// <para><b>Transaction discipline.</b> Each mutation is exactly one
/// <see cref="ILightningStorageAccessor.WriteAsync"/> job — no job calls another, and no job calls
/// <c>Read</c> or <c>OpenTable</c> (either would wait on the writer thread that is running it). A job does
/// its own reads through the write transaction it was handed and projects its own return value. Every read
/// materialises inside a single <see cref="ILightningStorageAccessor.Read"/>, because the cursors behind
/// <c>Range</c>/<c>Dups</c> are valid only while that transaction is open.</para>
///
/// <para><b>Sorting and visibility.</b> LMDB orders by key alone, so the orderings the contract specifies —
/// recent-first by <c>LastActivityAt</c>, scheduled ascending inside the UTC-millis window — are applied in
/// C# after the index range is read. Visibility filtering: the viewer
/// scopes <c>mine</c> and nothing else; who may SEE a scene is decided above this layer.</para>
/// </remarks>
public sealed partial class LightningSceneStorage : ISceneStorage
{
	/// <summary>
	/// Reflection-based and PascalCase. The plugin runs in its own <c>AssemblyLoadContext</c> and cannot
	/// use the provider's source-generated <c>JsonSerializerContext</c>; the naming policy has to agree
	/// with it regardless, so <see cref="ObjectNameRecord"/> can read a row the provider wrote.
	/// </summary>
	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNamingPolicy = null,
		WriteIndented = false
	};

	private const string IdxAllKind = "all";
	private const string IdxStatusKind = "status";
	private const string IdxScheduledKind = "sched";
	private const string IdxRoomKind = "room";
	private const string IdxMemberKind = "member";
	private const string IdxPlotKind = "plot";
	private const string PoseSeqCounter = "poseseq";

	// The statuses the store itself reads. Status is a free string; these are the shipped package's.
	private const string ActiveStatus = "active";
	private const string PausedStatus = "paused";
	private const string FinishedStatus = "finished";
	private const string CancelledStatus = "cancelled";

	private static readonly byte[] IdxAll = Keys.Composite(IdxAllKind, "");
	private static readonly byte[] IdxScheduled = Keys.Composite(IdxScheduledKind, "");

	private readonly ILightningStorageAccessor _accessor;
	private readonly TableDef _scenes;
	private readonly TableDef _sceneIdx;
	private readonly TableDef _participants;
	private readonly TableDef _poses;
	private readonly TableDef _poseIdx;
	private readonly TableDef _log;
	private readonly TableDef _plots;
	private readonly TableDef _meta;
	private readonly TableDef _objects;

	private readonly TimeProvider _clock;

	/// <param name="clock">What pose, edit and scene times are stamped from; the system clock when omitted.</param>
	public LightningSceneStorage(ILightningStorageAccessor accessor, TimeProvider? clock = null)
	{
		_accessor = accessor;
		_clock = clock ?? TimeProvider.System;
		_scenes = accessor.OpenTable("scene", duplicates: false);
		_sceneIdx = accessor.OpenTable("scene.idx", duplicates: true);
		_participants = accessor.OpenTable("scene.part", duplicates: false);
		_poses = accessor.OpenTable("scene.pose", duplicates: false);
		_poseIdx = accessor.OpenTable("scene.pose.idx", duplicates: false);
		_log = accessor.OpenTable("scene.log", duplicates: false);
		_plots = accessor.OpenTable("scene.plot", duplicates: false);
		_meta = accessor.OpenTable("scene.meta", duplicates: false);
		// Already in the provider's catalogue: OpenTable is idempotent by name and hands back the
		// definition the store already holds rather than opening a second handle.
		_objects = accessor.OpenTable("obj", duplicates: false);
	}

	#region Stored records

	private sealed record SceneRecord
	{
		public string Id { get; init; } = "";
		public string Status { get; set; } = "new";
		public bool IsPublic { get; set; }
		public bool IsTempRoom { get; set; }
		public long? ScheduledFor { get; set; }
		public long StartedAt { get; init; }
		public long LastActivityAt { get; set; }
		public int PoseCount { get; set; }
		public long? OwnerDbref { get; set; }
		public string OwnerName { get; set; } = "";
		public long? StarterDbref { get; set; }
		public string StarterName { get; set; } = "";
		public long? RoomDbref { get; set; }
		public string RoomName { get; set; } = "";
		/// <summary>Pending offers are not membership edges or visibility grants. Older scene JSON defaults to none.</summary>
		public HashSet<long> PendingInvitations { get; init; } = [];
		public Dictionary<string, string> Meta { get; init; } = [];
	}

	private sealed record ScenePoseRecord
	{
		public string Id { get; init; } = "";
		public string SceneId { get; init; } = "";
		public long? AuthorDbref { get; set; }
		public string AuthorName { get; set; } = "";
		public string ShowAsName { get; set; } = "";
		public long? OriginDbref { get; set; }
		public string OriginName { get; set; } = "";
		public string Source { get; set; } = "";

		/// <summary>The pose's type; a record written before types were kept reads as in character.</summary>
		public string Type { get; set; } = PoseTypes.InCharacter;

		public List<string> Tags { get; set; } = [];
		public Dictionary<string, string> Meta { get; init; } = [];
		public long CreatedAt { get; init; }
		public bool IsDeleted { get; set; }

		/// <summary>When the pose was soft-deleted (UTC millis); null on a live pose, and on one deleted
		/// before this was recorded. The deleted-pose retention rule ages a pose from here.</summary>
		public long? DeletedAt { get; set; }

		/// <summary>The <c>current_edit</c> pointer: which <c>scene.log</c> version this pose shows.</summary>
		public uint CurrentEditSeq { get; set; }
	}

	private sealed record ScenePoseEditRecord
	{
		public string Id { get; init; } = "";
		public string PoseId { get; init; } = "";
		public string Content { get; init; } = "";
		public string Markup { get; init; } = "";
		public long? EditorDbref { get; init; }
		public string EditorName { get; init; } = "";
		public long EditedAt { get; init; }
	}

	private sealed record SceneMemberRecord
	{
		public string SceneId { get; init; } = "";
		public long MemberDbref { get; init; }
		public string MemberName { get; set; } = "";
		public string Role { get; set; } = "";
		public string ShowAs { get; set; } = "";
		public bool IsCurrent { get; set; }
		public long GrantedAt { get; init; }
	}

	private sealed record ScenePlotRecord
	{
		public string Id { get; init; } = "";
		public string Title { get; set; } = "";
		public string Description { get; set; } = "";
		public long? OwnerDbref { get; set; }
		public string OwnerName { get; set; } = "";
		public long CreatedAt { get; init; }
		public long UpdatedAt { get; set; }
	}

	/// <summary>
	/// The one property this plugin lifts out of a row the Lightning PROVIDER owns
	/// (<c>SharpMUSH.Database.Lightning.Records.ObjectRecord</c>, in the <c>obj</c> table). Renaming that
	/// record's <c>Name</c> silently empties every name snapshot taken here.
	/// </summary>
	private sealed record ObjectNameRecord
	{
		public string Name { get; init; } = "";
	}

	#endregion

	#region ISceneService — scenes

	public Task<SceneModel> CreateSceneAsync(string roomDbref, string ownerDbref, string title = "", string pitch = "", long? scheduledFor = null, bool isPublic = true, string? joinPolicy = null)
		=> _accessor.WriteAsync(tx =>
		{
			var now = UtcMillis();
			if (scheduledFor is not null && (scheduledFor <= now || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(pitch)))
				throw new ArgumentException("A scheduled scene needs a title, pitch and future UTC millisecond time.");
			if (joinPolicy is not (null or "open" or "invite-only"))
				throw new ArgumentException("A new scene's join policy is open or invite-only.");
			var id = NextCounter(tx, "scene_id").ToString();
			var owner = DbrefNumber(ownerDbref);
			var room = DbrefNumber(roomDbref);
			var ownerName = ObjectName(tx, owner) ?? "";

			var meta = new Dictionary<string, string>();
			if (!string.IsNullOrEmpty(title))
			{
				meta["title"] = title;
			}

			if (!string.IsNullOrWhiteSpace(pitch)) meta["summary"] = pitch;
			if (joinPolicy is not null) meta["joinpolicy"] = joinPolicy;

			var record = new SceneRecord
			{
				Id = id,
				// Scheduling is persisted with creation; an immediate scene starts as "new".
				Status = scheduledFor is null ? "new" : "scheduled",
				// Public by default: a scene nobody can find is not a scene anyone can join.
				IsPublic = isPublic,
				IsTempRoom = false,
				ScheduledFor = scheduledFor,
				StartedAt = now,
				LastActivityAt = now,
				PoseCount = 0,
				OwnerDbref = owner,
				OwnerName = ownerName,
				// The starter defaults to the owner.
				StarterDbref = owner,
				StarterName = ownerName,
				RoomDbref = room,
				RoomName = ObjectName(tx, room) ?? "",
				Meta = meta
			};

			tx.Put(_scenes, Keys.Str(id), Encode(record));
			AddIndex(tx, IdxAll, id);
			AddIndex(tx, StatusIndexKey(record.Status), id);
			if (scheduledFor is not null) AddIndex(tx, IdxScheduled, id);
			if (room is { } roomNumber)
			{
				AddIndex(tx, RoomIndexKey(roomNumber), id);
			}

			return ProjectScene(tx, record);
		}).AsTask();

	public Task<Found<SceneModel>> GetSceneAsync(string sceneId)
		=> Task.FromResult(_accessor.Read<Found<SceneModel>>(tx
			=> ReadScene(tx, BareId(sceneId)) is { } scene ? ProjectScene(tx, scene) : new NotFound()));

	public Task<FoundResult<SceneModel>> SetSceneMetaAsync(string sceneId, string key, string value)
		=> _accessor.WriteAsync<FoundResult<SceneModel>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is not { } scene)
			{
				return new NotFound();
			}

			var normalized = key.Trim().ToLowerInvariant();
			if (RefusedValue(tx, id, scene, normalized, value) is { } refused)
			{
				return new Error<string>(refused);
			}

			switch (normalized)
			{
				case "status":
					RemoveIndex(tx, StatusIndexKey(scene.Status), id);
					scene.Status = value;
					AddIndex(tx, StatusIndexKey(scene.Status), id);
					break;
				case "public":
					scene.IsPublic = ParseBool(value);
					break;
				case "istemp":
					scene.IsTempRoom = ParseBool(value);
					break;
				case "scheduledfor":
					var scheduled = long.TryParse(value, out var millis) ? millis : (long?)null;
					if (scene.ScheduledFor is null && scheduled is not null)
					{
						AddIndex(tx, IdxScheduled, id);
					}
					else if (scene.ScheduledFor is not null && scheduled is null)
					{
						RemoveIndex(tx, IdxScheduled, id);
					}
					scene.ScheduledFor = scheduled;
					break;
				case "room":
					if (scene.RoomDbref is { } oldRoom)
					{
						RemoveIndex(tx, RoomIndexKey(oldRoom), id);
					}
					scene.RoomDbref = DbrefNumber(value);
					scene.RoomName = ObjectName(tx, scene.RoomDbref) ?? "";
					if (scene.RoomDbref is { } newRoom)
					{
						AddIndex(tx, RoomIndexKey(newRoom), id);
					}
					break;
				case "owner":
					scene.OwnerDbref = DbrefNumber(value);
					scene.OwnerName = ObjectName(tx, scene.OwnerDbref) ?? "";
					break;
				case "plot":
					// The value is a plot id: link the scene under it, silently ignoring a plot that is
					// not there.
					LinkPlot(tx, BareId(value), id);
					break;
				default:
					// Known descriptive keys (title, summary, icdate, location, type, warning) and any
					// custom key land in the opaque Meta bag.
					scene.Meta[normalized] = value;
					break;
			}

			scene.LastActivityAt = UtcMillis();
			tx.Put(_scenes, Keys.Str(id), Encode(scene));
			return ProjectScene(tx, scene);
		}).AsTask();

	/// <summary>Why <paramref name="key"/> cannot take <paramref name="value"/>, or null when it can.</summary>
	private string? RefusedValue(ITx tx, string id, SceneRecord scene, string key, string value) => key switch
	{
		"joinpolicy" when value is not ("open" or "invite-only" or "limited")
			=> "A join policy is open, invite-only or limited.",
		"joinpolicy" when value == "limited" && PlayerCap(scene) == 0
			=> "A limited scene needs a player cap.",
		"playercap" when !int.TryParse(value, out var cap) || cap < 0 || cap > 10000
			=> "A player cap is a whole number from 0 to 10000.",
		"playercap" when int.Parse(value) == 0 && scene.Meta.GetValueOrDefault("joinpolicy") == "limited"
			=> "A limited scene needs a player cap.",
		"playercap" when int.Parse(value) is > 0 and var cap && SceneMembers(tx, id).Count(m => OccupiesSeat(m.Role)) > cap
			=> "More players than that are already seated.",
		_ => null
	};

	public Task<IReadOnlyList<SceneModel>> ListScenesAsync(string filter, string? viewerDbref = null,
		long? fromUtcMillis = null, long? toUtcMillis = null, int count = 50)
		=> Task.FromResult(_accessor.Read<IReadOnlyList<SceneModel>>(tx =>
		{
			IEnumerable<SceneRecord> matches;
			switch ((filter ?? "").Trim().ToLowerInvariant())
			{
				case "scheduled":
				case "upcoming":
					// The schedule is every scene waiting to run: one with a time, and a paused one with or
					// without. A running or finished scene is not waiting, whatever time it was once given. A
					// paused scene with no time has no place in a window, so only the unwindowed list shows it,
					// after the timed ones.
					var windowed = fromUtcMillis is not null || toUtcMillis is not null;
					var upcoming = string.Equals((filter ?? "").Trim(), "upcoming", StringComparison.OrdinalIgnoreCase);
					var now = UtcMillis();
					matches = ScenesByIndex(tx, IdxScheduled)
						.Concat(ScenesByIndex(tx, StatusIndexKey(PausedStatus)))
						.DistinctBy(s => s.Id)
						.Where(s => !string.Equals(s.Status, ActiveStatus, StringComparison.Ordinal)
							&& !string.Equals(s.Status, FinishedStatus, StringComparison.Ordinal))
						.Where(s => s.ScheduledFor is { } due
							? (fromUtcMillis is null || due >= fromUtcMillis) && (toUtcMillis is null || due <= toUtcMillis)
							: !windowed)
						.Where(s => !upcoming || !IsOverdue(s, now))
						.OrderBy(s => s.ScheduledFor is null)
						.ThenBy(s => s.ScheduledFor)
						.ThenByDescending(s => s.LastActivityAt);
					break;
				case "mine":
					if (DbrefNumber(viewerDbref) is not { } viewer)
					{
						return [];
					}
					matches = ScenesByIndex(tx, MemberIndexKey(viewer)).Where(IsListed).OrderByDescending(s => s.LastActivityAt);
					break;
				case "active":
					matches = ScenesByIndex(tx, StatusIndexKey(ActiveStatus)).Where(s => InWindow(s, fromUtcMillis, toUtcMillis))
						.OrderByDescending(s => s.LastActivityAt);
					break;
				case "finished":
					matches = ScenesByIndex(tx, StatusIndexKey(FinishedStatus)).Where(s => InWindow(s, fromUtcMillis, toUtcMillis))
						.OrderByDescending(s => s.LastActivityAt);
					break;
				default:
					matches = ScenesByIndex(tx, IdxAll).Where(IsListed).OrderByDescending(s => s.LastActivityAt);
					break;
			}

			return matches.Take(Math.Max(0, count)).Select(s => ProjectScene(tx, s)).ToList();
		}));

	/// <summary>Within the UTC-millis bounds, when there are any: a window leaves out the scenes with no time.</summary>
	private static bool InWindow(SceneRecord scene, long? fromUtcMillis, long? toUtcMillis) =>
		fromUtcMillis is null && toUtcMillis is null
		|| scene.ScheduledFor is { } due && (fromUtcMillis is null || due >= fromUtcMillis) && (toUtcMillis is null || due <= toUtcMillis);

	/// <summary>How long after its time a scene that never started stays on the <c>upcoming</c> list: a host may start late.</summary>
	public static readonly TimeSpan LateStartGrace = TimeSpan.FromHours(1);

	/// <summary>
	/// A scene whose time passed more than <see cref="LateStartGrace"/> ago without it starting. A paused scene
	/// is never overdue: it ran, and waits on its host to resume it whatever time it was given.
	/// </summary>
	private static bool IsOverdue(SceneRecord scene, long now) =>
		!string.Equals(scene.Status, PausedStatus, StringComparison.Ordinal)
		&& scene.ScheduledFor is { } due && due < now - (long)LateStartGrace.TotalMilliseconds;

	/// <summary>
	/// A cancelled scene never ran and never will: the lists leave it out, and only its own page (the archive)
	/// still opens it.
	/// </summary>
	private static bool IsListed(SceneRecord scene) => !string.Equals(scene.Status, CancelledStatus, StringComparison.Ordinal);

	public Task<Found<SceneModel>> GetActiveSceneInRoomAsync(string roomDbref)
		=> Task.FromResult(_accessor.Read<Found<SceneModel>>(tx =>
		{
			if (DbrefNumber(roomDbref) is not { } room)
			{
				return new NotFound();
			}

			var scene = ScenesByIndex(tx, RoomIndexKey(room))
				.Where(s => string.Equals(s.Status, ActiveStatus, StringComparison.Ordinal))
				.OrderByDescending(s => s.LastActivityAt)
				.FirstOrDefault();

			return scene is null ? new NotFound() : ProjectScene(tx, scene);
		}));

	public Task<IReadOnlyList<SceneModel>> ListActiveScenesInRoomAsync(string roomDbref)
		=> Task.FromResult(_accessor.Read<IReadOnlyList<SceneModel>>(tx =>
			DbrefNumber(roomDbref) is not { } room
				? []
				: ScenesByIndex(tx, RoomIndexKey(room))
					.Where(s => string.Equals(s.Status, ActiveStatus, StringComparison.Ordinal))
					.OrderByDescending(s => s.LastActivityAt)
					.Select(s => ProjectScene(tx, s))
					.ToList()));

	#endregion

	#region ISceneService — poses

	public Task<FoundResult<ScenePose>> AddPoseAsync(string sceneId, string authorDbref,
		string showAs, string originDbref, string type, string source, IReadOnlyList<string> tags, string content)
		=> PoseTypes.Normalize(type) switch
		{
			string key => AddPoseOfTypeAsync(sceneId, authorDbref, showAs, originDbref, key, source, tags, content),
			Error<string> error => Task.FromResult<FoundResult<ScenePose>>(error),
		};

	private Task<FoundResult<ScenePose>> AddPoseOfTypeAsync(string sceneId, string authorDbref,
		string showAs, string originDbref, string type, string source, IReadOnlyList<string> tags, string content)
		=> _accessor.WriteAsync<FoundResult<ScenePose>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is not { } scene)
			{
				return new NotFound();
			}

			var now = UtcMillis();
			var author = DbrefNumber(authorDbref);
			var origin = DbrefNumber(originDbref);
			var authorName = ObjectName(tx, author) ?? "";
			var poseId = NextCounter(tx, "pose_id").ToString();
			var seq = NextPoseSeq(tx, id);

			var pose = new ScenePoseRecord
			{
				Id = poseId,
				SceneId = id,
				AuthorDbref = author,
				AuthorName = authorName,
				ShowAsName = showAs ?? "",
				OriginDbref = origin,
				OriginName = ObjectName(tx, origin) ?? "",
				Source = source ?? "",
				Type = type,
				Tags = (tags ?? []).ToList(),
				CreatedAt = now,
				IsDeleted = false,
				CurrentEditSeq = 1
			};

			var poseKey = PoseKey(id, seq);
			tx.Put(_poses, poseKey, Encode(pose));
			tx.Put(_poseIdx, Keys.Str(poseId), poseKey);
			WriteEdit(tx, poseId, 1, author, authorName, content, now);

			scene.PoseCount += 1;
			scene.LastActivityAt = now;
			tx.Put(_scenes, Keys.Str(id), Encode(scene));

			return ProjectPose(tx, pose);
		}).AsTask();

	public Task<Found<ScenePose>> GetPoseAsync(string poseId)
		=> Task.FromResult(_accessor.Read<Found<ScenePose>>(tx
			=> ReadPose(tx, BareId(poseId)) is { } found ? ProjectPose(tx, found.Pose) : new NotFound()));

	public Task<Found<IReadOnlyList<ScenePose>>> GetPosesAsync(string sceneId,
		string? authorDbref = null, int? count = null)
		=> Task.FromResult(_accessor.Read<Found<IReadOnlyList<ScenePose>>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is null)
			{
				return new NotFound();
			}

			// Filtered on the live-resolved author, as the projection reports it: a pose whose author has
			// since been destroyed carries a null AuthorDbref and matches nobody. Tested before projecting, so
			// a pose that does not match never has its current edit read.
			var author = DbrefNumber(authorDbref) is { } number ? $"#{number}" : null;
			bool Matches(ScenePoseRecord pose) => author is null || LiveDbref(tx, pose.AuthorDbref) == author;

			if (count is { } limit && limit >= 0)
			{
				// The last `limit` matching poses: the key's sequence is the chain order, so the scene's range
				// read backwards meets them newest first and the read stops at the last one needed.
				var tail = tx.RangeReverse(_poses, ScenePosePrefix(id))
					.Select(entry => Decode<ScenePoseRecord>(entry.Value))
					.Where(Matches)
					.Take(limit)
					.Select(pose => ProjectPose(tx, pose))
					.ToList();
				tail.Reverse();
				return tail;
			}

			return ScenePoses(tx, id)
				.Where(entry => Matches(entry.Pose))
				.Select(entry => ProjectPose(tx, entry.Pose))
				.ToList();
		}));

	public Task<Found<ScenePosePage>> GetPosePageAsync(string sceneId, long? after, int take)
		=> Task.FromResult(_accessor.Read<Found<ScenePosePage>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is null)
			{
				return new NotFound();
			}

			var limit = Math.Max(1, take);
			var prefix = ScenePosePrefix(id);
			var start = after is { } cursor ? PoseKey(id, (uint)Math.Clamp(cursor, 0, uint.MaxValue)) : null;
			// One entry past the page tells whether another follows without decoding it.
			var entries = (start is null ? tx.Range(_poses, prefix) : tx.RangeFromKey(_poses, start))
				.TakeWhile(entry => Keys.StartsWith(entry.Key, prefix))
				.SkipWhile(entry => start is not null && entry.Key.AsSpan().SequenceEqual(start))
				.Take(limit + 1)
				.ToList();
			var page = entries.Take(limit).Select(entry => ProjectPose(tx, Decode<ScenePoseRecord>(entry.Value))).ToList();
			return new ScenePosePage(page, entries.Count > limit ? SeqOf(entries[limit - 1].Key) : null);
		}));

	public Task<Found<ScenePose>> SetPoseMetaAsync(string poseId, string key, string value)
		=> _accessor.WriteAsync<Found<ScenePose>>(tx =>
		{
			if (ReadPose(tx, BareId(poseId)) is not { } found)
			{
				return new NotFound();
			}

			var pose = found.Pose;
			var normalized = key.Trim().ToLowerInvariant();
			switch (normalized)
			{
				case "showas":
					pose.ShowAsName = value;
					break;
				case "authorname":
					pose.AuthorName = value;
					break;
				case "author":
					pose.AuthorDbref = DbrefNumber(value);
					pose.AuthorName = ObjectName(tx, pose.AuthorDbref) ?? "";
					break;
				case "origin":
					pose.OriginDbref = DbrefNumber(value);
					pose.OriginName = ObjectName(tx, pose.OriginDbref) ?? "";
					break;
				case "originname":
					pose.OriginName = value;
					break;
				case "source":
					pose.Source = value;
					break;
				case "type":
					// Callers refuse a key that is not one (PoseTypes.Normalize); this keeps the record valid regardless.
					if (PoseTypes.Normalize(value) is string type) pose.Type = type;
					break;
				case "tags":
					pose.Tags = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
					break;
				default:
					pose.Meta[normalized] = value;
					break;
			}

			tx.Put(_poses, found.Key, Encode(pose));
			return ProjectPose(tx, pose);
		}).AsTask();

	public Task<FoundResult<ScenePose>> EditPoseAsync(string poseId, string editorDbref, string content)
		=> _accessor.WriteAsync<FoundResult<ScenePose>>(tx =>
		{
			if (ReadPose(tx, BareId(poseId)) is not { } found)
			{
				return new NotFound();
			}

			var pose = found.Pose;
			var current = CurrentEdit(tx, pose.Id, pose.CurrentEditSeq).Current;
			if (current is not null && !ScenePoseContent.CanEdit(current.Markup))
				return new Error<string>("Stored markup cannot be edited safely; original pose and history were preserved.");

			var now = UtcMillis();
			var editor = DbrefNumber(editorDbref);

			// A fresh edit truncates the redo-forward versions, which is what makes the next sequence
			// after the pointer always free.
			foreach (var forward in PoseEdits(tx, pose.Id).Where(e => e.Seq > pose.CurrentEditSeq))
			{
				tx.Delete(_log, forward.Key);
			}

			var seq = pose.CurrentEditSeq + 1;
			WriteEdit(tx, pose.Id, seq, editor, ObjectName(tx, editor) ?? "", content, now);
			pose.CurrentEditSeq = seq;
			tx.Put(_poses, found.Key, Encode(pose));

			return ProjectPose(tx, pose);
		}).AsTask();

	public Task<FoundResult<ScenePose>> UndoPoseAsync(string poseId)
		=> MoveEditPointerAsync(poseId, -1, "Already at the oldest version.");

	public Task<FoundResult<ScenePose>> RedoPoseAsync(string poseId)
		=> MoveEditPointerAsync(poseId, +1, "Already at the newest version.");

	public Task<FoundResult<ScenePose>> MovePoseAsync(string poseId, string afterPoseId)
		=> _accessor.WriteAsync<FoundResult<ScenePose>>(tx =>
		{
			var id = BareId(poseId);
			if (ReadPose(tx, id) is not { } found)
			{
				return new NotFound();
			}

			var sceneId = found.Pose.SceneId;
			if (sceneId.Length == 0 || ReadScene(tx, sceneId) is not { } scene)
			{
				return new Error<string>("Pose is not attached to a scene.");
			}

			string? afterId = null;
			if (!string.IsNullOrWhiteSpace(afterPoseId))
			{
				afterId = BareId(afterPoseId);
				if (ReadPose(tx, afterId) is not { } after
						|| !string.Equals(after.Pose.SceneId, sceneId, StringComparison.Ordinal))
				{
					return new Error<string>("The two poses are not in the same scene.");
				}
				if (string.Equals(afterId, id, StringComparison.Ordinal))
				{
					return new Error<string>("Cannot move a pose after itself.");
				}
			}

			// The order lives in the key, so a move is a renumber: take the scene's poses in their
			// current order, re-slot the moved one, and write every pose back under a fresh 1..N
			// sequence. Pose VALUES move verbatim — only their keys change.
			var ordered = ScenePoses(tx, sceneId);
			var from = ordered.FindIndex(e => string.Equals(e.Pose.Id, id, StringComparison.Ordinal));
			if (from < 0)
			{
				return new Error<string>("Pose is not in its scene's pose chain.");
			}
			var moved = ordered[from];
			ordered.RemoveAt(from);
			var insertAt = afterId is null
				? 0
				: ordered.FindIndex(e => string.Equals(e.Pose.Id, afterId, StringComparison.Ordinal)) + 1;
			ordered.Insert(insertAt, moved);

			foreach (var entry in ordered)
			{
				tx.Delete(_poses, entry.Key);
			}

			var seq = 0u;
			foreach (var entry in ordered)
			{
				var key = PoseKey(sceneId, ++seq);
				tx.Put(_poses, key, entry.Value);
				tx.Put(_poseIdx, Keys.Str(entry.Pose.Id), key);
			}
			SetPoseSeq(tx, sceneId, seq);

			scene.LastActivityAt = UtcMillis();
			tx.Put(_scenes, Keys.Str(sceneId), Encode(scene));

			return ProjectPose(tx, moved.Pose);
		}).AsTask();

	public Task<Found<ScenePose>> DeletePoseAsync(string poseId)
		=> _accessor.WriteAsync<Found<ScenePose>>(tx =>
		{
			if (ReadPose(tx, BareId(poseId)) is not { } found)
			{
				return new NotFound();
			}

			var pose = found.Pose;
			// Soft delete: the slot stays in the chain so the poses around it keep their order. Its content
			// and edit history stay too, until the deleted-pose retention rule (if one is set) purges them.
			pose.IsDeleted = true;
			pose.DeletedAt ??= UtcMillis();
			tx.Put(_poses, found.Key, Encode(pose));

			if (ReadScene(tx, pose.SceneId) is { } scene)
			{
				scene.PoseCount = Math.Max(0, scene.PoseCount - 1);
				scene.LastActivityAt = UtcMillis();
				tx.Put(_scenes, Keys.Str(scene.Id), Encode(scene));
			}

			return ProjectPose(tx, pose);
		}).AsTask();

	public Task<Found<IReadOnlyList<ScenePoseEdit>>> GetPoseEditsAsync(string poseId)
		=> Task.FromResult(_accessor.Read<Found<IReadOnlyList<ScenePoseEdit>>>(tx =>
		{
			if (ReadPose(tx, BareId(poseId)) is not { } found)
			{
				return new NotFound();
			}

			var edits = PoseEdits(tx, found.Pose.Id).Select(e => ProjectEdit(tx, e.Record)).ToList();
			return edits;
		}));

	// Tags and cast are copied verbatim from the pose record by ProjectPose, so they are read off the
	// decoded records: no current-edit read and no live dbref resolution per pose.
	public Task<Found<IReadOnlyList<string>>> GetTagsAsync(string sceneId)
		=> Task.FromResult(_accessor.Read<Found<IReadOnlyList<string>>>(tx
			=> LivePoseRecords(tx, BareId(sceneId)) is not { } poses
				? new NotFound()
				: poses
					.SelectMany(p => p.Tags)
					.Where(t => !string.IsNullOrWhiteSpace(t))
					.Distinct(StringComparer.Ordinal)
					.ToList()));

	public Task<Found<IReadOnlyList<string>>> GetCastAsync(string sceneId)
		=> Task.FromResult(_accessor.Read<Found<IReadOnlyList<string>>>(tx
			=> LivePoseRecords(tx, BareId(sceneId)) is not { } poses
				? new NotFound()
				: poses
					.Select(p => string.IsNullOrEmpty(p.ShowAsName) ? p.AuthorName : p.ShowAsName)
					.Where(n => !string.IsNullOrWhiteSpace(n))
					.Distinct(StringComparer.Ordinal)
					.ToList()));

	#endregion

	#region ISceneService — membership

	private static bool OccupiesSeat(string role) => role.Equals("participant", StringComparison.OrdinalIgnoreCase)
		|| role.Equals("owner", StringComparison.OrdinalIgnoreCase) || role.Equals("gm", StringComparison.OrdinalIgnoreCase);

	private static bool IsInviteOnly(SceneRecord scene) => scene.Meta.GetValueOrDefault("joinpolicy", "open") == "invite-only";

	private static int PlayerCap(SceneRecord scene) =>
		int.TryParse(scene.Meta.GetValueOrDefault("playercap"), out var cap) ? cap : 0;

	public Task<FoundResult<OkNone>> InvitePlayerAsync(string sceneId, string playerDbref)
		=> _accessor.WriteAsync<FoundResult<OkNone>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is not { } scene || DbrefNumber(playerDbref) is not { } player) return new NotFound();
			if (tx.TryGet(_participants, Keys.Composite(id, player), out var bytes)
				&& OccupiesSeat(Decode<SceneMemberRecord>(bytes).Role))
				return new Error<string>("That player already participates.");
			scene.PendingInvitations.Add(player);
			tx.Put(_scenes, Keys.Str(id), Encode(scene));
			return new OkNone();
		}).AsTask();

	public Task<FoundResult<OkNone>> UninvitePlayerAsync(string sceneId, string playerDbref)
		=> _accessor.WriteAsync<FoundResult<OkNone>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is not { } scene || DbrefNumber(playerDbref) is not { } player) return new NotFound();
			var key = Keys.Composite(id, player);
			// On an invite-only scene a membership without a seat (an RSVP, a watcher) came with the invitation, or
			// before the list existed: it goes too, or the player would keep seeing a hidden scene off the list.
			var seatless = IsInviteOnly(scene) && tx.TryGet(_participants, key, out var bytes)
				&& !OccupiesSeat(Decode<SceneMemberRecord>(bytes).Role);
			var invited = scene.PendingInvitations.Remove(player);
			if (!invited && !seatless) return new Error<string>("That player has no invitation.");
			if (invited) tx.Put(_scenes, Keys.Str(id), Encode(scene));
			if (seatless)
			{
				tx.Delete(_participants, key);
				RemoveIndex(tx, MemberIndexKey(player), id);
			}
			return new OkNone();
		}).AsTask();

	public Task<Found<IReadOnlyList<SceneInvitation>>> GetInvitationsAsync(string sceneId)
		=> Task.FromResult(_accessor.Read<Found<IReadOnlyList<SceneInvitation>>>(tx =>
			ReadScene(tx, BareId(sceneId)) is not { } scene
				? new NotFound()
				: scene.PendingInvitations.Order()
					.Select(number => new SceneInvitation($"#{number}", ObjectName(tx, number) ?? ""))
					.ToList()));

	public Task<FoundResult<SceneMember>> JoinSceneAsync(string sceneId, string playerDbref)
		=> _accessor.WriteAsync<FoundResult<SceneMember>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is not { } scene || DbrefNumber(playerDbref) is not { } player) return new NotFound();
			var key = Keys.Composite(id, player);
			var previous = tx.TryGet(_participants, key, out var bytes) ? Decode<SceneMemberRecord>(bytes) : null;
			if (previous is not null && OccupiesSeat(previous.Role)) return ProjectMember(tx, previous);
			var invited = scene.PendingInvitations.Contains(player);
			// A hidden scene (private and invite-only, or private and ended) is not there for anyone outside its
			// list, so it is missing rather than refused: a refusal would say it exists.
			if (!scene.IsPublic && (IsInviteOnly(scene) || scene.Status is FinishedStatus or CancelledStatus)
				&& previous is null && !invited && scene.OwnerDbref != player) return new NotFound();
			if (IsInviteOnly(scene) && !invited && scene.OwnerDbref != player) return new Error<string>("This scene is invite-only. Ask its owner for an invitation.");
			var cap = PlayerCap(scene);
			if (cap > 0 && SceneMembers(tx, id).Count(m => OccupiesSeat(m.Role)) >= cap)
				return new Error<string>("This scene has reached its player cap.");
			var member = previous ?? new SceneMemberRecord
			{
				SceneId = id, MemberDbref = player, MemberName = ObjectName(tx, player) ?? "", GrantedAt = UtcMillis()
			};
			member.Role = scene.OwnerDbref == player ? "owner" : "participant";
			if (scene.PendingInvitations.Remove(player)) tx.Put(_scenes, Keys.Str(id), Encode(scene));
			tx.Put(_participants, key, Encode(member));
			AddIndex(tx, MemberIndexKey(player), id);
			return ProjectMember(tx, member);
		}).AsTask();

	public Task<FoundResult<SceneMember>> AddMemberAsync(string sceneId, string playerDbref, string role)
		=> _accessor.WriteAsync<FoundResult<SceneMember>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is not { } scene || DbrefNumber(playerDbref) is not { } player)
			{
				return new NotFound();
			}

			var cap = PlayerCap(scene);
			if (OccupiesSeat(role) && cap > 0 && !SceneMembers(tx, id).Any(m => m.MemberDbref == player && OccupiesSeat(m.Role))
				&& SceneMembers(tx, id).Count(m => OccupiesSeat(m.Role)) >= cap) return new Error<string>("This scene has reached its player cap.");

			var key = Keys.Composite(id, player);
			var name = ObjectName(tx, player) ?? "";

			// Update in place rather than replace. This row does not only carry the role: IsCurrent IS
			// the player's focus and ShowAs is their +scene/as persona, so recreating it would silently
			// reset both — and nearly every owner verb acts on scenefocus(%#).
			SceneMemberRecord member;
			if (tx.TryGet(_participants, key, out var existing))
			{
				member = Decode<SceneMemberRecord>(existing);
				member.Role = role ?? "";
				member.MemberName = name;
			}
			else
			{
				member = new SceneMemberRecord
				{
					SceneId = id,
					MemberDbref = player,
					MemberName = name,
					Role = role ?? "",
					ShowAs = "",
					IsCurrent = false,
					GrantedAt = UtcMillis()
				};
				AddIndex(tx, MemberIndexKey(player), id);
			}

			tx.Put(_participants, key, Encode(member));
			return ProjectMember(tx, member);
		}).AsTask();

	public Task<Found<OkNone>> RemoveMemberAsync(string sceneId, string playerDbref)
		=> _accessor.WriteAsync<Found<OkNone>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is null)
			{
				return new NotFound();
			}
			if (DbrefNumber(playerDbref) is not { } player)
			{
				return new OkNone();
			}

			tx.Delete(_participants, Keys.Composite(id, player));
			RemoveIndex(tx, MemberIndexKey(player), id);
			return new OkNone();
		}).AsTask();

	public Task<Found<IReadOnlyList<SceneMember>>> GetMembersAsync(string sceneId, string? role = null)
		=> Task.FromResult(_accessor.Read<Found<IReadOnlyList<SceneMember>>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is null)
			{
				return new NotFound();
			}

			var members = SceneMembers(tx, id)
				.Where(m => string.IsNullOrWhiteSpace(role) || string.Equals(m.Role, role, StringComparison.Ordinal))
				.Select(m => ProjectMember(tx, m))
				.ToList();
			return members;
		}));

	public Task<Found<SceneMember>> GetMemberAsync(string sceneId, string playerDbref)
		=> Task.FromResult(_accessor.Read<Found<SceneMember>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is null || DbrefNumber(playerDbref) is not { } player)
			{
				return new NotFound();
			}

			return tx.TryGet(_participants, Keys.Composite(id, player), out var bytes)
				? ProjectMember(tx, Decode<SceneMemberRecord>(bytes))
				: new NotFound();
		}));

	public Task<Found<OkNone>> SetFocusAsync(string playerDbref, string? sceneId = null)
		=> _accessor.WriteAsync<Found<OkNone>>(tx =>
		{
			if (DbrefNumber(playerDbref) is not { } player)
			{
				return new NotFound();
			}

			// Clear the focus flag on every membership the player holds first, so a re-focus that then
			// fails leaves them with no current scene rather than two.
			foreach (var id in MemberScenes(tx, player))
			{
				var key = Keys.Composite(id, player);
				if (!tx.TryGet(_participants, key, out var bytes))
				{
					continue;
				}

				var existing = Decode<SceneMemberRecord>(bytes);
				if (!existing.IsCurrent)
				{
					continue;
				}

				existing.IsCurrent = false;
				tx.Put(_participants, key, Encode(existing));
			}

			if (string.IsNullOrWhiteSpace(sceneId))
			{
				return new OkNone();
			}

			var target = BareId(sceneId);
			if (ReadScene(tx, target) is null)
			{
				return new NotFound();
			}

			// Focusing a player who is not yet in the cast auto-creates a role-less membership so the
			// focus sticks; a bare update would no-op and leave them with no current scene.
			var memberKey = Keys.Composite(target, player);
			SceneMemberRecord member;
			if (tx.TryGet(_participants, memberKey, out var found))
			{
				member = Decode<SceneMemberRecord>(found);
			}
			else
			{
				member = new SceneMemberRecord
				{
					SceneId = target,
					MemberDbref = player,
					MemberName = ObjectName(tx, player) ?? "",
					Role = "",
					ShowAs = "",
					GrantedAt = UtcMillis()
				};
				AddIndex(tx, MemberIndexKey(player), target);
			}

			member.IsCurrent = true;
			tx.Put(_participants, memberKey, Encode(member));
			return new OkNone();
		}).AsTask();

	public Task<Found<SceneModel>> GetCurrentSceneAsync(string playerDbref)
		=> Task.FromResult(_accessor.Read<Found<SceneModel>>(tx =>
		{
			if (DbrefNumber(playerDbref) is not { } player)
			{
				return new NotFound();
			}

			foreach (var id in MemberScenes(tx, player))
			{
				if (tx.TryGet(_participants, Keys.Composite(id, player), out var bytes)
						&& Decode<SceneMemberRecord>(bytes).IsCurrent
						&& ReadScene(tx, id) is { } scene)
				{
					return ProjectScene(tx, scene);
				}
			}

			return new NotFound();
		}));

	public Task<Found<SceneMember>> SetShowAsAsync(string sceneId, string playerDbref, string showAs)
		=> _accessor.WriteAsync<Found<SceneMember>>(tx =>
		{
			var id = BareId(sceneId);
			if (ReadScene(tx, id) is null || DbrefNumber(playerDbref) is not { } player)
			{
				return new NotFound();
			}

			var key = Keys.Composite(id, player);
			if (!tx.TryGet(_participants, key, out var bytes))
			{
				return new NotFound();
			}

			var member = Decode<SceneMemberRecord>(bytes);
			member.ShowAs = showAs ?? "";
			tx.Put(_participants, key, Encode(member));
			return ProjectMember(tx, member);
		}).AsTask();

	#endregion

	#region ISceneService — plots

	public Task<ScenePlot> UpsertPlotAsync(string? plotId, string title, string description, string ownerDbref)
		=> _accessor.WriteAsync(tx =>
		{
			var now = UtcMillis();
			var owner = DbrefNumber(ownerDbref);
			var id = string.IsNullOrWhiteSpace(plotId) ? Guid.NewGuid().ToString("N") : BareId(plotId);

			var plot = tx.TryGet(_plots, Keys.Str(id), out var bytes)
				? Decode<ScenePlotRecord>(bytes)
				: new ScenePlotRecord { Id = id, CreatedAt = now };

			plot.Title = title ?? "";
			plot.Description = description ?? "";
			plot.OwnerDbref = owner;
			plot.OwnerName = ObjectName(tx, owner) ?? "";
			plot.UpdatedAt = now;

			tx.Put(_plots, Keys.Str(id), Encode(plot));
			return ProjectPlot(tx, plot);
		}).AsTask();

	public Task<Found<ScenePlot>> GetPlotAsync(string plotId)
		=> Task.FromResult(_accessor.Read<Found<ScenePlot>>(tx
			=> tx.TryGet(_plots, Keys.Str(BareId(plotId)), out var bytes)
				? ProjectPlot(tx, Decode<ScenePlotRecord>(bytes))
				: new NotFound()));

	public Task<Found<OkNone>> LinkSceneToPlotAsync(string plotId, string sceneId)
		=> _accessor.WriteAsync<Found<OkNone>>(tx =>
		{
			var plot = BareId(plotId);
			var scene = BareId(sceneId);
			if (!tx.TryGet(_plots, Keys.Str(plot), out _) || ReadScene(tx, scene) is null)
			{
				return new NotFound();
			}

			LinkPlot(tx, plot, scene);
			return new OkNone();
		}).AsTask();

	public Task<Found<OkNone>> UnlinkSceneFromPlotAsync(string plotId, string sceneId)
		=> _accessor.WriteAsync<Found<OkNone>>(tx =>
		{
			var plot = BareId(plotId);
			var scene = BareId(sceneId);
			if (!tx.TryGet(_plots, Keys.Str(plot), out _) || ReadScene(tx, scene) is null)
			{
				return new NotFound();
			}

			RemoveIndex(tx, PlotIndexKey(plot), scene);
			return new OkNone();
		}).AsTask();

	#endregion

	#region Internals — keys, ids and indexes

	private long UtcMillis() => _clock.GetUtcNow().ToUnixTimeMilliseconds();

	private static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);

	private static T Decode<T>(byte[] bytes) => JsonSerializer.Deserialize<T>(bytes, JsonOptions)!;

	/// <summary>
	/// The bare storage key for an id a caller may spell any of the ways ids have been written —
	/// <c>1</c>, <c>scene:1</c> or <c>node_sharp_sys_scene_scenes/1</c>. Only the last segment is ours.
	/// </summary>
	private static string BareId(string? id)
	{
		if (string.IsNullOrWhiteSpace(id))
		{
			return "";
		}

		var trimmed = id.Trim();
		var separator = trimmed.LastIndexOfAny([':', '/']);
		return separator < 0 ? trimmed : trimmed[(separator + 1)..];
	}

	/// <summary>The numeric object key behind a dbref string (<c>#5</c>), or null if blank/unparseable.</summary>
	private static long? DbrefNumber(string? dbref)
		=> string.IsNullOrWhiteSpace(dbref)
			? null
			: DBRef.TryParse(dbref, out var parsed) && parsed.HasValue ? parsed.Value.Number : null;

	private static byte[] PoseKey(string sceneId, uint seq) => Keys.Composite(sceneId, "", seq);

	private static byte[] ScenePosePrefix(string sceneId) => Keys.Concat(Keys.Str(sceneId), Keys.Sep, Keys.Sep);

	private static byte[] StatusIndexKey(string status) => Keys.Composite(IdxStatusKind, status);

	private static byte[] RoomIndexKey(long dbref) => Keys.Concat(Keys.Str(IdxRoomKind), Keys.Sep, Keys.Dbref(dbref));

	private static byte[] MemberIndexKey(long dbref) => Keys.Concat(Keys.Str(IdxMemberKind), Keys.Sep, Keys.Dbref(dbref));

	private static byte[] PlotIndexKey(string plotId) => Keys.Composite(IdxPlotKind, plotId);

	private void AddIndex(ITx tx, byte[] indexKey, string sceneId) => tx.Put(_sceneIdx, indexKey, Keys.Str(sceneId));

	private void RemoveIndex(ITx tx, byte[] indexKey, string sceneId) => tx.Delete(_sceneIdx, indexKey, Keys.Str(sceneId));

	/// <summary>Idempotent scene → plot membership; the index row is the whole link.</summary>
	private void LinkPlot(ITx tx, string plotId, string sceneId)
	{
		if (tx.TryGet(_plots, Keys.Str(plotId), out _))
		{
			AddIndex(tx, PlotIndexKey(plotId), sceneId);
		}
	}

	private long NextCounter(ITx tx, string name)
	{
		var key = Keys.Str(name);
		var next = (tx.TryGet(_meta, key, out var bytes) ? Keys.ReadDbref(bytes) : 0) + 1;
		tx.Put(_meta, key, Keys.Dbref(next));
		return next;
	}

	private uint NextPoseSeq(ITx tx, string sceneId)
	{
		var key = Keys.Composite(PoseSeqCounter, sceneId);
		var next = (tx.TryGet(_meta, key, out var bytes) ? Keys.ReadDbref(bytes) : 0) + 1;
		tx.Put(_meta, key, Keys.Dbref(next));
		return (uint)next;
	}

	private void SetPoseSeq(ITx tx, string sceneId, uint highest)
		=> tx.Put(_meta, Keys.Composite(PoseSeqCounter, sceneId), Keys.Dbref(highest));

	private static bool ParseBool(string value) =>
		value.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";

	/// <summary>The 4-byte big-endian sequence a <c>scene.pose</c>/<c>scene.log</c> key ends with.</summary>
	private static uint SeqOf(byte[] key) => BinaryPrimitives.ReadUInt32BigEndian(key.AsSpan(^4));

	#endregion

	#region Internals — reads

	private SceneRecord? ReadScene(ITx tx, string sceneId) =>
		sceneId.Length > 0 && tx.TryGet(_scenes, Keys.Str(sceneId), out var bytes)
			? Decode<SceneRecord>(bytes)
			: null;

	private List<SceneRecord> ScenesByIndex(ITx tx, byte[] indexKey) =>
		tx.Dups(_sceneIdx, indexKey)
			.Select(id => Keys.ReadStr(id))
			.Distinct(StringComparer.Ordinal)
			.Select(id => ReadScene(tx, id))
			.OfType<SceneRecord>()
			.ToList();

	private List<string> MemberScenes(ITx tx, long player) =>
		tx.Dups(_sceneIdx, MemberIndexKey(player))
			.Select(id => Keys.ReadStr(id))
			.Distinct(StringComparer.Ordinal)
			.ToList();

	private (byte[] Key, byte[] Value, ScenePoseRecord Pose)? ReadPose(ITx tx, string poseId)
	{
		if (poseId.Length == 0 || !tx.TryGet(_poseIdx, Keys.Str(poseId), out var poseKey))
		{
			return null;
		}

		return tx.TryGet(_poses, poseKey, out var value) ? (poseKey, value, Decode<ScenePoseRecord>(value)) : null;
	}

	/// <summary>A scene's poses in chain order — the key's trailing sequence IS the order.</summary>
	private List<(byte[] Key, byte[] Value, ScenePoseRecord Pose)> ScenePoses(ITx tx, string sceneId) =>
		tx.Range(_poses, ScenePosePrefix(sceneId))
			.Select(e => (e.Key, e.Value, Decode<ScenePoseRecord>(e.Value)))
			.ToList();

	/// <summary>A scene's non-deleted pose records, unprojected; null when the scene itself is missing.</summary>
	private List<ScenePoseRecord>? LivePoseRecords(ITx tx, string sceneId) =>
		ReadScene(tx, sceneId) is null
			? null
			: ScenePoses(tx, sceneId)
				.Where(e => !e.Pose.IsDeleted)
				.Select(e => e.Pose)
				.ToList();

	private List<SceneMemberRecord> SceneMembers(ITx tx, string sceneId) =>
		tx.Range(_participants, Keys.Concat(Keys.Str(sceneId), Keys.Sep))
			.Select(e => Decode<SceneMemberRecord>(e.Value))
			.ToList();

	private static byte[] PoseLogPrefix(string poseId) => Keys.Concat(Keys.Str(poseId), Keys.Sep, Keys.Sep);

	/// <summary>A pose's content versions, oldest first.</summary>
	private List<(byte[] Key, uint Seq, ScenePoseEditRecord Record)> PoseEdits(ITx tx, string poseId) =>
		tx.Range(_log, PoseLogPrefix(poseId))
			.Select(e => (e.Key, SeqOf(e.Key), Decode<ScenePoseEditRecord>(e.Value)))
			.ToList();

	/// <summary>
	/// The version a pose currently shows, read by its key, and how many versions it has, read off the last
	/// key of its log. A log's sequences are always exactly 1..N — a pose starts with version 1, and an edit
	/// first drops every version past the pointer and then writes pointer + 1 — so the highest sequence is
	/// the count, and neither depends on how long the history is.
	/// </summary>
	private (int Count, ScenePoseEditRecord? Current) CurrentEdit(ITx tx, string poseId, uint currentSeq)
	{
		var current = tx.TryGet(_log, Keys.Composite(poseId, "", currentSeq), out var bytes)
			? Decode<ScenePoseEditRecord>(bytes)
			: null;
		var count = tx.RangeReverse(_log, PoseLogPrefix(poseId)).Select(entry => (int)SeqOf(entry.Key)).FirstOrDefault();
		return (count, current);
	}

	/// <summary>The live object's name at <paramref name="dbref"/>, or null when there is no such object.</summary>
	private string? ObjectName(ITx tx, long? dbref) =>
		dbref is { } number && tx.TryGet(_objects, Keys.Dbref(number), out var bytes)
			? Decode<ObjectNameRecord>(bytes).Name
			: null;

	/// <summary>The dbref as the models spell it, or null when the object it named is gone.</summary>
	private string? LiveDbref(ITx tx, long? dbref) =>
		dbref is { } number && tx.TryGet(_objects, Keys.Dbref(number), out _) ? $"#{number}" : null;

	#endregion

	#region Internals — writes and projections

	private void WriteEdit(ITx tx, string poseId, uint seq, long? editor, string editorName, string? content, long now)
	{
		var split = ScenePoseContent.Split(content);
		tx.Put(_log, Keys.Composite(poseId, "", seq), Encode(new ScenePoseEditRecord
		{
			Id = Guid.NewGuid().ToString("N"),
			PoseId = poseId,
			Content = split.Plain,
			Markup = split.Markup,
			EditorDbref = editor,
			EditorName = editorName,
			EditedAt = now
		}));
	}

	private Task<FoundResult<ScenePose>> MoveEditPointerAsync(string poseId, int step, string atEnd)
		=> _accessor.WriteAsync<FoundResult<ScenePose>>(tx =>
		{
			if (ReadPose(tx, BareId(poseId)) is not { } found)
			{
				return new NotFound();
			}

			var pose = found.Pose;
			var edits = PoseEdits(tx, pose.Id);
			var index = edits.FindIndex(e => e.Seq == pose.CurrentEditSeq);
			if (index < 0)
			{
				return new Error<string>("No edit history for this pose.");
			}

			var target = index + step;
			if (target < 0 || target >= edits.Count)
			{
				return new Error<string>(atEnd);
			}

			pose.CurrentEditSeq = edits[target].Seq;
			tx.Put(_poses, found.Key, Encode(pose));
			return ProjectPose(tx, pose);
		}).AsTask();

	private SceneModel ProjectScene(ITx tx, SceneRecord rec) => new(
		Id: rec.Id,
		Status: rec.Status,
		IsPublic: rec.IsPublic,
		IsTempRoom: rec.IsTempRoom,
		ScheduledFor: rec.ScheduledFor,
		StartedAt: rec.StartedAt,
		LastActivityAt: rec.LastActivityAt,
		PoseCount: rec.PoseCount,
		OwnerDbref: LiveDbref(tx, rec.OwnerDbref),
		OwnerName: rec.OwnerName,
		StarterDbref: LiveDbref(tx, rec.StarterDbref),
		StarterName: rec.StarterName,
		RoomDbref: LiveDbref(tx, rec.RoomDbref),
		RoomName: rec.RoomName,
		Meta: rec.Meta);

	private ScenePose ProjectPose(ITx tx, ScenePoseRecord rec)
	{
		var (versions, current) = CurrentEdit(tx, rec.Id, rec.CurrentEditSeq);
		// "Edited" iff more than one version exists — an unedited pose reports no editor at all. A pose
		// showing a version past the first was edited even when retention has purged every older one.
		var edited = current is not null && (versions > 1 || rec.CurrentEditSeq > 1);

		return new ScenePose(
			Id: rec.Id,
			SceneId: rec.SceneId,
			AuthorDbref: LiveDbref(tx, rec.AuthorDbref),
			AuthorName: rec.AuthorName,
			ShowAsName: rec.ShowAsName,
			OriginDbref: LiveDbref(tx, rec.OriginDbref),
			OriginName: rec.OriginName,
			Source: rec.Source,
			Tags: rec.Tags,
			Meta: rec.Meta,
			CreatedAt: rec.CreatedAt,
			IsDeleted: rec.IsDeleted,
			Content: current?.Content ?? "",
			Markup: current?.Markup ?? "",
			EditCount: Math.Max(1, versions),
			LastEditedAt: edited ? current!.EditedAt : null,
			LastEditorDbref: edited ? LiveDbref(tx, current!.EditorDbref) : null,
			LastEditorName: edited ? current!.EditorName : null,
			Type: rec.Type);
	}

	private ScenePoseEdit ProjectEdit(ITx tx, ScenePoseEditRecord rec) => new(
		Id: rec.Id,
		PoseId: rec.PoseId,
		Content: rec.Content,
		Markup: rec.Markup,
		EditorDbref: LiveDbref(tx, rec.EditorDbref),
		EditorName: rec.EditorName,
		EditedAt: rec.EditedAt);

	private SceneMember ProjectMember(ITx tx, SceneMemberRecord rec) => new(
		SceneId: rec.SceneId,
		MemberDbref: LiveDbref(tx, rec.MemberDbref),
		MemberName: rec.MemberName,
		Role: rec.Role,
		ShowAs: rec.ShowAs,
		IsCurrent: rec.IsCurrent,
		GrantedAt: rec.GrantedAt);

	private ScenePlot ProjectPlot(ITx tx, ScenePlotRecord rec) => new(
		Id: rec.Id,
		Title: rec.Title,
		Description: rec.Description,
		OwnerDbref: LiveDbref(tx, rec.OwnerDbref),
		OwnerName: rec.OwnerName,
		CreatedAt: rec.CreatedAt,
		UpdatedAt: rec.UpdatedAt);

	#endregion
}
