# Engine Data Trunk

Binding decisions for how the game engine reads and writes state, how services are wired, and
what the cache may assume. The portal decisions live in `architectural-decisions.md`; this
document covers the engine underneath them.

## 1. The Mediator is the data trunk

**Decision:** Every read and write of game state is a request type in `SharpMUSH.Library`
(`Queries/Database`, `Commands/Database`), handled by a handler in `SharpMUSH.Implementation`
that calls a store. Caching policy is declared on the request, not written in the handler:

- a query implements `ICacheable` and states its `CacheKey`, `CacheTags` and, derived from the
  tags, its `Profile` (`Object` for key-invalidated entries, `Tagged` for everything a tag can
  expire, `Scan` for bounded listings);
- a write implements `ICacheInvalidating` and states the keys and tags it removes; a write whose
  keys are only known from its result, such as a create allocating a dbref, also implements
  `ICacheInvalidatingByResult<T>`.

Three pipeline behaviours apply that policy: `QueryCachingBehavior`, `StreamQueryCachingBehavior`
and `CacheInvalidationBehavior`. No handler holds an `IFusionCache`. Anything that reads an
aggregate through the Mediator writes it only through the Mediator; a direct store write leaves
the cache stale for the entry's whole lifetime.

The object is the cache unit, and there is one instance of it in the process. Flags, powers and
locks load with the object node. Every other object-shaped result (a contents list, a location
answer, an owner, parent, zone or home, a lookup by name) is stored as the full object id it names, number and creation milliseconds
(`CachedObjectRef`, `CachedObjectRefs`), and resolved back through the object node cache on each
read via the objid-checking `GetObjectNodeQuery`, so a number recycled since the entry was stored
resolves to nothing rather than to the object that took its place; so it hands out the node cache's instance and nothing needs re-pointing when
that instance is mutated. Such a result still carries an `obj:#N` tag per object it names, because
the result itself can change when that object is written (a rename changes which player a name
finds). Each such type implements `IObjectShaped<T>` and says for itself which node it accepts. The
handler behind such a query reads refs, not objects: the store's ref projections
(`GetContentRefsAsync`, `GetZoneMemberRefsAsync`, `GetRelationRefAsync`, `GetLocationRefAsync`,
`GetPlayerRefsByNameOrAliasAsync`) decode only an object's type and creation time, and the handler
resolves each ref through `GetObjectNodeQuery`. A miss then builds each object once, in the node
cache, and the behaviour's own re-resolve is a hit. A loaded `SharpObject` is a snapshot; a handler that mutates one calls its
`With…`/`Without…` methods and invalidates the key.

**Why not decorators or per-method policy:** a caching decorator over the provider surface puts
keys and tags on 174 methods instead of 21 request types, and the audit that pins the fail-safe
rule (`CacheEntryProfileTests`) is only possible because policy is data on the request.

## 2. Stores, not one database interface

**Decision:** `ISharpDatabase` is a composite of per-aggregate store interfaces in
`SharpMUSH.Library/Stores`: `IDatabaseLifecycle`, `IObjectStore`, `IFlagAndPowerStore`,
`INavigationStore`, `IAttributeStore`, `IMailStore`, `IExpandedDataStore`, `IChannelStore`,
`IAccountStore`, `IServerStateStore`, `ISessionRecordStore`, `IReadMarkerStore`, `IPageLogStore`, `IFeedStore`. Each provider implements the
composite; each handler and service depends on the store it uses. The concrete provider is the
one registered singleton, and every interface it serves (the stores, `IWikiStore`,
`IRoleRegistryService`, the package, application and layout registries, the storage accessor)
is forwarded from it by a compile-checked registration, never by a cast. A service over a store
owns the rules that are not about storage: `WikiStoreService` normalises, renders and validates
before persistence. In the actual host its store-shaped transport is the concrete-only
`MediatorWikiStore`, which sends normalized data requests to handlers depending on the provider's
`IWikiStore`. The provider registration never resolves to the transport adapter. Standalone
in-memory fixtures can supply `InMemoryWikiStore` to the same facade without a server dependency.
Requirements freshness belongs to the tagged requirements query and requirement/page-deletion
commands, not to a facade-local authority memo. This transport does not establish the later
semantic wiki mutation, durable authorization or final-response fences.

Requests and store methods are two vocabularies kept in sync by hand. Small stores make drift
visible, and a handler that needs two stores says so in its constructor.

## 3. Providers know nothing above them

**Decision:** A provider maps storage to an aggregate. It takes no `IMediator` and no cache.
Relations another actor can change under an object (location, owner, parent, zone, home, a
room's drop-to, an exit's destination) resolve through `IObjectRelationLoader`, a seam owned by
`SharpMUSH.Library` and implemented in the host over the Mediator's cached, tagged queries. A
provider-built object memoises nothing about another object (`AsyncRelation<T>`), and an object
built by a query that did not project its flags and powers throws on first use rather than
falling back to a read.

## 4. No static service locator

**Decision:** `Commands` and `Functions` are ordinary DI-constructed classes whose command and
function methods are instance methods; the source generators emit a `Create(instance)` factory
that binds each entry to the instance. Services are non-null members, so no `Service!` appears
in a command. Plugin modules keep static methods and the generators keep emitting a static table
for those, which `PluginBase` reads by reflection.

## 5. Cycles resolve lazily, not through the bus

**Decision:** The lock service owns the boolean-expression parser, and the locate and attribute
services reach the lock service through permissions. A compiled lock reaches those services
through `ILockEvaluationServices`, whose implementation takes `Lazy<T>` for each and resolves
them on first use. `Lazy<>` is registered as an open generic (`LazyService<T>`). Requests whose
handler only called a service (`GetAttributeServiceQuery`, `LocateObjectQuery`,
`EvaluateLockQuery`, `EvaluateAttributeForLockQuery`) do not exist; the Mediator carries data
requests and events, not service calls.

## 6. Migration is awaited once, after the host is built

**Decision:** The provider's factory constructs it and nothing else. `Program` awaits
`IDatabaseLifecycle.Migrate()` immediately after `builder.Build()`, before any service that reads
the database is resolved. A hosted lifecycle hook is too late: the host constructs every hosted
service before it runs `StartingAsync`, and constructing them resolves the options factory,
which reads server data. Test hosts and benchmarks run `Program`, so they migrate the same way
and call nothing themselves.

## 7. Coherence is checked against factory-start invalidation epochs

**Decision:** FusionCache tag expiration remains enabled, but does not alone prove freshness:
concurrent tag-marker stores can complete in reverse order. Tagged scalar, object-reference and
stream entries therefore retain an immutable certificate containing the producing factory's start
epoch and its effective declared and dynamically discovered object tags. Every consumer checks
that certificate against `ObjectVersions` before serving the stored value or resolving its refs.
A stale entry is removed; a consumer answers once directly from the handler without recaching or
retrying. Only the call whose own factory produced the entry may return the source snapshot it
already read while racing the write. A caller that joined that factory has no such exemption.

`ObjectVersions` retains monotonic counts and last-change epochs in its existing object and tag
tables. Concurrent older bumps cannot regress a last-change epoch. Dynamic object tags are checked
against both explicit tag removal and the existing object-key invalidation stamp; discovering a
tag after loading the source does not grant it a newer start epoch. Unrelated tag changes do not
expire an entry.

The key-invalidated object node retains the same node instance and fail-safe policy inside a
factory-start certificate too. Its `obj:#N` tag belongs only to that certificate, not to
FusionCache's tags. A post-write reader can join a pre-write factory before it completes; its own
starting count is already current, so a caller-local count comparison cannot certify that answer.
The stored certificate rejects it, and the joining reader calls the handler once directly.
Every removal of `object:#N`, including removal of a stale fill after its store, bumps its count
before and after removal. The original factory caller may still return the snapshot it read.

An answer kept outside the cache is checked against the same versions. `ObjectRelationMemo` keeps
each object's grants, flags, owner and location until the object's version moves, or for grants
the `grants` tag's version and for flags the `flag-list` tag's. Owner and location are kept as the
object id they name and the object it resolved to, which stands while that object's own version
has not moved since it was resolved; otherwise the id is resolved through the node cache again.
`ExecutorDebugFlags` keeps DEBUG the same way. `memo()` keeps the versions of the objects and cache tags
its code looked at (`ContentVersion`, recorded by the caching behaviours and the relation loader), except
the attribute tags: it repeats its attribute reads instead. It asks for an object's `FactsOf` version, which a
command that expires an object without changing it (`IPartialObjectWrite`: an attribute write, the
destination of a move, the owner of a new object) does not move. A query with no cache policy keeps the answer
from being kept (`UnkeptQueryBehavior`). Such a reader can see the version move
and then an entry that is about to be removed, so every removal moves the version on both sides of
it, and a write that removes a tag without the Mediator does the same (`AccountClaimsInvalidator`).

## 8. One engine process, stated

**Decision:** The engine cache is the in-memory FusionCache only. `ObjectVersions`, the in-memory
tag index, `AsyncRelation` and the snapshot rule all assume one engine process per database, and
a second engine node would leave the first node's entries stale. The path to more than one node
is a configured FusionCache backplane, which carries key and tag removals between nodes, with
`ObjectVersions` moved into the shared cache. Until that is configured, run one engine process.

## 9. Eager and lazy request pairs stay pairs; no policy means no cache

**Decision:** The three attribute reads that come in an eager and a lazy form stay two request
types each: `GetAttributeQuery`/`GetLazyAttributeQuery`, `GetAttributesQuery`/`GetLazyAttributesQuery`
and `GetAttributeWithInheritanceQuery`/`GetLazyAttributeWithInheritanceQuery`. The element type is
the contract (a lazy attribute defers loading its value), each form maps to its own store method,
and the cached forms keep separate keys (`CacheKeys.Attribute` and `CacheKeys.LazyAttribute`) so an
eager entry never answers a lazy read. What the pairs must not do is behave differently: the parent
walk both `GetAttributesQuery` handlers run is `AttributeAncestry.MatchesWithParentsAsync`, pinned
by `LazyAttributeParentParityTests`. A new pair shares its logic the same way, and the lazy record
takes its documentation from the eager one with `inheritdoc`.

A request that differs from another only in return shape is not a pair and is not kept.
`GetObjectNodeQuery` and `GetObjectNodeByNumberQuery` are a deliberate
split (the objid check runs outside the number-keyed cache) and stay.

A query without `ICacheable` reads its store on every request. That is the default, not an
omission, and the lack of a cache is not a bug report on its own. The uncached queries fall into
these groups:

- **Scans:** `GetAllObjectsQuery`, `GetAllPlayersQuery`, `GetAllTypedObjectsQuery`,
  `GetFilteredObjectsQuery`. A cached scan would hold a copy of the database.
- **Counts the store computes:** `GetObjectCountQuery`, `GetOwnedObjectCountQuery`. Every create,
  destroy and `@chown` would have to invalidate them.
- **Pattern listings:** `GetAttributesQuery` and its lazy pair. The key would be an arbitrary
  wildcard or regex and, with `CheckParents`, the result depends on every ancestor.
- **Navigation listings:** `GetExitsQuery`, `GetEntrancesQuery`, `GetNearbyObjectsQuery`.
  (`GetContentsQuery` and `GetLocationQuery` are cached, and their writes invalidate them.)
- **Mail, expanded data and server state:** the `GetMail*` family, `ExpandedDataQuery`,
  `ExpandedServerDataQuery`, `GetServerStateQuery`. Their writes go through their own stores and
  commands, none of which carries invalidation. A server record that is read often and large has a
  query of its own over the same store: `GetTileMapsQuery`, which `SetTileMapsCommand` invalidates.
- **Delegates:** `GetObjectNodeQuery` resolves through the cached `GetObjectNodeByNumberQuery`.
- **Read markers:** `GetReadMarkersQuery`. A marker moves each time its character reads a line, and
  only the portal's load reads them back.
- **Page log:** `GetPageLogQuery`, `GetPageConversationsQuery`. The log grows with every page while
  `page_log` is on, and only the portal reads it, once per load and per conversation opened.
- **Id sets:** `ScanIdSetsQuery`, `GetIdSetsQuery`, `GetIdSetDefinitionQuery`, `GetIdSetDefinitionsQuery` (`IIdSetStore`). A read mark moves with every post read, and a
  scan reads one small row per 1,024 ids.
- **Attribute indexes:** `GetIndexedAttributeQuery`, `CountIndexedAttributeQuery`,
  `CountAttributeCopiesQuery` (`IAttributeIndexStore`). Every write of an indexed attribute would
  invalidate them, and a page of an index costs less than a cache round trip. The index commands
  (`SetAttributeIndexCommand`, `DropAttributeIndexCommand`, `BuildAttributeIndexBatchCommand`) drop
  the attribute entry caches, since the cached entry carries the index and its build state.

Whether any of these should be cached is a measurement question. If one is, it gets
`ICacheable` together with `ICacheInvalidating` on every write that can change its answer, and
`CacheEntryProfileTests` covers it like any other entry.
