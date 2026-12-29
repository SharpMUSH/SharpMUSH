# Writing a SharpMUSH plugin

A SharpMUSH plugin is a compiled .NET assembly that adds commands and functions to the engine at runtime —
no server recompile. Authoring is identical to writing in-tree engine code: you write ordinary
`[SharpCommand]`/`[SharpFunction]` methods. This guide walks the worked example used by the test suite,
`SamplePlugin` (`SharpMUSH.Tests/Fixtures/SamplePlugin/`).

See `docs/design/plugin-system.md` for the architecture and the registration/load-order semantics.

## 1. The project file

A plugin targets `net11.0`, enables dynamic loading, references `SharpMUSH.Library` as a non-private
contract reference, and references the source generator **as an analyzer**:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <!-- Emits a .deps.json and keeps the contract assembly out of the plugin's private bin. -->
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>

  <ItemGroup>
    <!-- The contract surface. Private=false + ExcludeAssets=runtime keep SharpMUSH.Library out of the
         plugin output so the host's copy loads. (The host's sharedTypes is the real safety net either way.) -->
    <ProjectReference Include="path/to/SharpMUSH.Library/SharpMUSH.Library.csproj">
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
    <!-- The source generator as an analyzer: your [SharpCommand]/[SharpFunction] methods produce
         SharpMUSH.Implementation.Generated.CommandLibrary.Commands / FunctionLibrary.Functions in THIS
         assembly. ReferenceOutputAssembly=false: run the generator, do not link the generator project. -->
    <ProjectReference Include="path/to/SharpMUSH.Implementation.Generated/SharpMUSH.Implementation.Generated.csproj"
        OutputItemType="Analyzer"
        ReferenceOutputAssembly="false" />
  </ItemGroup>

</Project>
```

## 2. The entry type

Exactly one type per assembly is marked `[SharpPlugin]` and implements `IPlugin`. Derive from `PluginBase`
to inherit the default `GetCommands`/`GetFunctions` (which reflect the generator output in your assembly) and
override just the identity:

```csharp
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Plugins;

[SharpPlugin]
public sealed class SamplePlugin : PluginBase
{
    public override string Id => "sample";
    public override string Version => "1.0.0";
    // Optional: override Dependencies (other plugin ids) and Priority to influence load order.
}
```

## 3. Commands and functions

Write them exactly as in-tree engine code. Resolve any engine services **at call time** from
`parser.ServiceProvider` — that is the supported pattern:

```csharp
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

public sealed class SamplePlugin   // (same class; methods can live anywhere in the assembly)
{
    [SharpCommand(Name = "+PING", MinArgs = 0, MaxArgs = 1)]
    public static async ValueTask<Option<CallState>> Ping(IMUSHCodeParser parser, SharpCommandAttribute _2)
    {
        var mediator = parser.ServiceProvider.GetRequiredService<IMediator>();
        var notify   = parser.ServiceProvider.GetRequiredService<INotifyService>();

        var executor = await parser.CurrentState.KnownExecutorObject(mediator);
        await notify.Notify(executor, "Pong from the sample plugin!", executor);

        return new CallState("Pong from the sample plugin!");
    }

    [SharpFunction(Name = "pluginadd", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular)]
    public static ValueTask<CallState> PluginAdd(IMUSHCodeParser parser, SharpFunctionAttribute _2)
    {
        var args = parser.CurrentState.ArgumentList;
        var a = decimal.Parse(args[0].Message.ToPlainText());
        var b = decimal.Parse(args[1].Message.ToPlainText());
        return ValueTask.FromResult(new CallState((a + b).ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
}
```

Because plugin commands register with `IsSystem = true`, `+PING` lands in the command trie and supports
abbreviation (`+pi`) like any built-in.

## 4. The manifest

Place a `plugin.json` next to the built DLL. It drives discovery order and compatibility:

```json
{
  "id": "sample",
  "version": "1.0.0",
  "dependencies": [],
  "priority": 0,
  "minServerVersion": null,
  "name": "Sample",
  "description": "Adds +PING and pluginadd().",
  "entry": "SamplePlugin.dll"
}
```

- `id` — must equal your plugin's runtime `Id`; a plugin whose `Id` differs is not loaded.
- `minServerVersion` — the plugin contract version range you need. The loader checks it at start and reports
  the plugin as Incompatible when the server does not fit. Within a major version the contract only grows, so a
  plugin that declares `>=4.0` and uses only what 4.0 has loads on every 4.x server; a server with another major
  refuses it. A plugin that uses something added in 4.1 declares `>=4.1`.
  Parts marked experimental are outside this promise: see [Experimental parts of the contract](#experimental-parts-of-the-contract).
- `dependencies` — ids of plugins that must load **before** this one (topologically ordered; cycles are
  detected and skipped).
- `priority` — tie-break among plugins with no dependency relationship (lower loads first).
- `name`, `description` — optional; the display name and one line on what the plugin adds, shown by the
  portal's Plugins tab and `@plugin`.
- `entry` — optional; your plugin's own DLL file name. Required when the plugin's folder carries more than one
  DLL; with exactly one, that one is the entry.

## 5. Build and deploy

```bash
dotnet build YourPlugin.csproj
```

Drop the built `YourPlugin.dll` and its `plugin.json` into the server's installed-plugins folder
(`<world path>.plugins/`, e.g. `/app/data/lightning.plugins`, or `SHARPMUSH_PLUGINS_PATH`) — either at the
top level or in a per-plugin subfolder (`your-id/YourPlugin.dll`, with the `plugin.json` beside it). That folder
is on the data volume, so an image update keeps it. The `plugins/` folder beside the server binary holds the
plugins the image ships; a plugin with the same id as a shipped one is reported Duplicate and not loaded. On boot, `PluginBootstrapService` discovers, orders, loads, and registers it. A
failing plugin is logged and skipped; it never aborts server boot.

> The server host must carry its full dependency closure beside its binary for the plugin loader to resolve
> shared types. If you self-host the engine to load plugins, do the same.

## 5.5. Help for a plugin

A plugin's help files go in a `help/` folder beside its `plugin.json`, in the same Markdown format as the
engine's (`docs/guides/help-authoring.md`). While the plugin runs, `help` and the portal's help pages show them
with the engine's topics. A file that does not parse, or that uses a lookup the engine or an earlier plugin
already has, is left out whole and logged.

Every topic of a running plugin is listed on `help plugin help` under the plugin's `name`. To also appear on the
engine's own lists, name them in `listedIn`, on the article or on one section:

```markdown
<!-- help-article
{"corpus":"help","id":"radio","lookup":"@radio","aliases":[],"listedIn":["@-general"],
 "sections":[{"id":"tune","heading":"Tuning","lookup":"tune()","listedIn":["string functions"]}]}
-->
```

The named topic gains a `From plugins:` line linking yours: `help @-general` lists `@radio`, and the String
Functions list `tune()`. A name that is a section's lookup puts the line in that section. A name that is not a
help topic is logged and skipped. `HelpArticleTests` checks every plugin in this repository against the engine's
help, `listedIn` included.

A plugin in this repository (`SharpMUSH.Plugins.*`) also reaches the documentation sites: the help export
carries its `help/` files and its listings beside the engine's, so the Guide and the Docs show what `help`
shows (`docs/guides/help-authoring.md`). The export refuses a plugin file the game would leave out.

## 6. Collisions and load order

- A plugin command/function whose name collides with an existing engine (or earlier-loaded plugin) entry is
  **logged and skipped** — the existing definition wins.
- To guarantee your plugin loads after another, list that plugin's `id` in your `dependencies`.

## 7. Contributing beyond commands/functions

Your `[SharpPlugin] IPlugin` may also implement any subset of four **contribution interfaces** (all in
`SharpMUSH.Library.Plugins`). These extend the host beyond commands/functions — DI services, DB migrations,
engine flags, and NATS bridge subscriptions. The host discovers them through the same single load pass: a
pre-build `PluginCatalog` loads your DLL once, applies your `IServiceRegistrar` straight into the container,
and stashes your migration/flag/bridge contributions for the DB factory and bridge service to read. You do
not register anything yourself — implement the interface and the host wires it.

```csharp
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Plugins;

[SharpPlugin]
public sealed class MyPlugin : PluginBase,
    IServiceRegistrar, IFlagSource, IMigrationSource, IBridgeSubscriptionSource
{
    public override string Id => "myplugin";

    // (a) DI: register your own services into the host container. Applied PRE-BUILD, so your service is
    //     available to the engine the moment the container is built. Resolve engine services in commands
    //     at call time from parser.ServiceProvider as usual.
    public void RegisterServices(IServiceCollection services)
        => services.AddSingleton<MyPluginService>();

    // (b) Flags: seeded into whichever DB backend is active, alongside the built-in flags, during migration.
    //     Idempotent (keyed on Name), so it is safe across re-migration. Mirrors the built-in flag shape.
    public IEnumerable<PluginFlag> Flags =>
    [
        new PluginFlag(
            Name: "MYFLAG", Symbol: "y", Aliases: [],
            SetPermissions: ["wizard"], UnsetPermissions: ["wizard"],
            TypeRestrictions: ["ROOM", "PLAYER", "EXIT", "THING"])
    ];

    // (c) Migrations: Lightning steps, applied after the built-in batch. Each step runs once and is
    //     tracked by its Id; changing the Id re-runs it. The member defaults to no steps.
    public IEnumerable<LightningMigrationStep> LightningSteps =>
    [
        new LightningMigrationStep("myplugin:seed_v1", accessor => ValueTask.CompletedTask)
    ];

    // (d) NATS bridge: subscribe to your own subjects and forward to SignalR groups, mirroring the engine's
    //     built-in output/room/scene subscriptions. The host runs this alongside the built-ins, isolated in
    //     try/catch. The params are loose (object) so the contract avoids a SignalR dependency — cast them:
    public async Task RunAsync(object natsConnection, object hubContext, CancellationToken ct)
    {
        var nats = (NATS.Client.Core.NatsConnection)natsConnection;
        var hub  = (Microsoft.AspNetCore.SignalR.IHubContext<
                        SharpMUSH.Server.Hubs.GameHub, SharpMUSH.Server.Hubs.IGameHubClient>)hubContext;
        await foreach (var msg in nats.SubscribeAsync<MyMessage>("game.myplugin.*", cancellationToken: ct))
        {
            // forward to a SignalR group...
        }
    }
}
```

**Notes**

- **Implement only what you need.** A plugin that just contributes one DI service implements only
  `IServiceRegistrar`. The catalog classifies each plugin by the interfaces it implements.
- **Flags ride the migration plumbing.** A contributed flag is seeded during `db.Migrate()` on every backend,
  so it is queryable (e.g. `GetObjectFlagQuery`) immediately after boot.
- **Migrations are Lightning steps.** Each `LightningMigrationStep` is applied once, recorded under its
  `Id`; a plugin that contributes none leaves `LightningSteps` at its empty default.
- **Bridge subscriptions are long-lived.** `RunAsync` should loop until `ct` is cancelled, exactly like the
  built-in subscriptions. A faulting subscription is logged and isolated; it does not tear down the others.

The worked fixture is the same `SamplePlugin` — it registers `SamplePluginService`
(`IServiceRegistrar`), seeds the `SAMPLE_PLUGIN` flag (`IFlagSource`), and runs a bridge subscription
(`IBridgeSubscriptionSource`); the integration tests assert each end-to-end.

## 8. Engine-extension hooks — the C# `@hook`

Your `[SharpPlugin] IPlugin` may also implement any subset of three **engine-extension hooks** (all in
`SharpMUSH.Library.Plugins`). They are the compiled-C# analog of softcode `@hook`: intercept command
execution, and react to connection and object lifecycle. You implement the interface; the host consults it
at the right seam. Hooks **compose with** softcode `@hook` — they never replace it — and a host with no hook
plugins runs exactly as before.

```csharp
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Plugins;

[SharpPlugin]
public sealed class MyPlugin : PluginBase,
    ICommandInterceptor, IConnectionHook, IObjectLifecycleHook
{
    public override string Id => "myplugin";

    // (a) ICommandInterceptor — runs at the command seam alongside softcode BEFORE/OVERRIDE/AFTER.
    //     BeforeAsync returning false VETOES the command (skips the body, short-circuits dispatch).
    public ValueTask<bool> BeforeAsync(IMUSHCodeParser parser, string command)
        => ValueTask.FromResult(!command.StartsWith("@danger", StringComparison.OrdinalIgnoreCase));

    //     TryOverrideAsync returning non-null SHORT-CIRCUITS the built-in with your result.
    public ValueTask<Option<CallState>?> TryOverrideAsync(IMUSHCodeParser parser, string command)
        => ValueTask.FromResult<Option<CallState>?>(null);

    //     AfterAsync observes the completed command (result discarded).
    public ValueTask AfterAsync(IMUSHCodeParser parser, string command) => ValueTask.CompletedTask;

    // (b) IConnectionHook — wired as an IConnectionService.ListenState listener at boot.
    public ValueTask OnLoginAsync(long handle, DBRef player)      => ValueTask.CompletedTask;
    public ValueTask OnDisconnectAsync(long handle, DBRef? player) => ValueTask.CompletedTask;
    // (OnConnectAsync also available; all default to no-ops.)

    // (c) IObjectLifecycleHook — OnCreatedAsync fires next to the softcode OBJECT`CREATE event;
    //     OnDestroyingAsync fires before the object is destroyed (it is still readable from the DB).
    public ValueTask OnCreatedAsync(DBRef obj, DBRef creator) => ValueTask.CompletedTask;
    public ValueTask OnDestroyingAsync(DBRef obj)            => ValueTask.CompletedTask;
}
```

**Notes**

- **Implement only what you need.** Every callback on all three interfaces has a no-op default, so a plugin
  that only wants `OnCreatedAsync` implements `IObjectLifecycleHook` and overrides that one method.
- **Veto vs. override.** A `BeforeAsync` veto mirrors a softcode `IGNORE` that returns false (the command
  body is skipped, the after seams still run). A non-`null` `TryOverrideAsync` mirrors a softcode `OVERRIDE`
  (your `Option<CallState>` is returned in place of the built-in).
- **Hooks are isolated.** Every hook call is wrapped in `try/catch` by the host (`IPluginHookDispatcher` for
  command/object hooks; the connection-listener wrapper for connection hooks), so a throwing hook is logged
  and never aborts dispatch.
- **Ordering.** Command and object hooks fire in plugin load order; the first interceptor to veto or override
  wins.
- **No unification fuss.** The hook interfaces live in `SharpMUSH.Library`, which your plugin references with
  `<Private>false</Private>` — so they unify with the host automatically across the isolation boundary.

The worked hooks fixture is again `SamplePlugin`: it observes every command (and vetoes `+vetome`) via
`ICommandInterceptor`, and records created objects via `IObjectLifecycleHook`; the integration tests assert
the interceptor fires, the veto skips the command body, and the create hook is invoked.

## 8.5. Contributing a web surface — controllers, hubs, endpoints

A plugin can extend the ASP.NET host the same way an app would, across the two phases — both piped through
the loader, so you `MapX`/`AddX` and the host wires the rest.

**Services + controllers (ConfigureServices).** Your `IServiceRegistrar.RegisterServices` receives the real
`IServiceCollection`. Register services, and expose MVC controllers defined in *your* assembly by adding it
as an `ApplicationPart` (the "FromAssembly" load). Add SignalR if you map a hub:

```csharp
public sealed class Plugin : PluginBase, IServiceRegistrar, IEndpointContributor
{
	public void RegisterServices(IServiceCollection services)
	{
		services.AddControllers().AddApplicationPart(typeof(Plugin).Assembly); // discovers your [ApiController]s
		services.AddSignalR();                                                 // only if you map a hub below
		services.AddSingleton<MyService>();
	}

	// Endpoints/hubs (pipeline) — host calls this after mapping its own controllers/hubs:
	public void MapEndpoints(IEndpointRouteBuilder endpoints)
	{
		endpoints.MapHub<MyHub>("/hubs/mine");
		endpoints.MapGet("/api/myplugin/ping", () => "pong");
	}
}
```

**Keep your types inside the plugin (no shared contract assembly).** Your DTOs, service interfaces, and
event messages live **in the plugin assembly**. Do *not* put them in a shared assembly that the host or
client references: the host can't compile-reference a runtime-loaded plugin, and a third-party plugin
can't make the host (or the separately-built WASM client) recompile against its types. So the only
boundaries you get are the **generic seams** (`IServiceRegistrar`, `IEndpointContributor`, the `I*Source`
contributions — they name no plugin type) and **serialization** (HTTP / SignalR JSON). For a server→client
push, send a payload over your hub and let the **client define its own DTO** matching your wire shape.

**Hub caveat.** Map a **plain `Hub`** (not `Hub<TClient>`): SignalR's strongly-typed client builds a proxy
in a non-collectible assembly that can't reference your collectible plugin type. Use a non-generic
`IHubContext<MyHub>` + `SendAsync("MethodName", payload)` for server→client pushes.

> A plugin that contributes endpoints/controllers captures load-once state, so it is **load-once** (restart
> to reload), like the migration/flag/bridge seams. `SharpMUSH.Plugins.Scene` is the canonical end-to-end
> example: REST `SceneController`, a `/hubs/scene` `SceneHub`, scene types kept internal to the plugin, and a
> client that owns its own `SceneEventMessage` DTO. See `docs/design/plugin-system.md` (plugin-owned storage, web surface, no shared contracts).

## 8.6. Contributing portal UI + a NavBar section

You can add pages and NavBar entries to the WASM client **without shipping a browser assembly** — by
contributing a schema-driven *Application* and serving its schema/data from your own controller
(§8.5). Implement `IApplicationSource`:

```csharp
public sealed class Plugin : PluginBase, IServiceRegistrar, IEndpointContributor, IApplicationSource
{
	public IEnumerable<RegisteredApplication> GetApplications() =>
	[
		new RegisteredApplication(
			Slug: "myplugin",
			DisplayName: "My Plugin",
			Icon: null,
			Kind: "Page",                       // Page → a /apps/{slug} route; Widget → a layout-zone tile
			SchemaUrl: "/api/myplugin/schema",  // served by YOUR controller (AddApplicationPart)
			DataUrl: "/api/myplugin/data",
			SubmitRoute: null,
			MinimumRole: "Player",
			NavPlacement: "World",              // a built-in group, or a NEW name to create your own section
			Zones: [],
			Order: 100)
	];
}
```

The host overlays your apps onto the registry **in memory while you're loaded** (nothing is persisted), so
they appear in `/api/applications`, render at `/apps/myplugin` via the client's generic schema renderer, and
show up in the NavBar — under `World` here, or as their own section if `NavPlacement` is a new name. Unload
the plugin and they vanish. Access is filtered by `MinimumRole`. Compiled Blazor components are a separate,
off-by-default path; see `docs/design/plugin-wasm-components.md`.

### A view of the World map

A plugin can add its own way of drawing the World map to `/map`, beside the flat map, through the `engine/map-view`
slot (plugin contract 4.2.0, so `"minServerVersion": ">=4.2.0"` in `plugin.json`). The entry type names the view, and
the view is a Blazor component in the plugin's assembly:

```csharp
[SharpPlugin]
public sealed class Plugin : PluginBase, IMapViewSource
{
	public override string Id => "my-map";
	public override string Version => "1.0.0";

	public IEnumerable<MapView> GetMapViews() =>
		[new("names", "Names", "MyMap.dll", "MyMap.NamesView")];
}
```

```razor
@using SharpMUSH.Library.Models.Portal.Maps
@implements IDisposable

<ul>
    @foreach (var room in Host.State.Rooms.Where(room => room.Level == Host.State.Level))
    {
        <li><button type="button" @onclick="() => Host.ChooseRoomAsync(room.Room.Id)">@room.Room.Name</button></li>
    }
</ul>

@code {
    [Parameter, EditorRequired] public IMapViewHost Host { get; set; } = default!;

    protected override void OnInitialized() => Host.Changed += Redraw;
    private void Redraw() => InvokeAsync(StateHasChanged);
    public void Dispose() => Host.Changed -= Redraw;
}
```

`Host.State` holds the map, its rooms and where they stand, its levels, and what is chosen. A map made with
`@world/create` has places as well: read a window of them with `Host.ReadCellsAsync`. `Host.ToneToken` and
`Host.IconSvg` turn a tone and an icon's name into the portal's own, so the view follows the reader's theme.

A view can also show what other plugins draw over the map, such as a tabletop's tokens. Set `Overlays = true` on the
`MapView` (plugin contract 4.4.0) and give what they draw a place on the ground:

```razor
@if (Host is IMapOverlaidHost overlaid)
{
    <div data-map-plane @ref="_plane"><SectionOutlet SectionId="overlaid.Overlays" /></div>
}
```

Give that element `position: absolute`, no size, `transform-origin: 0 0`, `transform-style: preserve-3d` and
`pointer-events: none`, and as its CSS transform the whole way from the ground of the level on show to the screen. The
browser then draws the tokens as the ground is seen, and finds what is under the pointer. `IMapOverlaidHost` lists the CSS
properties the view sets beside it. Its `Solids` are walls and doors that an overlay wants to stand up. Without `Overlays`
the page offers no overlay while the view is open.

Installed plugins' views are offered while `allow_browser_code` is on. `SharpMUSH.Plugins.Map3D` is a complete view, with
a script inside its assembly.

### Something drawn over the World map

To draw over the map instead of replacing it, fill the `engine/map-overlay` slot (plugin contract 4.4.0, so
`"minServerVersion": ">=4.4.0"` in `plugin.json`). The page gets a button that shows and hides the overlay:

```csharp
[SharpPlugin]
public sealed class Plugin : PluginBase, IMapOverlaySource
{
	public override string Id => "my-claims";
	public override string Version => "1.0.0";

	public IEnumerable<MapOverlay> GetMapOverlays() =>
		[new("claims", "Claims", "MyClaims.dll", "MyClaims.ClaimsOverlay") { Packages = ["my-claims.*"] }];
}
```

The component gets an `IMapOverlayHost`. It has all a view's host has, and also:

- `Play`: the live messages whose packages the overlay names in `Packages`. None arrive while the reader isn't playing in
  that tab, so read the state from the server now and then too.
- `SendAsync`: asks this server, as the signed-in reader, at an address of your plugin's own (section 8.5).
- `ChooseRealityAsync`: shows the map in another of its realities. The page then draws each overlay anew.

It is drawn inside the map, which moves and zooms it. A point stands where the map's own rooms do when its style says so:

```razor
<span style="position: absolute;
             left: calc((@Number(x) - var(--map-left)) * var(--map-unit));
             top: calc((@Number(y) - var(--map-top)) * var(--map-unit))">Ours</span>
```

`--map-unit` is the size of one unit on the screen. What the component puts in `<SectionContent SectionId="Host">` appears
beside the map, and what it puts in `<SectionContent SectionId="Host.Bar">` in a bar over it. 

The 3D view shows overlays as well. There the ground is a slanting plane, and what you draw lies on it like a cloth. To make
something stand up, such as a token's picture, give it `transform: var(--map-stand, none)` and a `transform-origin` at its foot.
On the flat map the property isn't set, so the same style works on both. An element with `data-map-x` and `data-map-y`, where it
stands in the map's units, also gets `--map-lift`, how high the ground is there, and the attribute `data-map-behind` while a wall
hides it. To have walls or doors of your own stand up, ask the host:

```csharp
if (Host is IMapSolidsHost solids) solids.PutUp([new MapSolid(4, 2, 1, 0, 0, MapSolidKind.Door)]);
```

That is a door between the places 4,2 and 5,2 on level 0. The overlay types are experimental; see [below](#experimental-parts-of-the-contract).

The browser can load only what is in the assembly you name and what the portal has already. A plugin whose server half uses
other libraries keeps the component in an assembly of its own, as `SharpMUSH.Plugins.Tabletop` does.

### Rules that softcode brings

A plugin can let packages, and the game's own objects, decide things. Declare a slot in the plugin's `package.yaml` with
`accepts: attribute` (package format 1.35):

```yaml
slots:
  - name: check
    kind: list
    accepts: attribute
    since: 1.0.0
    description: "May refuse a claim of %<place> on %<map>. Returns the reason, or nothing."
```

Then ask it with `ISoftcodeSlots` from the server's services (plugin contract 4.4.0):

```csharp
await foreach (var answer in slots.RunAsync("my-claims/check", player, [new("map", map), new("place", place)]))
{
	if (answer.Answer is string { Length: > 0 } reason) return reason;
}
```

`RunAsync` evaluates the attribute of each package that fills the slot, in the order the administrator gave them, with the
player as `%#`. Softcode reads each value by its name, `%<map>`. `RunAttributeAsync` asks one attribute of an object, such as
the map. `QueueAsync` and `QueueAttributeAsync` run them as commands, for softcode that only hears what happened. An answer
that begins with `#-` comes back as an `Error<string>`, so decide what your plugin does when a rule is broken.

### Rules for the tabletop

The Tabletop plugin moves tokens on World maps and asks others for the rules (`help tabletop rules`). Softcode is the usual
way. A plugin references `SharpMUSH.Plugins.Tabletop.Abstractions`, names `tabletop` in its `dependencies`, and registers an
`ITabletopRules`:

```csharp
public sealed class HeavyArmour : ITabletopRules
{
	public ValueTask<string?> AnswerAsync(string question, TabletopGame game, TabletopStage stage, TabletopToken? token, string? detail, CancellationToken cancellationToken) =>
		ValueTask.FromResult(question == TabletopQuestions.Speed && token?.Name == "Knight" ? "4" : null);
}
```

`ITabletops` reads the tabletops, their stages and their tokens.

### A command for wizards, and one for players

`@tabletop` and `+tabletop` are a pattern to follow. The plugin's `@command` does exactly what it is told: it names who does it and
the full address of what it is about, and only wizards may use it. The package beside the plugin has the `+command` that people
type. That is softcode: it works out who and what is meant, checks who may, and runs the `@command`, so a game changes its rules
without touching the plugin. The portal's buttons run the `+command` too, through `api/commands`, and the plugin's web addresses only
read. `@scene` and `+scene` are made the same way.

### Experimental parts of the contract

Some map types may still change in any release: the land and town makers, tile sets as the server reads them, a map's tile
set settings (`MapDto.Tiles`), the pictures drawn with them (`IMapPicturesHost`), and overlays (`MapOverlay`, `IMapOverlayHost`). They carry .NET's
`[Experimental]` attribute, so a plugin that uses one stops building with the error `SHARPMAP001`. To use them anyway,
accept that in the plugin's project file:

```xml
<NoWarn>$(NoWarn);SHARPMAP001</NoWarn>
```

Then build the plugin again for each server release. An older build may be loaded by a newer server and fail when it calls something
that has changed. The rest of what `engine/map-view` and `engine/map-effect-kind` use is not experimental.

### An effect over the World map

A map with tile pictures can have effects: light, fog, rain. A plugin adds a kind of effect that a script of its own
draws through the `engine/map-effect-kind` slot (plugin contract 4.3.0, so `"minServerVersion": ">=4.3.0"` in `plugin.json`).
A package without code can already bring kinds made of the drawings the portal has, with its own pictures; write a plugin
when none of those will do.

```csharp
[SharpPlugin]
public sealed class Plugin : PluginBase, IMapEffectKindSource
{
	public override string Id => "map-aurora";
	public override string Version => "1.0.0";

	public IEnumerable<MapEffect> GetMapEffects() =>
	[
		new(new MapEffectKind("lights", MapEffectGround.Level,
			[MapField.Colour("colour", "#50ffb0"), MapField.Number("strength", 0, 100, 60)],
			[new MapEffectPart(MapDrawing.Script)]) { Name = "Northern lights" },
			"aurora.js"),
	];
}
```

The fields are the controls a builder gets in the map's settings. The map keeps the effect as
`{"kind":"map-aurora/lights","strength":80}`. A kind may have other parts beside the script, such as a `MapDrawing.Tint`.

The script is a module in the plugin's folder, listed under the package's `binaries` for an installed plugin. Its default
export gets the map's WebGL 2 context and gives two functions back:

```js
export default function start(gl) {
    const program = build(gl);          // your shaders and buffers
    return {
        draw({ matrix, base, middle, reach, bounds, canvas, alpha, now, settings, places }) { /* one frame */ },
        end() { gl.deleteProgram(program); },
    };
}
```

- `matrix` takes a point in tiles, east, up and south, to the canvas, in the flat map, in 3D and in 2.5D alike.
  `base` is how high the ground of the level is.
- `middle` and `reach` are what is in view: its middle, east and south, and how many tiles it is across or down.
  `bounds` is the land: left, top, right and bottom.
- `settings` has every field of the effect by its id. `places` has the middles of the places the effect names, two numbers
  each, or is null when it is on the whole level.
- `now` is the time in milliseconds, `canvas` the size in pixels and `alpha` how solid the level is drawn.

Blending is on and set for premultiplied colour. Change any state you need: it is put back after each call. A script that
throws is switched off with a line in the browser's console, and the rest of the map goes on. A script is not run for a
reader who has Reduce motion on.

`draw` is called only while the map can be seen, so not while it is folded away, scrolled past or in a background tab. Work
out every position from `now` instead of counting frames, and the drawing is right when the map comes back. While the map
can be seen, `draw` is called even when none of the effect's places are in view. If your script does a lot of work, compare
`places` with `middle` and `reach`, and return early when none of them are near.

Installed plugins' effects are offered while `allow_browser_code` is on. `examples/plugins/map-aurora` is a complete one.

### Following the play connection

A compiled component (`RenderKind = "Component"`) can follow the tab's play connection: who is playing, the
connection, the room, and the out-of-band packages the server sends that character. Declare the packages it reads in
the application's `Subscribes`, then take the cascading session:

```csharp
new RegisteredApplication(/* … */ RenderKind: ApplicationRenderKind.Component, /* … */) { Subscribes = ["myapp.*"] }
```

```csharp
[CascadingParameter] public IPlaySession? Play { get; set; }
private IDisposable? _subscription;

protected override void OnInitialized() =>
	_subscription = Play?.Subscribe(new PlaySubscription { Packages = ["myapp.state"], Delivery = PlayDelivery.Latest },
		async item =>
		{
			switch (item)
			{
				case PlayReset:
					_state = null;
					break;
				case PlayPackage package when package.Read<MyState>(maxVersion: 1) is MyState state:
					_state = state;
					break;
			}

			StateHasChanged();
		});
```

`Read` never throws: a payload of another version or shape comes back as `PlayWrongVersion` or `PlayUnreadable`.
Call `Play.ConnectAsync()` only from a player's click. Needs plugin contract 4.1 (`min_server_version: ">=4.1"`). See
`docs/design/play-events.md`.

## 9. Publishing a plugin package (package-manager DLL distribution)

Instead of asking administrators to hand-copy your DLL, you can ship it through the **package manager** as a
`kind: plugin` package. Installing it verifies your binaries against SHA-256 hashes you publish and, once the
administrator confirms, deposits them into `<installed plugins>/<id>/` for the loader to pick up at the next
start.

### Author the `package.yaml`

A plugin package is a package directory in a git repo (exactly like a softcode package) whose `package.yaml`
declares `kind: plugin` and a `binaries:` block. It carries **no** softcode `objects:` and **no**
`application:` block — only the compiled DLL(s) and their `plugin.json`:

```yaml
package: my-plugin            # also the plugin folder name; must equal plugin.json's id
version: "1.0.0"
authors: [You]
description: "What it does"
kind: plugin
binaries:
  min_server_version: ">=4.0"   # the plugin/server contract version your DLL was built against
  files:
    - file: MyPlugin.dll
      sha256: <64-hex SHA-256 of MyPlugin.dll>
    - file: MyPlugin.deps.json   # ship the .deps.json so the loader resolves your private deps
      sha256: <64-hex SHA-256>
    - file: plugin.json          # required; its id must equal the package id
      sha256: <64-hex SHA-256>
```

`file:` entries are **flat names** (no path separators) — they deposit directly into `<installed plugins>/<id>/`.
The package must list its `plugin.json`, whose `id` equals the package id; if you ship more than one DLL, name
your own in `plugin.json`'s `entry`. A package may not take the id of a plugin the server ships (such as
`scene`). Compute each hash from the built bytes, e.g. `sha256sum MyPlugin.dll`. Commit `package.yaml` **and**
the listed files together in the package directory; release versions are tagged exactly like softcode packages
(`<package-dir>/v<semver>`), and the installer reads the bytes from that commit, so a moved tag cannot smuggle
different bytes than the hash you signed.

### How an administrator installs it

A plugin package runs **arbitrary compiled C# in full server trust — there is no sandbox** (same posture as a
hand-dropped plugin). Whoever runs the server and installs it takes that responsibility. An administrator with
`packages.admin` installs it in one of two ways:

- **From a remote.** Add the git repo as a package remote and pick the package in the portal's Packages area
  (`/admin/packages`).
- **By upload.** On the Plugins tab, **Upload plugin** takes a `.zip` (at most 20 MB, unpacking to at most
  64 MB) of the package folder: `package.yaml` plus the files its `binaries` block lists, all at the top level
  of the zip (no folders, no links).

Either way the review page opens, and the apply needs the "I trust this author" box ticked
(`allow_plugin_code`). The server's `SHARPMUSH_PLUGIN_INSTALL` switch (on unless set to `false`) decides whether
it installs plugin packages at all. The package manager then verifies every file's hash, refuses anything built
for a newer `min_server_version` than the server provides or for an older major contract (`>=2.0` on a 3.x server), and deposits the verified bytes. **Your plugin loads
at the next start**; the Restart button on the Plugins tab (or `@shutdown/reboot`) restarts the engine without
dropping client connections.

Uninstalling removes `<installed plugins>/<id>/` and, if your plugin is command/function/hook-only (unloadable,
see §7), unloads it from the live engine first. An administrator can also turn a plugin off on the Plugins tab
or with `@plugin/disable <id>`; see `docs/design/plugin-system.md` (Plugin administration).

> Authoring shape is unchanged from §1–§8 — a plugin package is just the distribution wrapper around the same
> `EnableDynamicLoading` plugin DLL. The carried `MyPlugin.deps.json` and `plugin.json` are the same files you
> would otherwise hand-copy.

## Later phases (not yet available)

Loading a newly-installed plugin package into the running engine without a restart is a possible future
nicety. This guide will grow as those seams ship.
