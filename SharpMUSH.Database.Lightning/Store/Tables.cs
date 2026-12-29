using SharpMUSH.Database.Lightning.Records;
using SharpMUSH.Library.Models.Portal.Navigation;
using SharpMUSH.Library.Models.Portal.Onboarding;
using SharpMUSH.Library.Plugins.Storage.Lightning;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// The schema. Every table the provider touches is declared here so the store can open them all at
/// startup and the delete cascade can enumerate the edge pairs. Names are stable on disk; renaming one
/// is a migration. Plugin-owned tables are not declared here at all: they are opened on first use through
/// the accessor and tracked by the store itself, so <see cref="All"/> stays the core schema.
/// </summary>
public static class Tables
{
	public static readonly TableDef Meta = TableDef.Node("meta");
	/// <summary><see cref="Meta"/>'s <c>mig:&lt;id&gt;</c> rows. See <c>Migration/MigrationMarks.cs</c>.</summary>
	public static readonly RecordTable<MigrationRecord> MetaMigrations = Meta.Holding(Codec.Types.MigrationRecord);
	/// <summary><see cref="Meta"/>'s compression dictionary state rows, one per kind. See <c>LightningDatabase.ValueCompression.cs</c>.</summary>
	public static readonly RecordTable<DictionaryStateRecord> MetaDictionaryStates = Meta.Holding(Codec.Types.DictionaryStateRecord);
	/// <summary><see cref="Meta"/>'s compression dictionary training runs.</summary>
	public static readonly RecordTable<DictionaryRunRecord> MetaDictionaryRuns = Meta.Holding(Codec.Types.DictionaryRunRecord);
	public static readonly RecordTable<ObjectRecord> Obj = TableDef.Node("obj").Holding(Codec.Types.ObjectRecord);
	/// <summary><see cref="Obj"/> read as the header fields alone, which skips decoding the rest of the row.</summary>
	public static readonly RecordTable<ObjectHeaderRecord> ObjHeader = Obj.Def.Holding(Codec.Types.ObjectHeaderRecord);
	public static readonly TableDef ObjName = TableDef.Index("obj.name", duplicates: true, fixedDuplicates: true);
	/// <summary>Object type + 0x00 → dbref, so enumerating one type (every player) reads only that type's rows.</summary>
	public static readonly TableDef ObjType = TableDef.Index("obj.type", duplicates: true, fixedDuplicates: true);
	/// <summary>The recover list: a destroyed object's number → its row and relations (<c>RecoverRecord</c>). Its attributes
	/// and expanded data stay under the number in their own tables. See <c>LightningDatabase.RecoverList.cs</c>.</summary>
	public static readonly RecordTable<RecoverRecord> Recover = TableDef.Node("recover").Holding(Codec.Types.RecoverRecord);
	/// <summary>The free numbers in the order the allocator takes them: freed time (unix ms) then number, both big-endian →
	/// nothing. See <c>LightningDatabase.FreeNumbers.cs</c>.</summary>
	public static readonly TableDef FreeByTime = TableDef.Node("free.time");
	/// <summary>A free number → when it was freed, so taking one by number finds its <see cref="FreeByTime"/> key.</summary>
	public static readonly TableDef FreeByNumber = TableDef.Node("free.num");
	public static readonly RecordTable<AttrMetaRecord> AttrMeta = TableDef.Node("attr.meta").Holding(Codec.Types.AttrMetaRecord);
	/// <summary>Id sets: dbref + 0x00 + set name + 0x00 + <see cref="IdBlockKey"/> → which of the block's 1,024 ids are in
	/// (<see cref="IdBlock"/>). See <c>LightningDatabase.IdSets.cs</c>.</summary>
	public static readonly TableDef IdSet = TableDef.Node("id.set");
	/// <summary>Defined id set names: name → the owner's number and creation time.</summary>
	public static readonly TableDef IdSetDefinition = TableDef.Node("id.def");
	public static readonly TableDef AttrVal = TableDef.Node("attr.val");
	public static readonly RecordTable<AttributeFlagRecord> AttrFlag = TableDef.Node("attr.flag").Holding(Codec.Types.AttributeFlagRecord);
	public static readonly RecordTable<AttributeEntryRecord> AttrEntry = TableDef.Node("attr.entry").Holding(Codec.Types.AttributeEntryRecord);
	/// <summary>Dbref → how many attribute nodes (branches included) it holds in <see cref="AttrMeta"/>, for <c>max_attrs_per_obj</c>.</summary>
	public static readonly TableDef AttrCount = TableDef.Node("attr.count");
	/// <summary>Attribute indexes: UPPER(long name) + 0x00 + the folded value (cut at a character boundary) → dbref
	/// duplicates, so one value's objects are one duplicate run in dbref order. See <c>LightningDatabase.AttributeIndex.cs</c>.</summary>
	public static readonly TableDef AttrIdx = TableDef.Index("attr.idx", duplicates: true, fixedDuplicates: true);
	/// <summary>An indexed copy's own key (<c>Keys.Attr</c>) → the value parts it is listed under in <see cref="AttrIdx"/>,
	/// so a rewrite or a delete finds its old entries with one read, and a wipe or a destroy with the prefix its attributes use.</summary>
	public static readonly TableDef AttrIdxOf = TableDef.Node("attr.idx.of");
	/// <summary>An object's number → the keys (<c>Keys.Attr</c>) of the attributes that list its objid, for attributes that
	/// store object IDs only. See <c>LightningDatabase.ObjidLists.cs</c>.</summary>
	public static readonly TableDef AttrObjid = TableDef.Index("attr.objid", duplicates: true);
	/// <summary>Account buckets as development builds before account attributes wrote them: account key + 0x00 + name →
	/// the JSON as UTF-8. Read only by the migration that moves them onto the accounts' holders
	/// (<c>LightningDatabase.AccountBucketMigration.cs</c>); a row it could not move stays.</summary>
	public static readonly TableDef AccountBucket = TableDef.Node("acct.bucket");
	public static readonly RecordTable<FlagRecord> Flag = TableDef.Node("flag").Holding(Codec.Types.FlagRecord);
	public static readonly RecordTable<PowerRecord> Power = TableDef.Node("power").Holding(Codec.Types.PowerRecord);

	public static readonly (TableDef Forward, TableDef Reverse) Location = TableDef.Edge("loc", fixedDuplicates: true);
	public static readonly (TableDef Forward, TableDef Reverse) Home = TableDef.Edge("home", fixedDuplicates: true);
	public static readonly (TableDef Forward, TableDef Reverse) Owner = TableDef.Edge("owner", fixedDuplicates: true);
	public static readonly (TableDef Forward, TableDef Reverse) Parent = TableDef.Edge("parent", fixedDuplicates: true);
	public static readonly (TableDef Forward, TableDef Reverse) Zone = TableDef.Edge("zone", fixedDuplicates: true);
	/// <summary>An object → the zones it is in after its first (<see cref="Zone"/>), in the order they were added: their
	/// numbers, eight bytes each, end to end. Absent for an object in one zone or none. See <c>LightningDatabase.Zones.cs</c>.</summary>
	public static readonly TableDef ZoneMore = TableDef.Node("zone.more");
	/// <summary>A zone → the objects that hold it in <see cref="ZoneMore"/>.</summary>
	public static readonly TableDef ZoneMoreReverse = TableDef.Index("r.zone.more", duplicates: true, fixedDuplicates: true);
	public static readonly (TableDef Forward, TableDef Reverse) Exit = TableDef.Edge("exit", fixedDuplicates: true);
	public static readonly (TableDef Forward, TableDef Reverse) ObjFlag = TableDef.Edge("flag", fixedDuplicates: false);
	public static readonly (TableDef Forward, TableDef Reverse) ObjPower = TableDef.Edge("power", fixedDuplicates: false);
	public static readonly (TableDef Forward, TableDef Reverse) AccountChar = TableDef.Edge("acct.char", fixedDuplicates: false);
	/// <summary>Object → the role slugs assigned to it; the reverse finds a role's holders.</summary>
	public static readonly (TableDef Forward, TableDef Reverse) ObjRole = TableDef.Edge("obj.role", fixedDuplicates: false);

	public static readonly TableDef RevLocation = Location.Reverse;

	public static readonly RecordTable<ChannelRecord> Chan = TableDef.Node("chan").Holding(Codec.Types.ChannelRecord);
	public static readonly RecordTable<ChannelMemberRecord> ChanMember = TableDef.Node("chan.member").Holding(Codec.Types.ChannelMemberRecord);
	public static readonly TableDef RevChanMember = TableDef.Index("r.chan.member", duplicates: true);
	public static readonly TableDef Mail = TableDef.Node("mail");
	public static readonly TableDef MailBox = TableDef.Index("mail.box");
	public static readonly TableDef MailSent = TableDef.Index("mail.sent");
	public static readonly TableDef MailCount = TableDef.Node("mail.count");
	/// <summary>Recipient + folder + 0x00 + mail id → empty: one folder of one mailbox as a contiguous, id-ordered range.</summary>
	public static readonly TableDef MailFolder = TableDef.Index("mail.folder");
	/// <summary>Sender + recipient + mail id → empty: what one sender sent one recipient, id-ordered.</summary>
	public static readonly TableDef MailSentTo = TableDef.Index("mail.sent.to");
	/// <summary>Thread id (16 bytes, big-endian) + mail id → empty: every copy of one conversation, id-ordered.</summary>
	public static readonly TableDef MailThread = TableDef.Index("mail.thread");
	public static readonly RecordTable<MailAliasRecord> MailAlias = TableDef.Node("malias").Holding(Codec.Types.MailAliasRecord);
	public static readonly RecordTable<OnboardingProgress> OnboardingProgress = TableDef.Node("onboarding.progress").Holding(Codec.Types.OnboardingProgress);
	public static readonly RecordTable<AccountRecord> Account = TableDef.Node("account").Holding(Codec.Types.AccountRecord);
	/// <summary>Canonical length-prefixed registration/issuer/subject SHA-256 digest to full identity record.</summary>
	public static readonly RecordTable<ExternalIdentityRecord> ExternalIdentity = TableDef.Node("acct.external").Holding(Codec.Types.ExternalIdentityRecord);
	public static readonly TableDef ExternalIdentityByAccount = TableDef.Index("acct.external.acct", duplicates: true);
	public static readonly TableDef AccountEmail = TableDef.Index("account.email");
	public static readonly TableDef AccountUser = TableDef.Index("account.user");
	public static readonly TableDef AccountRole = TableDef.Index("e.acct.role", duplicates: true);
	/// <summary>Account key → its per-account permission overrides (scope → state), one record per account.</summary>
	public static readonly RecordTable<Dictionary<string, int>> AccountPermission = TableDef.Node("acct.perm").Holding(Codec.Types.DictionaryStringInt32);
	/// <summary>Account key → the reach of each of its overrides that has one (scope → role slug), one record per account.</summary>
	public static readonly RecordTable<Dictionary<string, string>> AccountPermissionReach = TableDef.Node("acct.perm.reach").Holding(Codec.Types.DictionaryStringString);
	/// <summary>Account key → its ban (reason, who, when, until when); absent when the account is not banned.</summary>
	public static readonly RecordTable<AccountBanRecord> AccountBan = TableDef.Node("acct.ban").Holding(Codec.Types.AccountBanRecord);
	/// <summary>SHA-256 of a passkey's credential id → the passkey; see <c>LightningDatabase.Passkeys.cs</c>.</summary>
	public static readonly RecordTable<AccountPasskeyRecord> AccountPasskey = TableDef.Node("acct.passkey").Holding(Codec.Types.AccountPasskeyRecord);
	/// <summary>Account key → the credential-id hashes of its passkeys.</summary>
	public static readonly TableDef AccountPasskeyByAccount = TableDef.Index("acct.passkey.acct", duplicates: true);
	/// <summary>SHA-256 of a web push endpoint → the subscription; see <c>LightningDatabase.PushSubscriptions.cs</c>.</summary>
	public static readonly RecordTable<PushSubscriptionRecord> PushSubscription = TableDef.Node("push.sub").Holding(Codec.Types.PushSubscriptionRecord);
	/// <summary>Account key → the endpoint hashes of its push subscriptions.</summary>
	public static readonly TableDef PushSubscriptionByAccount = TableDef.Index("push.sub.acct", duplicates: true);
	/// <summary>Object dbref → the permission overrides set on it (scope → state), one record per object.</summary>
	public static readonly RecordTable<Dictionary<string, int>> ObjPermission = TableDef.Node("obj.perm").Holding(Codec.Types.DictionaryStringInt32);
	/// <summary>Object dbref → the reach of each of its overrides that has one (scope → role slug), one record per object.</summary>
	public static readonly RecordTable<Dictionary<string, string>> ObjPermissionReach = TableDef.Node("obj.perm.reach").Holding(Codec.Types.DictionaryStringString);
	public static readonly RecordTable<SessionRecord> Session = TableDef.Node("session").Holding(Codec.Types.SessionRecord);
	/// <summary>SHA-256 token digest to token-free session authority, updated with the session in the same transaction.</summary>
	public static readonly RecordTable<SessionRecord> SessionDigest = TableDef.Node("session.digest").Holding(Codec.Types.SessionRecord);
	public static readonly TableDef SessionAccount = TableDef.Index("session.acct", duplicates: true);
	public static readonly TableDef SessionIp = TableDef.Index("session.ip", duplicates: true);
	/// <summary>Expiry-ordered session index: big-endian expiry millis + token → empty. The expired-session sweep reads its head.</summary>
	public static readonly TableDef SessionExpiry = TableDef.Index("session.exp");
	/// <summary>Client id → a registered app; see <c>LightningDatabase.OAuth.cs</c>.</summary>
	public static readonly RecordTable<OAuthClientRecord> OAuthClient = TableDef.Node("oauth.client").Holding(Codec.Types.OAuthClientRecord);
	/// <summary>Grant id → the grant a character gave an app.</summary>
	public static readonly RecordTable<OAuthGrantRecord> OAuthGrant = TableDef.Node("oauth.grant").Holding(Codec.Types.OAuthGrantRecord);
	/// <summary>Account key → the ids of the grants its characters gave.</summary>
	public static readonly TableDef OAuthGrantByAccount = TableDef.Index("oauth.grant.acct", duplicates: true);
	/// <summary>Character objid → the ids of the grants it gave, at most one per app.</summary>
	public static readonly TableDef OAuthGrantByCharacter = TableDef.Index("oauth.grant.char", duplicates: true);
	/// <summary>Client id → the ids of the grants made to it.</summary>
	public static readonly TableDef OAuthGrantByClient = TableDef.Index("oauth.grant.client", duplicates: true);
	/// <summary>SHA-256 of a code or token → what it was issued for.</summary>
	public static readonly RecordTable<OAuthTokenRecord> OAuthToken = TableDef.Node("oauth.token").Holding(Codec.Types.OAuthTokenRecord);
	/// <summary>Grant id → the hashes of the codes and tokens issued under it.</summary>
	public static readonly TableDef OAuthTokenByGrant = TableDef.Index("oauth.token.grant", duplicates: true);
	/// <summary>Expiry-ordered token index: big-endian expiry millis + hash → empty. The sweep reads its head.</summary>
	public static readonly TableDef OAuthTokenExpiry = TableDef.Index("oauth.token.exp");
	public static readonly RecordTable<ReadMarkerRecord> ReadMarker = TableDef.Node("read.marker").Holding(Codec.Types.ReadMarkerRecord);
	public static readonly RecordTable<PageLogRecord> PageLog = TableDef.Node("page.log").Holding(Codec.Types.PageLogRecord);
	public static readonly RecordTable<PageConversationRecord> PageConversation = TableDef.Node("page.conv").Holding(Codec.Types.PageConversationRecord);
	public static readonly TableDef PageConversationLatest = TableDef.Index("page.conv.latest");
	public static readonly TableDef PageLogTime = TableDef.Index("page.time");
	/// <summary>Feed kinds, by name.</summary>
	public static readonly RecordTable<FeedKindRecord> FeedKind = TableDef.Node("feed.kind").Holding(Codec.Types.FeedKindRecord);
	/// <summary>Feeds, by kind + 0x00 + key.</summary>
	public static readonly RecordTable<FeedRecord> Feed = TableDef.Node("feed").Holding(Codec.Types.FeedRecord);
	/// <summary>Feed lines, by kind + 0x00 + key + 0x00 + id, so a feed's lines are one range, oldest first.</summary>
	public static readonly TableDef FeedMessage = TableDef.Node("feed.msg");
	/// <summary>A feed line's id → its key in <see cref="FeedMessage"/>, so <c>feedmsg()</c> finds a line by id alone.</summary>
	public static readonly TableDef FeedMessageId = TableDef.Index("feed.msg.id");
	/// <summary>Feed members, by kind + 0x00 + key + 0x00 + dbref.</summary>
	public static readonly RecordTable<FeedMemberRecord> FeedMember = TableDef.Node("feed.member").Holding(Codec.Types.FeedMemberRecord);
	/// <summary>dbref + kind + 0x00 + key → nothing: the feeds an object is a member of, and what the object-delete cascade drops.</summary>
	public static readonly TableDef FeedMemberOf = TableDef.Index("feed.member.of");
	/// <summary>Taps, by kind (or <c>*</c>) + 0x00 + objid + 0x00 + attribute → nothing.</summary>
	public static readonly TableDef FeedTap = TableDef.Node("feed.tap");
	/// <summary>Staff actions: big-endian millis + big-endian sequence → the entry, so the log reads newest first and a date range is one key range.</summary>
	public static readonly RecordTable<AuditRecord> Audit = TableDef.Node("audit").Holding(Codec.Types.AuditRecord);
	/// <summary>Recorded rolls: big-endian id → the roll. Ids come from <c>next_roll</c> and only grow, so the table is in the order rolled.</summary>
	public static readonly RecordTable<RollRecord> Roll = TableDef.Node("roll").Holding(Codec.Types.RollRecord);
	/// <summary>Poses per character per UTC day: big-endian day number + big-endian dbref → counts, so a date range is one key range.</summary>
	public static readonly RecordTable<ActivityPlayerRecord> ActivityPlayer = TableDef.Node("activity.player").Holding(Codec.Types.ActivityPlayerRecord);
	/// <summary>Poses and scenes per room per UTC day: big-endian day number + big-endian dbref → counts and posers.</summary>
	public static readonly RecordTable<ActivityRoomRecord> ActivityRoom = TableDef.Node("activity.room").Holding(Codec.Types.ActivityRoomRecord);
	/// <summary>Big-endian dbref (character or room) → big-endian Unix millis of its latest pose.</summary>
	public static readonly TableDef ActivityLast = TableDef.Node("activity.last");
	public static readonly RecordTable<ServerStateRecord> State = TableDef.Node("state").Holding(Codec.Types.ServerStateRecord);
	public static readonly TableDef ExpandedObj = TableDef.Node("x.obj");
	public static readonly TableDef ExpandedSrv = TableDef.Node("x.srv");
	public static readonly RecordTable<WikiPageRecord> WikiPage = TableDef.Node("wiki.page").Holding(Codec.Types.WikiPageRecord);
	public static readonly TableDef WikiSlug = TableDef.Index("wiki.slug");
	public static readonly RecordTable<WikiRevisionRecord> WikiRev = TableDef.Node("wiki.rev").Holding(Codec.Types.WikiRevisionRecord);
	public static readonly RecordTable<WikiTranslationRecord> WikiTr = TableDef.Node("wiki.tr").Holding(Codec.Types.WikiTranslationRecord);
	/// <summary>Wiki list indexes; each value is the page's visibility (published byte + author), so a listing
	/// filters and pages without decoding a page row. See <c>LightningDatabase.Wiki.cs</c> for the key shapes.</summary>
	public static readonly TableDef WikiRecent = TableDef.Index("wiki.recent");
	public static readonly TableDef WikiByNamespace = TableDef.Index("wiki.ns");
	public static readonly TableDef WikiByCategory = TableDef.Index("wiki.cat");
	/// <summary>Published and draft page counts, in all and per category label. See <c>LightningDatabase.WikiCounts.cs</c>.</summary>
	public static readonly TableDef WikiCount = TableDef.Node("wiki.count");
	/// <summary>Page key → the visibility, namespace and categories a count reads, without the page's body.</summary>
	public static readonly TableDef WikiSummary = TableDef.Node("wiki.summary");
	/// <summary>Each author's drafts: author + 0x00 + page key → empty.</summary>
	public static readonly TableDef WikiDraft = TableDef.Index("wiki.draft");
	/// <summary>Title trigrams: three upper-cased code units + page key + locale → empty. See <c>LightningDatabase.WikiTitles.cs</c>.</summary>
	public static readonly TableDef WikiTitle = TableDef.Index("wiki.title");
	/// <summary>The fact index: property + 0x00 + typed value + page key → empty. See <c>LightningDatabase.WikiFactIndex.cs</c>.</summary>
	public static readonly TableDef WikiFact = TableDef.Index("wiki.fact");
	/// <summary>The properties facts may state, keyed by property id. See <c>LightningDatabase.WikiProperties.cs</c>.</summary>
	public static readonly RecordTable<WikiPropertyRecord> WikiProperty = TableDef.Node("wiki.prop").Holding(Codec.Types.WikiPropertyRecord);
	/// <summary>What a namespace, category or page requires, keyed by (scope, key). See <c>LightningDatabase.WikiRequirements.cs</c>.</summary>
	public static readonly RecordTable<WikiRequirementRecord> WikiRequirement = TableDef.Node("wiki.req").Holding(Codec.Types.WikiRequirementRecord);
	/// <summary>The categories pinned to the wiki home, keyed by category key. See <c>LightningDatabase.WikiPins.cs</c>.</summary>
	public static readonly TableDef WikiPin = TableDef.Node("wiki.pin");
	public static readonly TableDef Layout = TableDef.Node("layout");
	/// <summary>The forms the game has shown, by id: <c>form()</c> and <c>formtrigger()</c>. See <c>LightningDatabase.Forms.cs</c>.</summary>
	public static readonly RecordTable<FormRecord> Form = TableDef.Node("form").Holding(Codec.Types.FormRecord);
	/// <summary>The installed tile sets, by package + 0x00 + set id. See <c>LightningDatabase.TileSets.cs</c>.</summary>
	public static readonly RecordTable<TileSetRecord> TileSet = TableDef.Node("tile.set").Holding(Codec.Types.TileSetRecord);
	/// <summary>The pictures of the installed tile sets: the SHA-256 of a picture, in hex → its bytes.</summary>
	public static readonly TableDef TilePicture = TableDef.Node("tile.picture");

	/// <summary>The portal navigation layout: one row, <c>main</c>. See <c>LightningDatabase.NavLayout.cs</c>.</summary>
	public static readonly RecordTable<NavLayout> NavLayout = TableDef.Node("nav.layout").Holding(Codec.Types.NavLayout);
	public static readonly RecordTable<ApplicationRecord> App = TableDef.Node("app").Holding(Codec.Types.ApplicationRecord);
	public static readonly RecordTable<RoleRecord> Role = TableDef.Node("role").Holding(Codec.Types.RoleRecord);
	/// <summary>Custom permissions a game defines, keyed by scope.</summary>
	public static readonly RecordTable<CustomPermissionRecord> CustomPermission = TableDef.Node("perm.def").Holding(Codec.Types.CustomPermissionRecord);
	/// <summary>Categories of roles and custom permissions, keyed by lowercased name.</summary>
	public static readonly RecordTable<RoleCategoryRecord> RoleCategory = TableDef.Node("role.cat").Holding(Codec.Types.RoleCategoryRecord);
	public static readonly RecordTable<RoleCategoryRecord> PermissionCategory = TableDef.Node("perm.cat").Holding(Codec.Types.RoleCategoryRecord);
	public static readonly RecordTable<InstalledPackageRecord> Pkg = TableDef.Node("pkg").Holding(Codec.Types.InstalledPackageRecord);
	public static readonly RecordTable<PackageObjectRecord> PkgObj = TableDef.Node("pkg.obj").Holding(Codec.Types.PackageObjectRecord);
	public static readonly RecordTable<ManagedAttributeRecord> PkgAttr = TableDef.Node("pkg.attr").Holding(Codec.Types.ManagedAttributeRecord);
	public static readonly RecordTable<ManagedStructureRecord> PkgStruct = TableDef.Node("pkg.struct").Holding(Codec.Types.ManagedStructureRecord);
	/// <summary>The wiki pages a package owns, keyed by (package, namespace, slug), each with the fields it last wrote.</summary>
	public static readonly RecordTable<PackageWikiPageRecord> PkgWiki = TableDef.Node("pkg.wiki").Holding(Codec.Types.PackageWikiPageRecord);
	public static readonly RecordTable<PackageRemoteRecord> PkgRemote = TableDef.Node("pkg.remote").Holding(Codec.Types.PackageRemoteRecord);
	public static readonly RecordTable<PackageRevisionRecord> PkgRev = TableDef.Node("pkg.rev").Holding(Codec.Types.PackageRevisionRecord);
	public static readonly RecordTable<PackageDependencyRecord> PkgDep = TableDef.Index("pkg.dep", duplicates: true).Holding(Codec.Types.PackageDependencyRecord);

	public static readonly IReadOnlyList<TableDef> All = typeof(Tables)
		.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
		.SelectMany(f => f.GetValue(null) switch
		{
			TableDef t => [t],
			IRecordTable r => [r.Def],
			ValueTuple<TableDef, TableDef> pair => new[] { pair.Item1, pair.Item2 },
			_ => Array.Empty<TableDef>()
		})
		.Distinct()
		.ToArray();

	/// <summary>Every forward/reverse pair; the object-delete cascade walks all of them.</summary>
	public static IEnumerable<(TableDef Forward, TableDef Reverse)> EdgePairs =>
		All.Where(t => t.Kind == TableKind.ForwardEdge).Select(t => (t, t.Pair!));
}
