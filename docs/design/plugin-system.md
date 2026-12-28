# Plugin System (C# DLL plugins)

SharpMUSH supports loading **compiled C# plugins** at boot, from the shipped `plugins/` folder beside the
server binary and from the installed-plugins folder on the data volume. A plugin is an
ordinary .NET assembly that contributes `[SharpCommand]`/`[SharpFunction]` definitions, services,
migrations, flags, bridge subscriptions, extension hooks, web endpoints and portal applications into the
live engine — without recompiling the server.

This document covers command/function contributions, the contribution seams (DI services, DB migrations,
engine flags, NATS bridge subscriptions), the engine-extension hooks (command interception and
connection/object lifecycle — the C# analog of softcode `@hook`), runtime **unload/reload**,
**package-manager DLL distribution** (a `kind: plugin` package carries a hashed plugin DLL, verified,
confirmed by the administrator and deposited into the installed-plugins folder), plugin administration
(turning plugins on and off, upload, restart), plugin-owned storage, web surface and portal UI, and Scene
as the reference plugin.

## Why a plugin loader

Engine commands and functions are discovered at **compile time** by source generators that scan
`SharpMUSH.Implementation` for `[SharpCommand]`/`[SharpFunction]` and emit
`SharpMUSH.Implementation.Generated.CommandLibrary.Commands` /
`…FunctionLibrary.Functions`. An external DLL cannot contribute through that path. The plugin loader adds a
**runtime** discovery + registration path so a third-party DLL can extend the engine.

## Load model: McMaster.NETCore.Plugins + shared types

Loading is built on [`McMaster.NETCore.Plugins`](https://github.com/natemcmaster/DotNetCorePlugins). Each
plugin is loaded through its own `PluginLoader`:

```csharp
var loader = PluginLoader.CreateFromAssemblyFile(
    dllPath,
    isUnloadable: true,             // every plugin loads in a collectible ALC; see below
    sharedTypes: SharedContractTypes);
var assembly = loader.LoadDefaultAssembly();
```

**Every** plugin is loaded into a *collectible* `AssemblyLoadContext` (`isUnloadable: true`).
A collectible context that is never unloaded costs nothing extra, but it is the only kind that *can* be
unloaded — so load-once plugins are loaded collectibly too and simply never torn down, while command/function-
only plugins can be unloaded at runtime. The `PluginLoader` handle is kept alive (never disposed at the end of
the load pass) and recorded against the plugin instance so the manager can later dispose it; see
**Runtime unload/reload** below.

**`sharedTypes`** is the host-declared set of contract types that must **unify** across the isolation
boundary, so a `CommandDefinition` produced inside the plugin is the *same* type the host's library expects.
Listing a type here makes the host's copy authoritative regardless of plugin csproj hygiene — it is the real
safety net, not the plugin's `<Private>false>` reference. The set
(`PluginLoaderService.SharedContractTypes`):

`IPlugin`, `SharpPluginAttribute`, `ICommandSource`, `IFunctionSource`, `CommandDefinition`,
`FunctionDefinition`, `SharpCommandAttribute`, `SharpFunctionAttribute`, `IMUSHCodeParser`, `CallState`,
`PluginManifest`, `PluginBase`, `Option<CallState>` — plus the contribution surfaces
`IServiceRegistrar`, `IFlagSource`, `IMigrationSource`, `IBridgeSubscriptionSource`, and `PluginFlag` (so a
plugin's loaded instance pattern-matches against the host's interface types across the isolation boundary).

> **Host dependency closure.** Because McMaster eagerly walks the shared `SharpMUSH.Library` reference
> closure and resolves each referenced assembly against the host's *default* load context, the host must
> carry its full dependency closure beside its binary. A host that loads plugins must not be trimmed below
> its real closure.

## Contract surface (`SharpMUSH.Library`)

The contracts live in `SharpMUSH.Library` (which plugins already reference) so plugin and host share one
definition:

- **`IPlugin`** — identity + lifecycle: `Id`, `Version`, `Dependencies` (other plugin ids → load order),
  `Priority` (tie-break), `Initialize(IServiceProvider)` (one-time setup; default no-op).
- **`[SharpPlugin]`** — marks the single entry type per assembly so discovery needs no blind scan.
- **`ICommandSource`** → `IEnumerable<CommandDefinition> GetCommands()` and
  **`IFunctionSource`** → `IEnumerable<FunctionDefinition> GetFunctions()` — the contribution surfaces.
- **`PluginManifest`** — `Id`, `Version`, `Dependencies`, `Priority`, `MinServerVersion`, `SharedAssemblies`,
  and the optional `Entry`, `Name`, `Description`; loaded from a `plugin.json` next to the DLL
  (`System.Text.Json`). Drives load order, compatibility, and what the portal shows.
- **`PluginBase : IPlugin, ICommandSource, IFunctionSource`** — convenience base. Its default
  `GetCommands`/`GetFunctions` use reflection to read the generator-produced
  `SharpMUSH.Implementation.Generated.CommandLibrary.Commands` /
  `…FunctionLibrary.Functions` static fields **in the plugin's own assembly**. Because those values' element
  type (`CommandDefinition`/`FunctionDefinition`) is a shared type, they cast cleanly to the host's type.
  So a plugin author writes nothing but ordinary `[SharpCommand]`/`[SharpFunction]` methods plus one
  `[SharpPlugin] : PluginBase` overriding `Id`.

### The generator-as-analyzer (load-bearing)

A plugin references `SharpMUSH.Implementation.Generated` **as an analyzer**
(`OutputItemType="Analyzer" ReferenceOutputAssembly="false"`). The generator's emitted class name and
namespace are hard-coded (`SharpMUSH.Implementation.Generated.CommandLibrary`/`FunctionLibrary`), so the
plugin assembly gets **its own** populated copy of those dictionaries — exactly the same authoring
experience as in-tree code. (Verified: a built `SamplePlugin.dll` exposes
`Generated.CommandLibrary.Commands` containing its `+PING`, and `Generated.FunctionLibrary.Functions`
containing its `pluginadd`.)

## Registration policy: `IsSystem = true`

Plugin commands/functions are **compiled C#**, the same tier as built-ins, so they register with
**`IsSystem = true`** (the only `IsSystem = false` tier is softcode `@function`). This matters:

- `MUSHCodeParser.BuildCommandTrie` adds **only `IsSystem = true`** entries to the command trie. Registering
  with `IsSystem = true` means plugin commands enter the trie automatically and support **abbreviation**
  (prefix matching) like built-ins — **no parser change is required**. The trie is rebuilt for each parse
  (each `FromState`), so entries added at boot are visible on every subsequent command.
- Nothing in the engine treats engine-vs-plugin differently on `IsSystem`. The only `IsSystem` consumers are
  function-precedence (`CallFunction`), `builtin`/`local` introspection (`@command`, `functions()`), and
  semantic-token coloring — all of which correctly classify a plugin as a built-in-tier contribution.

Collisions with an existing entry (the engine loads first) are **logged and skipped** (`TryAdd`); the
existing definition wins.

## Discovery → ordering → load (single pass)

`SharpMUSH.Implementation.Services.PluginLoaderService` is the **one** place a DLL is loaded:

1. **Discovery.** Scan the shipped folder (`AppContext.BaseDirectory/plugins`) and then the installed folder
   (see **Plugin folders** below) for `*.dll` at the top level and one level down (`<folder>/<id>/*.dll`);
   folders whose name starts with `.` are skipped. In a plugin folder the entry DLL is the one `plugin.json`
   names in `entry`, or the only DLL there. Read the sibling `plugin.json` for ordering metadata (fall back to
   file-name defaults when absent), mark the plugin Incompatible when its `minServerVersion` does not fit the
   plugin contract version, Duplicate when a shipped plugin already has its id, and Disabled when an
   administrator turned it off.
2. **Order resolution.** Topological sort by `Dependencies` so every plugin loads after all of its declared
   dependencies. Ties (no dependency relationship) break by `Priority` then `Id`. Dependency cycles are
   detected, logged, and the cyclic plugins are skipped (the rest still load). A declared dependency that is
   found but does not load (turned off, incompatible, or failed) keeps the dependent from loading; one that is
   not found at all is logged and the dependent still loads.
3. **Load.** For each candidate in order: create its `PluginLoader`, `LoadDefaultAssembly()`, find the single
   `[SharpPlugin] IPlugin` type, `Activator.CreateInstance`. The instance's `Id` must equal its `plugin.json`
   id. Every plugin is wrapped in `try/catch` so **one
   bad DLL never aborts boot**. The loader returns the instantiated plugins; it does **not** initialize them
   or apply any contribution — that is the catalog's / manager's job.

### Interface assemblies

A dependent loads against its dependencies' own assemblies: each declared dependency's entry assembly, and what it
references, comes from the dependency's load context. A plugin that others build on keeps the types they use in an
interface assembly, `<plugin>.Abstractions`, beside its own DLL in its folder, referenced from the plugin with
`PrivateAssets="all"` and packed as a NuGet package. A dependent references that package with
`ExcludeAssets="runtime"` and carries no copy. The shipped ones:

| Assembly | Holds |
|---|---|
| `SharpMUSH.Plugins.Scene.Abstractions` | the scene models, `ISceneService`, `ISceneServiceBehavior`, `ISceneSystemBuilder` |
| `SharpMUSH.Plugins.World.Abstractions` | `IWorldMaps` (read a stored map, a place's cell and record, where a room stands), `IWorldGround` (the walls, shut ways and kinds of land on a level) and their records |
| `SharpMUSH.Plugins.Tabletop.Abstractions` | `ITabletops` (read the tabletops, their stages and their tokens), `ITabletopRules` (add rules to them) and their records |
| `SharpMUSH.Plugins.Discord.Abstractions` | `IDiscordClientHandler` (attach to the bot's gateway client), `IDiscordMessages`, `IDiscordLinkedAccounts` |

`PluginAbstractionsTests` checks that each plugin registers these services from its interface assembly.

## Two-phase boot — load plugins **once**

DI registration, `db.Migrate()` (run inside the `ISharpDatabase`
singleton factory in `Startup`), and flag seeding all happen **during** container construction — before any
post-build hosted service can run, so plugins are discovered in a **pre-build** pass.

`SharpMUSH.Implementation.Services.PluginCatalog` solves this by loading **once**:

- **`PluginCatalog.Build(services, logger)`** is called once from `Startup.ConfigureServices`, **before** the
  engine's services and the `ISharpDatabase` registration. It runs `PluginLoaderService.LoadAll` (the single
  DLL-load pass), then for each loaded plugin: applies any `IServiceRegistrar.RegisterServices` straight into
  the `IServiceCollection` (pre-build DI), and classifies the plugin into the migration/flag/bridge
  contribution buckets it exposes (`MigrationSources`, `FlagSources`/`AllFlags`, `BridgeSources`).
- The catalog is registered as a **singleton**. The DB factory reads `MigrationSources` + `AllFlags`,
  `NatsBridgeService` reads `BridgeSources`, and the post-build `PluginManager` reads `Plugins` — none of
  them re-loads a DLL.
- **`PluginManager`** (driven by `PluginBootstrapService`, an `IHostedService`) loads nothing: it iterates `catalog.Plugins`, calls `Initialize(rootProvider)`, and registers each plugin's
  `ICommandSource.GetCommands()` / `IFunctionSource.GetFunctions()` with `IsSystem = true`. This is
  post-build because command/function registration needs the live libraries and the root provider, and is
  ordered **before** the softcode package / `@STARTUP` bootstrap stages so plugin commands/functions are
  present when those run.

## The four contribution seams

A plugin's `[SharpPlugin] IPlugin` may implement any subset of these (all live in `SharpMUSH.Library.Plugins`):

| Interface | Where it is applied | Wiring |
|-----------|---------------------|--------|
| `IServiceRegistrar` | **Pre-build**, into the host `IServiceCollection` | `PluginCatalog.Build` calls `RegisterServices(services)` in `Startup.ConfigureServices`, before `AddMediator()`. |
| `IFlagSource` (→ `PluginFlag` records) | **DB migration**, seeded alongside built-in flags | The catalog's `AllFlags` is passed into each DB constructor. Lightning seeds them idempotently by flag name. |
| `IMigrationSource` | **DB migration**, after the built-in batch | Lightning applies each `LightningSteps` entry once, tracked by its `Id`. |
| `IBridgeSubscriptionSource` | **NATS→SignalR bridge** background loop | `NatsBridgeService` runs each `BridgeSources` entry's `RunAsync(nats, hubContext, ct)` alongside its built-in output/room/scene subscriptions, each wrapped in `try/catch` so one faulting subscription cannot tear down the loop. |

`IBridgeSubscriptionSource` keeps its parameter types loose (`object`)
so the contract lives in `SharpMUSH.Library` without forcing a SignalR dependency there; the host passes the
concrete `NatsConnection` and `IHubContext<GameHub, IGameHubClient>` for the plugin to cast.

### How the DB factory receives the migration/flag sources

The provider's primary constructor takes two **optional** trailing parameters —
`IReadOnlyList<IMigrationSource>? migrationSources = null` and `IReadOnlyList<PluginFlag>? pluginFlags = null`
(null-coalesced to empty). The `Startup` `ISharpDatabase` factory threads `catalog.MigrationSources` and
`catalog.AllFlags` into them. Staging databases (created from a live DB) pass nothing, so plugin
migrations/flags are not re-seeded into a derived staging copy.

### Resolving services from a plugin command

Plugin commands/functions resolve engine services **at call time** from the parser, the supported and
unload-friendly pattern:

```csharp
var notify = parser.ServiceProvider.GetRequiredService<INotifyService>();
```

`IMUSHCodeParser.ServiceProvider` is part of the interface; there is no static-service-injection mechanism.

## Runtime unload/reload

A plugin that contributes **only** commands/functions (and hooks) can be **unloaded or
reloaded at runtime** without restarting the server. A plugin that also contributes any load-once state —
DI services, migrations, flags, or a NATS bridge subscription — **cannot**: that state is already captured by
the container, the database, or the bridge and cannot be reversed without a restart. The manager refuses to
unload/reload such a plugin with a clear message.

### Which plugins are unloadable

`PluginLoaderService.IsUnloadablePlugin(plugin)` is the single verdict, computed once at load:

> **Unloadable iff** the plugin implements `ICommandSource` and/or `IFunctionSource` **and none of**
> `IServiceRegistrar`, `IMigrationSource`, `IFlagSource`, `IBridgeSubscriptionSource`.

| Contributes… | Captured by… | Unloadable? |
|--------------|--------------|-------------|
| only `ICommandSource` / `IFunctionSource` (+ hooks) | the command/function libraries the manager owns | **yes** |
| `IServiceRegistrar` | the built `IServiceProvider` (singletons live for process lifetime) | no |
| `IMigrationSource` | the database schema/seed | no |
| `IFlagSource` | the database flag set | no |
| `IBridgeSubscriptionSource` | the long-lived NATS→SignalR bridge loop | no |

The verdict is recorded on the `LoadedPlugin` (`IsUnloadable`) and in a `ConditionalWeakTable<IPlugin,
PluginHandle>` side-table keyed by the plugin instance, so the post-build `PluginManager` can recover a
plugin's `PluginLoader` handle, DLL path, and verdict for a plugin the `PluginCatalog` handed it as a bare
`IPlugin` — without the catalog itself having to surface loaders. The weak key keeps the handle alive exactly
as long as the plugin instance is reachable.

### What the manager tracks, and how unload works

For every plugin it registers, `PluginManager` records a `TrackedPlugin`: the `PluginLoader` handle, the DLL
path, the unloadable verdict, and the **exact set of command/function names it actually added** (collision-
skipped names are never recorded, so unload never removes a built-in or another plugin's entry).

`IPluginManager` exposes:

- **`UnloadAsync(pluginId)`** — for an unloadable plugin: remove its recorded command/function entries from
  the live `CommandLibraryService`/`FunctionLibraryService`, drop the manager's strong references to the
  plugin and its loader, and `Dispose()` the `PluginLoader` (which unloads the collectible ALC). The per-parse
  command trie is rebuilt from the live library on every parse, so **removing the library entries is
  sufficient — there is no trie surgery**. Returns `Error` for an unknown id or a load-once plugin.
- **`ReloadAsync(pluginId)`** — unload as above, then `PluginLoaderService.LoadOne(dllPath)` afresh from disk
  and re-register its commands/functions. Same `Error` restraints. A reload picks up a new DLL on disk because
  the load goes back to the file every time.

Both return `Result<Success>`; the `Error` message for a load-once plugin names the offending
contribution kinds and says to restart.

### The unload proof (the real gate)

Disposing the loader only makes the ALC *eligible* for collection; it is reclaimed when no managed reference
into its assemblies survives. The canonical test (`PluginUnloadTests.UnloadAsync_CommandOnlyPlugin_
CollectibleContextIsReclaimed`) loads the command-only fixture, registers it, captures a `WeakReference` to
its `PluginLoader`, calls `UnloadAsync`, then forces a bounded `GC.Collect()` + `WaitForPendingFinalizers()`
loop and asserts the `WeakReference` is **dead** (the ALC genuinely unloaded) and the plugin's command no
longer resolves. The load/register step runs in a `[MethodImpl(NoInlining)]` helper that returns only the
`WeakReference` and the id, so no stray local keeps the ALC rooted past unload.

## Engine-extension hooks (the C# analog of softcode `@hook`)

A plugin can **intercept command execution** and **react to connection/object lifecycle** without
recompiling the engine — the compiled-C# counterpart of softcode `@hook`. The three hook interfaces live in
`SharpMUSH.Library.Plugins`; a plugin's `[SharpPlugin] IPlugin` implements any subset. Because they are
declared in `SharpMUSH.Library` (which the plugin references with `<Private>false</Private>` +
`ExcludeAssets=runtime`, so the host's copy is the one that loads), they **unify automatically** across the
isolation boundary — no `SharedContractTypes` entry is required.

| Interface | Callbacks | Where the engine consults it |
|-----------|-----------|------------------------------|
| `ICommandInterceptor` | `BeforeAsync` (return `false` to **veto**), `TryOverrideAsync` (return non-`null` to **short-circuit**), `AfterAsync` (observe) | `SharpMUSHParserVisitor.HandleInternalCommandPattern`, at the same seam as the softcode `BEFORE`/`OVERRIDE`/`AFTER` hooks — `before` runs **after** the softcode BEFORE, `override` **after** the softcode OVERRIDE, `after` **near** the softcode AFTER. |
| `IConnectionHook` | `OnConnectAsync`, `OnLoginAsync(handle, player)`, `OnDisconnectAsync(handle, player?)` | Registered as an `IConnectionService.ListenState` listener at boot (in `PluginBootstrapService`), so it rides the engine's existing connection-state mechanism (fired on Register / Bind / Disconnect). |
| `IObjectLifecycleHook` | `OnCreatedAsync(obj, creator)`, `OnDestroyingAsync(obj)` | `@create` fires `OnCreatedAsync` alongside the softcode `OBJECT`CREATE` event; the `@destroy`/`@recycle`/`@nuke` path fires `OnDestroyingAsync` **before** the object is marked GOING (so the hook can still read it). |

**How the seams behave like `@hook` — and never break it.** Command and object hooks are consulted through
a single service, **`IPluginHookDispatcher`** (interface in `SharpMUSH.Library.Plugins`, implementation
`SharpMUSH.Implementation.Services.PluginHookDispatcher`), registered as a singleton in `Startup`. It reads
the `CommandInterceptors` / `ObjectLifecycleHooks` buckets the `PluginCatalog` collected and fans each seam
out in plugin load order, **isolating every plugin call in `try/catch`** so a misbehaving hook can never
abort dispatch. The dispatcher exposes `HasCommandInterceptors`, and the command seam short-circuits all
interceptor work when it is `false` — so **with no plugin registered, dispatch does no interceptor work**
(the softcode `@hook` flow is the same either way). A C# `before` veto returns
`CallState.Empty` and still runs the after seams, mirroring a softcode `IGNORE` that returns false; a C#
`override` returns its `Option<CallState>` after running both after seams, mirroring a softcode `OVERRIDE`.

Connection hooks are deliberately **not** routed through the dispatcher: the `ListenState` callback is
synchronous, so each transition dispatches the async hook fire-and-forget (isolated in `try/catch`),
mirroring how `ConnectionService` runs its sync handlers next to async publishes.

The `PluginCatalog` collects these three buckets (`CommandInterceptors`, `ConnectionHooks`,
`ObjectLifecycleHooks`) in the same pre-build classification pass it uses for the contribution seams.

## Package-manager DLL distribution

A plugin reaches the server either by a manual drop into a plugins folder or through the **package
manager**: a package can declare `kind: plugin` and carry a plugin DLL (plus its `plugin.json` and any
dependency assemblies) alongside its `package.yaml`. Installing it **verifies** the binaries against SHA-256
hashes in the manifest, checks the carried `plugin.json`, and **deposits** them into
`<installed plugins>/<packageId>/` so the boot-time loader picks them up. Uninstalling **removes** that folder
(and unloads the plugin if it is loaded + unloadable).

### Plugin folders

The loader reads two folders (`PluginDirectories`):

| Folder | Holds | Where |
|--------|-------|-------|
| Shipped (`BuiltIn`) | plugins the server image ships, e.g. the Scene System at `plugins/scene/` | `<app>/plugins/`, beside the server binary; nothing writes there |
| Installed (`Installed`) | plugins deposited by plugin packages, one folder per package id | `<world path>.plugins/` on the data volume (e.g. `/app/data/lightning.plugins`), or `SHARPMUSH_PLUGINS_PATH` |

Because the installed folder sits beside the world, an image update keeps installed plugins. It also holds
`plugins.state.json` (see **Plugin administration** below) and `.uploads/` (portal uploads waiting to be
applied). A folder whose name starts with `.` is never loaded.

### The manifest binary section

A plugin package's `package.yaml` declares `kind: plugin` and a `binaries:` block, and **must not** declare
softcode `objects:` or an `application:` block (validated in `PackageManifestService`, mirroring how the
Softcode/Application kinds are validated). The shape (`PackageBinarySpec` / `PackageBinaryFile` in
`SharpMUSH.Library/Models/Packages/PackageManifest.cs`):

```yaml
package: my-plugin
version: "1.0.0"
kind: plugin
binaries:
  min_server_version: ">=4.0"        # plugin/server contract version constraint (refused if too new or an older major)
  files:
    - file: MyPlugin.dll             # flat file name — no path separators or '..'
      sha256: <64-hex SHA-256>       # the installer rejects a mismatch
    - file: MyPlugin.deps.json
      sha256: <64-hex SHA-256>
    - file: plugin.json              # required; its id must equal the package id
      sha256: <64-hex SHA-256>
```

`min_server_version` is checked against `PluginContractVersion.Current` (a `PackageVersion` in
`SharpMUSH.Library/Plugins/PluginContractVersion.cs`, tracking the shared contract surface plugins bind to).
Within a major the surface only grows: CI's `plugin-contract` job validates the `SharpMUSH.Library` package
against the one at `tools/plugin-contract/baseline-commit` and fails a breaking change that does not bump the
major (`tools/plugin-contract/README.md`).

File names are constrained to bare names so they deposit flat into `<installed plugins>/<id>/`.

The carried `plugin.json` must be listed in `binaries.files`, and its `id` must equal the package id. A
package may not take the id of a shipped plugin. When the folder carries more than one DLL, `plugin.json` must
name the plugin's own DLL in `entry`.

### Distribution: bytes alongside `package.yaml`

The DLL bytes live in the **package source** — the git directory `package.yaml` is in. `IPackageSourceService`
gained `GetFileSourceAsync(remote, path, commit, …)`, which reads the package directory's blobs from the
**exact commit** the manifest was fetched at (a moved tag therefore cannot smuggle different bytes than the
SHA-256 the manifest signed off on) and returns an `IPackageFileSource` — a tiny `ReadFileAsync(path)`
seam, which also reads a content pack's wiki page bodies. Tests back it with a directory; the controller backs it with the git commit snapshot, or, for a portal
upload, with the staged upload (remote `upload`; see **Plugin administration**).

### Install / verify / trust / uninstall flow

`PackageInstallService.ApplyAsync` short-circuits a `kind: plugin` manifest to the plugin path, which
delegates to **`IPluginPackageInstaller`** (`PluginPackageInstaller` in `SharpMUSH.Library/Services/`):

1. **Host switch.** `SHARPMUSH_PLUGIN_INSTALL` (`PluginInstallOptions`) decides whether this server installs
   plugin packages at all, from a remote or by upload. It is on unless set to `false`.
2. **Per-apply confirmation.** The apply needs the administrator's explicit
   **`PackageApplyRequest.AllowPluginCode`** (`allow_plugin_code`; the "I trust this author" checkbox on the
   portal's review page). A package never declares its own trust.
3. **Server-version check.** `PluginContractVersion.Satisfies(min_server_version)` — refuse a package built for
   an older major contract (its lower bound, such as `>=2.0` on a 3.x server), or
   a newer contract than this server provides.
4. **Hash verification.** Every declared file is read through the binary source and its SHA-256 compared to the
   manifest. A missing file or any mismatch **rejects the apply, having written nothing**.
5. **`plugin.json` check.** It must be present, carry the package id, not take a shipped plugin's id, and name
   its `entry` when there is more than one DLL.
6. **Deposit.** The verified bytes are written into a `.incoming-<id>-<guid>` staging folder, which replaces
   `<installed plugins>/<packageId>/` only once every file is written. The deposited file names are recorded on
   the installed-package registry record.
7. **Uninstall.** `UninstallAsync` sees a plugin package by its recorded `DeployedFiles`, calls
   `IPluginPackageInstaller.RemoveAsync` — which **unloads** the plugin first if it is loaded + unloadable
   (`IPluginManager.UnloadAsync`; a load-once plugin can't unload at runtime, but its folder is still removed
   so the next start does not load it), then deletes the folder — and drops the registry records.

A freshly-installed plugin is **loaded at the next start**; the loader (`PluginLoaderService`) runs at startup.
The Plugins tab and `@shutdown/reboot` restart the engine (see **Plugin administration**).

### The trust model (a plugin runs in full server trust)

A plugin package distributes **arbitrary compiled C#** that, once loaded, runs in **full server trust** — there
is no sandbox, exactly as for a plugin dropped into a plugins folder by hand. This mirrors the trust posture in
`docs/design/custom-widgets.md`. Whoever runs the server and installs a DLL takes responsibility for it: the host
switch says whether this server installs plugins at all, and each apply needs the administrator's confirmation.
SHA-256 verification guards **integrity** (the bytes are what the manifest committed to), not trust.

### The installed-package registry record extension

The existing `InstalledPackageRecord` gained one field — `IReadOnlyList<string>? DeployedFiles` (default empty)
— **no new collection**. It is threaded read+write through Lightning. Empty for
softcode/application packages; populated for plugin
packages so uninstall removes exactly what install deposited.

## Plugin administration

### Load status and `plugin.json`

`plugin.json` carries `id`, `version`, `dependencies`, `priority`, `minServerVersion`, `sharedAssemblies`, and
three optional display/loading fields: `name` (display name), `description` (one line), and `entry` (the
plugin's own DLL file name; required when the folder has more than one DLL, otherwise the single DLL is the
entry). At start the loader gives every plugin it finds a status (`PluginBootEntry`):

- **Incompatible** — `minServerVersion` does not fit `PluginContractVersion.Current`.
- **Duplicate** — an installed plugin has the same id as a shipped one; the shipped one wins.
- **Failed** — it threw while loading, its dependencies form a cycle, a dependency it names was found but did
  not load, or its runtime `Id` does not equal its `plugin.json` id.
- **Disabled** — an administrator turned it off.
- **Loaded** — running.

### Turning plugins off: `plugins.state.json`

Which plugins are turned off is recorded in `<installed plugins>/plugins.state.json`
(`{"disabled": ["scene"]}`). It is a file rather than a world record because the loader reads it before the
world is open.

Turning a plugin off first uninstalls the installed packages that need it (after the usual pre-package
backup) and records shipped ones as declined, so first boot does not reinstall them. Turning it back on lets
the next start reinstall those. A plugin that only adds commands and functions stops at once when turned off;
any other plugin starts or stops at the next restart.

### Portal and commands

The Packages admin area (`/admin/packages`, gated on `packages.admin`, as is the whole packages API) shows each
package's kind with its own icon (softcode, application, plugin). Its **Plugins** tab lists every plugin,
shipped and installed: version, origin, state (running, off, failed, incompatible, duplicate, not started),
what it adds, which packages need it, and whether a change waits for a restart. Each can be turned on or off.

**Upload plugin** takes a `.zip` (at most 20 MB, unpacking to at most 64 MB) of a plugin package's folder:
`package.yaml` plus the files its `binaries` block lists, all at the top level of the zip (no folders, no
links). The upload is staged in `.uploads/` (cleared after a day) and opens the normal review page with remote
`upload`, where the administrator ticks the trust box and applies it. A configured remote may not be named
`upload`.

In game, `@plugin[/list]`, `@plugin <id>`, `@plugin/enable <id>` and `@plugin/disable <id>` do the same and
need `packages.admin`.

| Route | Does | Needs |
|-------|------|-------|
| `GET api/packages/plugins` | list plugins and their state | `packages.admin` |
| `POST api/packages/plugins/{id}/enable` | turn a plugin on | `packages.admin` |
| `POST api/packages/plugins/{id}/disable` | turn a plugin off | `packages.admin` |
| `POST api/packages/plugins/upload` | stage an uploaded zip (multipart field `file`) | `packages.admin` |
| `POST api/server/restart` | restart the engine | `server.operate` |

Audit actions: `plugin.enable`, `plugin.disable`, `plugin.upload`, `plugin.install`, `server.restart`.

### Restart

`@shutdown/reboot` (needs `server.operate`) and the **Restart** button on the Plugins tab
(`POST api/server/restart`) restart the engine. Everyone is told
`[GAME] Reboot w/o disconnect by <name>, please wait.`, then the process stops and its supervisor starts it
again (Docker `restart: unless-stopped`, which every shipped compose file sets; Kubernetes; systemd). Client
connections stay open because the connection server holds them. Run by hand without a supervisor, the server
simply stops.

## Scene as the reference plugin

`SharpMUSH.Plugins.Scene` is a full vertical shipped from a standalone DLL built into `plugins/scene/`:
storage, the `@SCENE` command and `scene…` functions, the flag, the bridge, the REST controller and the
realtime hub.

| What | Seam used | Where it lives |
|------|-----------|--------------------|
| `@SCENE` command (`SceneCommandModule` + the `Scene*Handlers`) | `PluginBase`→`ICommandSource` via the generator analyzer | `SharpMUSH.Plugins.Scene/Commands/` |
| `scene…` functions (`SceneFunctions`) | `PluginBase`→`IFunctionSource` | `SharpMUSH.Plugins.Scene/Functions/` |
| `game.scene.{id}` publish (`SceneBroadcast`) | called by the `@SCENE` arms | `SharpMUSH.Plugins.Scene/Commands/SceneBroadcast.cs` |
| `SCENE_ROOM` object flag | `IFlagSource` (`PluginFlag`) | `ScenePlugin.Flags` |
| `game.scene.*` NATS→SignalR leg | `IBridgeSubscriptionSource` | `ScenePlugin.RunAsync` |

Because it contributes load-once state (services + flag + bridge), `ScenePlugin` is a **non-unloadable**
plugin (`PluginLoaderService.IsUnloadablePlugin` returns false), as the unload table prescribes.

**Authoring shape.** The plugin csproj mirrors the `SamplePlugin` fixture (`EnableDynamicLoading`, the
`SharpMUSH.Library` reference `Private=false`+`ExcludeAssets=runtime`, the `SharpMUSH.Implementation.Generated`
analyzer). It additionally references `SharpMUSH.Messaging` (for `NatsOptions`/`NatsConnection`),
`Private=false` so the
host's copies load. The bridge leg forwards through the **non-generic** `IHubContext` with
`SendAsync("ReceiveSceneMessage", …)` and builds the `scene:{id}` group key itself, so the plugin needs no
reference to the Server's `GameHub`/`IGameHubClient`.

**Nothing scene is in the engine.** `SharpMUSH.Library`, `SharpMUSH.Server` and `SharpMUSH.Client`
reference **zero** scene types; `ISceneService`, `ISceneServiceBehavior`, `ISceneSystemBuilder`, the models and
`SceneEventMessage` are in the plugin's interface assembly, `SharpMUSH.Plugins.Scene.Abstractions`, which ships in
`plugins/scene/` beside the plugin and loads into the plugin's context. A plugin that builds on Scene compiles against
that assembly alone and gets the Scene plugin's copy at run time (dependency sharing above). The WASM client keeps its own scene pages/widgets and its **own** `SceneEventMessage` DTO (it
deserializes the SignalR wire). See **No shared contracts** below.

**Boot ordering.** The bundled `scene` softcode package (`examples/packages/scene`) drives `@scene`/`scene…`,
so the plugin must register its commands/functions *before* the package installs and `@STARTUP` runs.
`PluginBootstrapService` (which registers plugin commands/functions) is registered ahead of
`DefaultPackagesBootstrapService` and `StartupAttributeBootstrapService` in `Startup`, and the load-once
migration/flag/bridge contributions are applied even earlier — during container construction, via
`PluginCatalog.Build` → the DB factory and `NatsBridgeService`.

**Build/wiring.** `SharpMUSH.Plugins.Scene` is in the solution but referenced by the host (`SharpMUSH.Server`)
and the test host (`SharpMUSH.Tests.Integration`) with `ReferenceOutputAssembly="false"`; a `CopyScenePlugin`
MSBuild target drops its DLL, its interface DLL, `deps.json` and `plugin.json` into each output's `plugins/scene/`
(mirroring how `SamplePlugin` is built+copied). The plugin references the interface project with
`PrivateAssets="all"`, so no project that builds the plugin gets a second copy beside the host.

## Plugin-owned storage (connection-accessor seam)

A plugin keeps its own data without code in the core provider:

- **The storage accessor** (`ILightningStorageAccessor`) exposes just the
  environment + the primitive helpers a storage plugin needs. It is **generic** — no subsystem
  concept. The Lightning provider implements it and registers it in DI.
- The storage implementation lives in `SharpMUSH.Plugins.Scene/Storage/` as `LightningSceneStorage`,
  taking the accessor by constructor and opening its own tables there. Core `DatabaseConstants` does not
  name the scene graph.
- **Registration is ASP.NET-style** (`SceneSystemServiceCollectionExtensions`): `AddSceneSystem()`
  registers `LightningSceneStorage` as the single `ISceneStorage`
  and composes `ISceneService` through an ordered
  **decorator chain** — `ISceneSystemBuilder.AddBehavior<T>()` layers behavior (`T :
  ISceneServiceBehavior`) like `IHttpClientBuilder.AddHttpMessageHandler`. Hand-rolled (no Scrutor).
- **ALC type identity:** the accessor contract lives in `SharpMUSH.Library` (already host-shared), so the
  plugin references neither the provider assembly nor LightningDB and shares no further host assemblies. A
  plugin that does need a host assembly lists it in its manifest's `sharedAssemblies`
  (`PluginManifest.SharedAssemblies`). The plugin stays collectible.

## Plugin-owned web surface (`IEndpointContributor`)

A plugin configures the web app across **both ASP.NET phases**, piped through the loader:

| Phase | Seam | What a plugin does |
|-------|------|--------------------|
| `ConfigureServices` (pre-build) | `IServiceRegistrar.RegisterServices(IServiceCollection)` | Standard ASP.NET config — `services.AddControllers().AddApplicationPart(thisAssembly)` (MVC discovers the plugin's controllers — the "FromAssembly" load), `AddSignalR()`, any `AddX(...)`. |
| pipeline (post-build) | **`IEndpointContributor.MapEndpoints(IEndpointRouteBuilder)`** | Map hubs/routes — `endpoints.MapHub<MyHub>("/hubs/mine")`, `endpoints.MapGet(...)`, etc. The host invokes each contributor in `Program.ConfigureApp` after its own `MapControllers()`/`MapHub<GameHub>()`, each isolated in try/catch. |

`IEndpointContributor` is the pipeline analog of `IServiceRegistrar` — it exists because a registrar only
sees `IServiceCollection`, never the `IEndpointRouteBuilder`. Collected by `PluginCatalog` and treated as
a **load-once** seam (a plugin that maps endpoints is not hot-unloadable).

**Scene as the reference:** the REST `SceneController` lives in `SharpMUSH.Plugins.Scene/Web/` and is
discovered via `AddApplicationPart`; the realtime hub is a plugin-owned `SceneHub` mapped at
`/hubs/scene` via `MapEndpoints`. The scene types (models, `SceneEventMessage`, `ISceneService`) live
**inside the plugin assembly** — see **No shared contracts** for why they are *not* in a shared contract assembly.

> **Hub gotcha (documented):** `SceneHub` is a plain `Hub` (not `Hub<TClient>`). SignalR's strongly-typed
> client emits a proxy in a **non-collectible** dynamic assembly that would reference the **collectible**
> plugin type — `NotSupportedException` at startup. A plain `Hub` + non-generic `IHubContext<SceneHub>` +
> `SendAsync("ReceiveSceneMessage", …)` keeps the plugin collectible with the same wire contract.

## No shared contracts: the third-party / hot-load boundary

A contract assembly the host and client reference only works for **first-party** plugins compiled
alongside the host. For **third-party plugins, hot-loaded from other repos without a server restart**, the
host (and the separately built WASM client) can reference **zero** plugin types: otherwise "add a plugin"
means "recompile the host". The rule:

> **A plugin's types live inside the plugin. The only boundaries the host/client may use are (a) the
> generic seams — `IServiceRegistrar`, `IEndpointContributor`, the `I*Source` contributions — which name
> no plugin type, and (b) serialization (HTTP / SignalR JSON), where the client defines its *own* DTO
> matching the wire shape. A shared contract assembly the host references is a first-party-only shortcut.**

Concretely for Scene: `ISceneService` + models are plugin-internal; the host talks to scene only over
`/api/scenes` and `/hubs/scene`; the Client has its own `SceneEventMessage` record and deserializes the
hub payload itself. `Library`/`Server`/`Client` name nothing scene.

**Testing consequence.** Because the host cannot name `ISceneService` type-compatibly with the
ALC-loaded plugin, host-side scene coverage is **wire-based** (drive `@scene`/`scene…()` and read back via
the public surface). A plugin's *internal* unit tests belong in a project that compile-references the
plugin and loads it in the **default** context (no ALC). This is exactly how a third-party plugin author
tests their own plugin while the host tests only the wire.

## Plugin-contributed portal UI (`IApplicationSource`)

A plugin contributes browser UI **without shipping a browser-loaded assembly** by reusing the
"Dynamic Applications" pipeline (schema-driven views the WASM client renders generically) plus the
controller seam (the plugin serves its own schema/data endpoints):

- **`IApplicationSource`** (`SharpMUSH.Library.Plugins`): `IEnumerable<RegisteredApplication> GetApplications()`.
  `RegisteredApplication` is a general portal type in `Library` (host-shared), so this is a generic seam, not
  a plugin-specific contract. `PluginCatalog` collects it into `ApplicationSources`; it is **load-once**.
- **In-memory overlay:** `PluginApplicationRegistryDecorator` wraps `IApplicationRegistryService` and unions
  the catalog's plugin apps over the DB-backed admin apps in `GetApplicationsAsync()`/`GetApplicationAsync()`.
  Plugin apps are read-only and **not persisted** — they appear while the plugin is loaded and vanish on
  unload (no orphaned rows). Slug collision: DB/admin wins, the plugin overlay entry is skipped with a warning.
  `/api/applications` returns the merged set; the client catalog just sees more apps.
- **NavBar:** `RegisteredApplication.NavPlacement` names a section. `NavMenu.razor` slots each accessible
  app's link into the built-in group it names (`Play`/`World`/`Build`/`Manage`), or — for a novel name —
  renders a new data-driven section ordered by `Order`. `MinimumRole` filters visibility.

So a UI plugin ships end-to-end inside its own assembly: the app descriptor (`IApplicationSource`), the
schema/data endpoints (its controller via `AddApplicationPart`), and the NavBar placement — appearing and
disappearing with load/unload. A plugin can also ship compiled Blazor components, behind
`allow_browser_code`; see `plugin-wasm-components.md`.

## Views of the World map (`IMapViewSource`)

`/map` draws the open map flat. A plugin adds other ways of drawing it through the `engine/map-view` slot:

- **`IMapViewSource`** gives `MapView` records: a key, a button label, and the assembly and type of a compiled Blazor
  component. It is **load-once**. `MapViewCatalog` turns what the loaded plugins give into `GET api/maps/views`, and
  the page shows a switch when there is at least one. The reader's choice is kept in the browser.
- **The page stays the host.** The map list, levels, legend, credits, room and place panels, routes and builder mode
  are the page's; a view replaces only the drawing. It gets an `IMapViewHost`: the state of the page, an event when that
  changes, reads of a stored map's places, and the ways to choose a room, a place or a level. It never calls the API
  itself, so it sees exactly what the reader may see.
- **Trust.** A view of a plugin the server ships is the server's own code: it is always offered, and
  `PluginsUiController` serves the one assembly it names. A view of an installed plugin needs `allow_browser_code` and
  goes through the install-time hash check, as every other compiled component does.
- **Failure.** `MapViewFrame` puts the view inside an error boundary. A view that does not load, or throws, leaves a
  message and a button back to the flat map; the rest of the page goes on working.

`SharpMUSH.Plugins.Map3D` is the shipped example: the 3D view, drawn with WebGL2 by a script inside the assembly. Its 2.5D is the
same view with the camera at a fixed slant.

## Drawing over the World map (`IMapOverlaySource`)

An overlay draws over the map, where a view replaces it. A plugin adds one through the `engine/map-overlay` slot:

- **`IMapOverlaySource`** gives `MapOverlay` records: a key, the label of the button that shows and hides it, the assembly and
  type of a Blazor component, and the live messages it hears. It is **load-once**. `MapViewCatalog` turns what the loaded
  plugins give into `GET api/maps/overlays`.
- **Inside the map.** `MapOverlayLayer` draws the component in the element that pans and zooms, so it places things with
  the map's custom properties (`--map-left`, `--map-top`, `--map-unit`) and never follows the zoom itself. What it gives
  the `SectionContent` of its host is drawn beside the map, and what it gives that of `Host.Bar` in a bar over the map.
- **In a view.** A `MapView` with `Overlays` shows them too. `MapViewFrame` is then an `IMapOverlaidHost`: it gives the view a
  section with the overlays, which the view puts on a plane (`data-map-plane`) whose CSS transform is the way from the ground to the
  screen. So an overlay is one component for the flat map, 2.5D and 3D, the browser does the perspective and finds what is under
  the pointer, and no view knows what a token is. Walls and doors go the other way: an overlay names them
  (`IMapSolidsHost.PutUp`) and the view draws them. The browser draws the plane over the view's canvas, so nothing on it can be hidden
  by a wall; the view marks what is behind one (`data-map-behind`), and the tabletop makes it fainter.
- **`IMapOverlayHost`** is everything a view's host is, with the tab's play session, limited to the packages the overlay
  declared, `ChooseRealityAsync`, which shows the map in another of its realities, and `SendAsync`, which asks this server
  as the signed-in reader and no other.
- **Shown by a package.** An overlay with `Requires` is offered only while the game has that softcode package. So a plugin
  can come with the server and be off until an administrator installs its package.
- **Trust and failure** are as for a view.

`SharpMUSH.Plugins.Tabletop` is the shipped example. Its component is in an assembly of its own,
`SharpMUSH.Plugins.Tabletop.View`, because the browser can't load what the server half refers to. It changes nothing by itself:
every button and drag runs `+tabletop`, the softcode command of the `tabletop` package, through `api/commands`.

## A plugin's slots that softcode fills (`ISoftcodeSlots`)

A plugin asks softcode through `ISoftcodeSlots`, and never reads another package's attributes itself. The slot is declared by
the plugin's own package with `accepts: attribute` (format 1.35), or by a softcode package that goes with a plugin the server
ships, as the bundled `tabletop` package does.

- `RunAsync` evaluates what fills a slot, one package after the other in the administrator's order, and gives each answer. A
  caller that stops reading stops the rest: a check stops at the first refusal.
- `RunAttributeAsync` does the same with one attribute of an object, so a builder can bring a rule without a package.
- `QueueAsync` and `QueueAttributeAsync` run them as commands, each a queue entry of its own, for what only hears that something
  happened.

Code runs as the object that holds it, with the player as `%#`. A caller passes `SoftcodeArgument`s, which softcode reads by name
(`%<token>`), so one more can be added without moving the others. All that is asked for answers shares the time of one queue entry.
An answer that begins with `#-`, a halted object and running out of time are failures, which the plugin sees as `Error<string>`:
it decides what a broken rule means. The tabletop refuses the move and shows the storyteller why.

## Effects over the World map (`IMapEffectKindSource`)

An effect over a map's tile pictures is data: a `MapEffectKind` has fields a builder sets and parts, each drawn in one of the
ways every view knows (`MapDrawing`). Three things bring kinds and effects beyond the engine's own, and all end in the same
`MapEffectsDto` that the flat map, 3D and 2.5D draw:

- **Data in a package** (`map_effects:`, format 1.34). `MapEffectKindJson` is the one form for the manifest, the registry
  and the browser. A package brings kinds and small pictures, never code.
- **Softcode** (`engine/map-effect`). `MapEffectCatalog` runs each package's attribute for the viewer; what it gives is read
  as a map's own effect is.
- **A plugin's script** (`engine/map-effect-kind`). `PluginMapEffectCatalog` holds each kind to the same rules, and gives a
  `MapDrawing.Script` part the address of its module. `scripts.js` runs it in the map's WebGL context and puts the state
  back after each call. **Load-once**, as the views are.

The `world-map` package fills `engine/map-effect` itself, with a `night` effect by `timeofday()` in the room the viewer is in.
`TimeOfDayService` answers that from the room's `ICTIME`, else from the softcode in the exclusive slot `engine/time-of-day`,
else from the server's clock.

**Trust.** A script of a shipped plugin is served as the server's own; an installed plugin's needs `allow_browser_code` and
passes the install-time hash check on every request. **Failure.** An effect whose kind is gone, whose picture cannot be read
or whose script throws is left out, and the rest of the map is drawn.

## Signs on a map's rooms (`engine/map-mark`)

`MapMarkService` runs each package's attribute for the player reading a map and reads its JSON into `MapMarkDto`s.
`WorldMapReader` keeps those on rooms the player sees. `GET api/maps/{dbref}/now` answers with who is where and these signs
alone; `MapPresenceFeed` asks for it every 10 seconds while the tab is in view. The bundled `scene-map` package fills the
slot with running scenes. Plugins have no interface for it.

## See also

- `docs/guides/writing-a-plugin.md` — the worked author guide (the `SamplePlugin` fixture).
