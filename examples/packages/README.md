# SharpMUSH Softcode Packages

A **package** is a declarative description of softcode: the objects that should
exist on a MUSH and the attributes, flags, locks, and parent relationships they
carry. Packages are installed, upgraded, and authored through the web admin
panel (`/admin/packages`) using a plan/apply model — the server computes a
changeset against the live database, a wizard reviews it, and only then is
anything written. Upgrades use three-way merge against stored baselines, every
apply is recorded as a revision, and installs can be rolled back.

This folder contains the manifest format reference (format **v1**, decisions
20.1–20.20 in `docs/design/architectural-decisions.md`) and validated example
packages. Every manifest here is parsed by the test suite
(`SharpMUSH.Tests/Packages/ExamplePackageTests.cs`), so the examples are
guaranteed to stay in sync with the parser.

Packages that do not ship with the server live in the official package
library, [SharpMUSH/SharpMUSH.Packages](https://github.com/SharpMUSH/SharpMUSH.Packages),
which games can add as a remote in the admin panel. A package that leaves this
folder for the library is listed in `BundledPackages.Moved`, and every game that
installed it from here follows the library from its next start.

## Example packages

The small learning examples (`hello-world`, `starter-area`, `coast-guide`, `bbs-lite`) are in the
SharpMUSH.Guide repository, under `Examples/Packages/`.

| Package | Demonstrates |
|---|---|
| [`who-where/`](who-where/) | Multiple objects, internal refs, parents, flags, attribute trees (``CMD`WHO``, ``FUN`WHERE`<SWITCH>``), and the slot `who-where/status`, which other packages fill to add a Status column to `+who` |
| [`chargen-app/`](chargen-app/) | An application package (`kind: application`): registers a portal page, depends on a softcode package, configurable role |
| [`jobs/`](jobs/) + [`jobs-app/`](jobs-app/) | A full softcode system: commands added with `@command/add` and `@hook/override/inline`, roles and permissions declared by the package, per-object hooks, +help topics, and a Dynamic Application driven by the same code |
| [`scene-help/`](scene-help/) + [`scene-config/`](scene-config/) | Bridges: `scene` keeps its `+help` topics and its settings as its own data and depends on nothing, and each bridge is the one registration that shows them to `+help` or `+config`, so a game without either still runs scenes. Every package with topics or settings has the same pair, named `<package>-help` and `<package>-config` (`jobs-help`, `bboards-config`, ...), and the server installs a bundled one wherever both of its halves are |
| [`scene-here/`](scene-here/) | Pushes `scene_here` onto a player's context stack as they enter a room with a scene running, so the command palette offers that scene's commands with its number filled in (requires scene and the event handler) |
| [`typing/`](typing/) | Who in the room is typing. Each `Client.Typing` a client sends over GMCP (or the portal's WebSocket) is passed straight on to the room as `Client.Typing.Local`, from ``SOCKET`GMCP`TYPING`` on the event handler, so another package hears the same message one level below the event; nothing is stored. Two account preferences, share and show. Bridges `typing-help`, `typing-config` and `typing-scene` (to the members focused on the typer's scene, as `Client.Typing.CurrentScene`) |
| [`scene-safety/`](scene-safety/) | Extends another package's output without editing it: a scene detail on the Scene Logger, and contributions to scene's slots that `+scene` runs with `chain()` over what it shows (requires scene) |
| [`scene-map/`](scene-map/) | Fills the engine's slot `engine/map-mark`: a sign on each room of a World map where a scene is running, for each player as they may read scenes (requires scene and world-map) |
| [`scene-rooms/`](scene-rooms/) | Reuses another package's verbs by including them (``INC`CREATE``, ``INC`START`ID`` on the Scene Logger), copies a room by an include and an exclude list of attribute patterns, and removes what it made from a ``SCENE`STATUS`` event and an hourly sweep (requires scene and the event handler) |
| [`highlights/`](highlights/) + [`highlights-app/`](highlights-app/) | A package that keeps its own data beside another's: favourite poses in a store of its own, commands attached to the Scene Logger, a contribution to the slot `scene/pose-rule`, settings on `+config`, and a portal page whose routes check what the viewer may read, since a route runs as a wizard (requires scene) |
| [`bboards/`](bboards/) | Nested bulletin boards kept entirely in attributes: positional post numbers with a guard against a number that moved, comments and replies under a post, board locks for reading, posting and moderating, an `@input` reader, and the boards created by its `AINSTALL` rather than declared as objects |
| [`bboards-app/`](bboards-app/) | The bulletin boards as a portal page: conversations drawn as threads, pinned posts reordered by dragging, and every write running the same routine the typed command does, as the viewer |
| [`status/`](status/) | `+status`: whether a player is looking for roleplay (`lfrp`, runs out and ends at logoff) or glad to be asked (`rp_ok`), from a list of statuses the game keeps on the Status Store; shown in who-where's `+who` through the slot `who-where/status` (requires who-where) |
| [`watch/`](watch/) | A watch list run from the master room's `ACONNECT`/`ADISCONNECT` that respects page locks, DARK and a player's choice to hide; `+watch` and `+friend` follow Volund's FRIEND global, and `+watch` shows each player's `+who` status (requires who-where). One list can serve a whole account, and names only the character who added someone. The `watch-alts` bridge fills the slot `watch/together`, so `+watch/alts` follows the alts on a public `+alts` list |
| [`finger/`](finger/) | Character profiles: `+finger` and `+oocfinger` drawn with `lfields()` from a field list kept one attribute per field (``FIELD`<view>`<order>`<KEY>``), values in each player's ``PROFILE`<KEY>`` read with `get()` and hidden per field with the `visual` attribute flag, and fields the game works out from a ``SHOW`<KEY>`` beside them. [`finger-profile`](finger-profile/) makes `+finger` the portal profile (requires finger and profile-handler) |
| [`time/`](time/) | Time zones and an IC clock: `+time` shows the game's time and the player's own, `+time 8pm Pacific` converts a time (with a Discord timestamp), `+timezone` keeps the player's zone in `TZ` as PennMUSH does, and a Clock object holds the IC calendar settings and the functions other packages read the time through |
| [`info/`](info/) | Files and notes: `+info` and `+pinfo` keep public and private files on the character under trees flagged `wizard` and `no_command` on first write, and `+journal` shares entries one by one; staff (`+config info/kinds`) or a package (the `info/kinds` slot) add more kinds of file, such as `+spell`, held by a character or by another object; long texts are written a line at a time through `@input`, lists come in pages, and settings register with `+config` |
| [`health/`](health/) | Staff numbers counted from poses and scenes, drawn from `activity()`: `+health` sums up a window against the one before, `/drifting` lists regulars who slowed down, `/cohorts` how each approval month stayed, `/rooms` busy and dead rooms, `/when` a weekday-by-hour map. Settings through `+config health` |
| [`health-jobs/`](health-jobs/) | Joins health and jobs: a Staff load section in `+health` and `+health/staff`, open jobs and the oldest waiting on staff per staffer, attached as a summary filter and an `` INC`VIEW`STAFF `` view (requires health and jobs) |
| [`census/`](census/) | `+census`: counts and lists the characters by dimensions from a `+config` table (an attribute such as ``APP`THEME``, a role, how long since last on or since made, how many characters share the account), with filters and breakdowns joined by `/`, worked out in parts like `+who` so a big game stays under the invocation limit; a package adds a kind of dimension with ``KIND`<NAME>``. [`census-finger`](census-finger/) counts by `+finger` fields (requires census and finger); [`census-profile`](census-profile/) shows the portal's Characters page by the dimensions staff choose (requires census and profile-handler) |
| [`multidescer/`](multidescer/) + [`multidescer-app/`](multidescer-app/) | `+desc`, `+wear` and `+remove`: whole descriptions and pieces kept on the character under a `wizard`-flagged ``MULTIDESC`` tree, pieces put together into `DESCRIBE` in the order of the player's slots (each with its paragraph, the slots it covers and how many may be worn), which start as a `+config` table and which each player can change, `<slot>` markers in a whole description, outfits as saved sets of pieces, typed text stored as `decompose()` so `look` shows it as typed, and `+shortdesc`, and a portal page at `/apps/descs` that runs the same routines as the commands |
| [`achievements/`](achievements/) | `+achievements`: plaques staff award, kept on a store of its own keyed by a number that never changes and by objid, so renames change nothing else; each drawn with `box()` in the colour, border and theme staff set. A character features a few with `/feature`, read back filtered to what they hold, which [`achievements-finger`](achievements-finger/) shows on `+oocfinger`; [`achievements-app`](achievements-app/) is the staff page and [`achievements-profile`](achievements-profile/) the profile widget |
| [`staff/`](staff/) | `+staff`: every character holding a staff role, found with a role lock search rather than a list kept by hand, and the duties each holds from a `+config` table whose entries name their holder by objid; `+staff/on` and `/off` say who is on duty, and packages that fill the slot `staff/status` change that column. [`staff-status`](staff-status/) adds each staff member's `+status` there (requires staff and status) |
| [`relationships/`](relationships/) | Relationships: `+rel/set` asks, `+rel/confirm` takes the pair of the type (Parent and Child), `+rel/hide` keeps one between the two players and staff, `+rel/note` a private note; the type table is ``DATA`TYPE`<KEY>`` with its pair and tone, a card's lines are ``LINE`<order>`<KEY>`` with ``SHOW`<KEY>``, and the portal reads the web and the card from HTTP routes |
| [`relationships-scene/`](relationships-scene/) | Last scene together on the `+rel` card and the name card, from `scenelist()`; a package of its own so a game without the Scene System never calls it |
| [`relationships-app/`](relationships-app/) | The relationship web on the profile page: a widget application of scope `profile` drawn with the schema `graph` element |
| [`relationships-card/`](relationships-card/) | The name card's relationship lines: a widget application of scope `card`, drawn on the hover card and the Play sheet |
| [`plus-config/`](plus-config/) | A registry other packages attach to: each keeps its settings on its own object as ``DATA`CONFIG`<NAME>`` with leaves saying the type and limits, and `+config` lists, checks and writes them (discord-scenes, finger, health, highlights, info, relationships, scene, scene-safety, status, time, timeline and who-where register theirs) |
| [`timeline/`](timeline/) | IC dates on scenes and a timeline per character: a scene gets the time package's IC date when it starts (through the Scene plugin's ``SCENE`STATUS`` event), `+scene/date` dates a flashback, and `+timeline` lists a character's finished scenes in IC order, as the portal's character timeline does (requires scene and time) |
| [`discord/`](discord/) | The game's side of the Discord plugin: declares the `discord.admin` permission and the Discord Admin role that allows it, and defines the `discord` feed kind, so every line sent on `discord/<channel id>` is posted in that linked Discord channel |
| [`discord-scenes/`](discord-scenes/) | Scheduled scenes in the Discord server's Events tab: through the Scene plugin's ``SCENE`STATUS`` and ``SCENE`CHANGE`` events, a scene with a time still to come is published with `@discord/event`, moved when it is rescheduled, shown as happening when it starts and ended when it finishes or is cancelled. Settings through `+config discord-scenes` (requires discord, scene and both plugins) |
| [`notifications/`](notifications/) + [`notifications-app/`](notifications-app/) | The rules behind push notifications: subscriptions to the ``PAGE`MESSAGE`` and ``MAIL`RECEIVED`` events on the event handler call `@push` when the player wants that kind, the same settings are a `+notify` command and a portal form, and other packages add a kind and send it with ``@trigger/args`` on ``API`SEND`` |
| [`groups/`](groups/) | Guilds, factions, crews and clubs: `+group` keeps members, ranks, OOC roles, titles, logos, invitations, applications and subgroups. A group is a role, and each permission a member can have is one of the game's own, so locks ask for `role^group-<key>` or `perm^group.<key>.<permission>`; a group's chat channels are locked to its role. Its slots take more switches, card lines, and code that runs when a member joins or leaves |
| [`groups-bboards/`](groups-bboards/) | `+group/board` gives a group a bulletin board only its members can read and post on (requires groups and bboards) |
| [`groups-profile/`](groups-profile/) | Shows the portal's Characters page by group, with each group's logo and description and its members by rank, once staff set `+config groups/page=yes` (requires groups and profile-handler) |
| [`roster/`](roster/) | A character roster: `+roster` lists the characters that can be played, staff add and remove them and give them to accounts with `account()`, `accountchars()` and `@account/link`, and the `player`link`/`player`unlink` events keep it right when an account is changed some other way. It defines no way to apply; a game adds one by setting a ``DATA`ROUTE`<SWITCH>`` on the Roster |
| [`roster-jobs/`](roster-jobs/) | `+roster/apply` through the job queue: an application is a job in a Roster bucket, and approving it gives the character to the applicant's account (requires roster and jobs) |
| [`availability/`](availability/) | When characters are free: `+avail/busy` and `+avail/free` keep dates, ranges and repeating patterns (weekly, every 2 weeks, the 2nd Tuesday, until a date, with dates skipped) in the player's own zone, on a store of its own rather than on the characters so notes stay private, and `+avail/find` lists the times a group is all free; another package adds a switch with a ``DATA`ROUTE`` leaf and a footer line through the slot `availability/find` (requires time) |
| [`availability-app/`](availability-app/) | `+avail` on the portal: a widget application of scope `schedule`, drawn under the scene schedule and at `/apps/availability` (requires availability) |
| [`scene-availability/`](scene-availability/) | A bridge: `+avail/scene` finds a time a scene's cast is all free, `+avail/find` offers to book the first time as a scene, a contribution to the slot `scene/card` shows who of a scheduled scene's cast is free at its time, and one to `scene/free-times` shows in the portal's scheduling form when players are free (requires availability and scene) |
| [`gmcp/`](gmcp/) | The standard GMCP modules in the Iron Realms shapes Mudlet reads (Room, Comm, Char.Items, Char), from engine events on the event handler (``OBJECT`MOVE``, ``PLAYER`CONNECT``, ``CHANNEL`MESSAGE``, ``PAGE`MESSAGE``, ``SOCKET`GMCP``), every send through `oob(..., supported)`, one settings table that turns each module on or off. Char watches the attributes it reports with `@attribute/watch` and answers on ``WATCH`<attribute>`GMCP``, so nothing polls |
| [`gmcp-mudlet/`](gmcp-mudlet/) | A gmcp add-on with what is Mudlet's own: Client.GUI and Client.Map answering ``SOCKET`GMCP``'s Core.Hello, External.Discord.Info and Status, a `+gui on/off` command, and every URL a `+config` setting. Another client's own packages would be another `gmcp-<client>` add-on |
| [`gmcp-mudforge/`](gmcp-mudforge/) | A gmcp add-on for MudForge's graphical map: it answers ``SOCKET`GMCP``'s MudForge.Map.Range with everything around the player, keeps what each connection was last sent on its own object and sends only the difference after each move, and takes the hour from another package through an `exclusive` slot |
| [`alts/`](alts/) | Privacy by account: `+alts` reads `account()` and `accountchars()` from a WIZARD object and decides itself who sees what, keeps each account's choices on a store keyed by account rather than on a character, splits an account into numbered groups never linked to each other, answers other packages through ``API`TOGETHER``, and hears `` PLAYER`UNLINK `` beside other packages through ``PLAYER`UNLINK`ALTS`` on the event handler |
| [`onboarding/`](onboarding/) | A getting-started checklist that depends on nothing: `+welcome`, steps kept as a `+config` table, steps that tick themselves off through a ``CHECK`<KEY>`` beside them, the copy shown at login on the connection that logged in (``PLAYER`CONNECT`` on the event handler), and other packages adding steps through bridges: [`onboarding-help`](onboarding-help/), [`onboarding-config`](onboarding-config/) and [`onboarding-chargen`](onboarding-chargen/) |
| [`autoset/`](autoset/) | Roles on game events: rules kept as a `+config` table give and take roles when a character is created, logs in (each time, or the first time), is linked to an account, or gains or loses a role, heard through ``PLAYER`CREATE``, ``PLAYER`CONNECT``, ``PLAYER`LINK`` and ``ROLE`ASSIGN``/``ROLE`UNASSIGN`` on the event handler. `gain` of `approved` is approval, by an application or by hand. `+autoset` lists the rules and runs one now; bridges [`autoset-help`](autoset-help/) and [`autoset-config`](autoset-config/) |

## The manifest: `package.yaml`

A package is a directory containing a `package.yaml` manifest. The manifest is
**desired state**, not a command script — there is no ordering, no `@create`
lines, and crucially **no dbrefs**. Object identity is expressed through
`{{ref}}` tokens that the install engine resolves to real dbrefs at apply time.

```yaml
format: 1                       # manifest format version (omit = 1; 1.2 adds roles, 1.3 settings, 1.4 wiki pages, 1.5 attribute entries, 1.6 the engine range, 1.7 plugins, 1.8 attribute indexes, 1.9 attribute watches, 1.10 category, 1.15 grants, 1.16 title, 1.17 wiki properties, 1.18 text, decimal and date wiki properties, 1.19 function invocation limits, 1.20 subcategory and bridge, 1.21 preferences, 1.22 theme packages, 1.23 a json preference's version, 1.24 commands, 1.25 an object's privilege, 1.26 wiki packages, private pages and images, 1.27 a private page's listed flag, 1.28 slots and contributions, 1.31 an application's unread count, 1.32 theme styles, 1.33 tile maps, 1.34 kinds of map effect, and a tile set's genres, sample, landmarks and smoke, 1.35 attribute entries that store object IDs only, 1.36 a shared wiki collection, 1.37 patterns in grants)
package: myrddins-bbs           # required — id slug: lowercase, digits, hyphens, ≤64 chars
title: "Bulletin Boards"        # required from format "1.16" — the name people choose the package by; ≤60 chars
version: 2.4.1                  # required — semantic version
authors: [Myrddin]              # optional — list (or single string)
description: "Bulletin Board"   # optional
license: MIT                    # optional — SPDX expression recommended
homepage: https://example.com   # optional
keywords: [bbs, boards]         # optional — up to 5, feeds browse/search
category: Community             # optional (format "1.10", quoted) — the group the setup wizard lists it under
subcategory: Boards             # optional (format "1.20") — the group within the category the package library lists it under
bridge: false                   # optional (format "1.20") — true for a package that joins two others, both in depends
convention_prefix: BBS_         # optional — advisory attr prefix, not enforced
requires_server: ">=0.1"        # optional — the lowest SharpMUSH version it runs on
verified_server: "2.0"          # optional — the newest SharpMUSH version it was tested on (format 1.6)
maximum_server: "2"             # optional — only for a known break: the newest it runs on (format 1.6)
plugins: [scene]                # optional (format 1.7) — plugins its code calls; it installs only while they run

depends:                        # optional — other packages this one requires
  - volund-core: ">=1.0"        # shorthand: id + version constraint
  - some-util                   # bare id = any release version
  - package: who-where          # full form: adds a source hint (see below)
    version: ">=1.0"
    source:
      repo: https://github.com/SharpMUSH/SharpMUSH
      path: examples/packages/who-where/
      branch: main

conflicts:                      # optional — cannot be installed alongside
  - legacy-bbs: "<2.0"

replaces: myrddins-board        # optional — id this package supersedes

configure:                      # optional — installer-supplied parameters
  bbs_storage:
    label: "Object that stores posts"
    type: dbref                 # dbref (default) | string | number | boolean
  board_name:
    label: "Board display name"
    type: string
    default: "Community Board"  # defaults allowed except for dbref type

objects:                        # required — at least one object (optional when wiki: is given)
  - ref: bbs_global             # required — unique intra-package name (lowercase)
    type: thing                 # required — thing | room | exit | player
    name: BBS Global Object     # required — in-game name
    parent: "{{bbs_parent}}"    # optional — a single ref token
    location: "{{?bbs_storage}}"  # optional for things; required for exits
    previous_refs: [bbs_main]   # optional — retired names of this object (renames)
    flags: [no_command]         # optional — object flags
    privilege: admin            # optional (format "1.25") — admin, staff or builder; see Staff level
    function_invocation_limit: 100000  # optional (format "1.19") — its own function call budget
    locks:                      # optional — lock values by lock type
      use: "{{bbs_parent}}"
    attributes:                 # optional — attributes to set
      CMD_+BBREAD:              # full form: value + attribute flags
        value: |-
          $+bbread *:@pemit %#=[u({{bbs_parent}}/FN_READ,%0)]
        flags: []
      FN_HEADER: "[rule(Board)]"    # shorthand: quoted one-liners only

  - ref: bbs_parent
    type: thing
    name: BBS Parent Object
```

### Writing MUSHcode values: always block scalars

YAML mangles raw code: double quotes process `\` escapes (or hard-fail on
unknown ones), and *unquoted* values are worse — a leading `&CMD` is silently
eaten as a YAML anchor, a mid-value ` #` starts a comment and silently
truncates (`think #123` becomes `think`), and values starting with
`@ % [ { * ! | -` break outright.

**Write every MUSHcode value as a block scalar (`|-`).** Block scalars carry
backslashes, brackets, `$patterns`, `%subs`, and ` #dbrefs` byte-for-byte.
Single-quoted strings are acceptable for trivial one-liners (double any
embedded `'`). Never use plain or double-quoted style for code. Two block
scalar rules: indent with spaces (tabs are a YAML error) and use `|-` (strip)
unless you want a trailing newline.

### Literal brackets and parentheses

The escaping rules are the language's, not the package format's — see the
`writing-sharpmush-softcode` skill, in its `references/language.md`. In short:
`%[` `%]` `%(` `%)`, and `[[]x[]]` is not an escape for anything — an empty
`[]` evaluates to nothing.

Two places it bites a manifest in particular:

- A bare `(` inside a `rule(...)` or `box(...)` title closes the call
  early, so the title truncates at the paren and the `)` leaks out after it.
- A `+help` topic body is evaluated before it is rendered, so
  `+help/list [<source>]` documents a syntax with no brackets in it. Write
  `%[<source>%]` or `\[<source>\]`.

### Refs: `{{...}}` tokens, never dbrefs

| Syntax | Kind | Resolved from |
|---|---|---|
| `{{name}}` | internal | Another object defined in this package |
| `{{pkg/name}}` | cross-package | An object owned by `pkg`, which must be listed under `depends:` |
| `{{$name}}` | well-known | Server configuration: `room_zero`, `master_room`, `player_start`, `god`, `package_manager`, `http_handler`, `event_handler`, `ancestor_player` (servers may add more) |
| `{{?name}}` | configure | The installing admin, prompted during review; must be declared under `configure:` |

Refs appear in `parent:` / `location:` / `destination:` fields (exactly one
token, quoted — a bare `{` confuses YAML), and anywhere inside attribute and
lock values.

**How refs resolve at apply time (decision 20.21):** installed code never
contains raw dbrefs. In attribute values, each token becomes a
`` [v(PM`REFS`NAME)] `` recall, and the engine maintains a `` PM`REFS`NAME ``
attribute on every object whose code uses the ref, holding the resolved
objid (or configure value). Cross-package refs namespace by dependency id
(`` PM`REFS`WHO-WHERE`WW_FUNCTIONS ``). That keeps installed code readable,
lets admins re-point a ref by editing one attribute — and because the ref
attrs are baseline-managed, a local re-point survives upgrades as a kept
local change. Structural fields (`parent:`/`location:`/`destination:`) and
lock strings are not function-evaluated, so they resolve to dbrefs directly.
The `` PM` `` attribute tree is reserved: manifests may not define attributes
under it, and ref names must be unique across kinds within a package (an
object ref `storage` and a configure key `storage` would collide in
`` PM`REFS`STORAGE ``).

Rules, all enforced at parse time:

- Ref names are **case-insensitive** (`{{BBS_PARENT}}` ≡ `{{bbs_parent}}`);
  define them in lowercase.
- **Every `{{...}}` token must be a valid, resolvable ref.** Malformed bodies,
  unresolved internal refs, unknown well-known names, undeclared `{{?refs}}`,
  and `{{pkg/...}}` refs to packages not in `depends:` are all hard errors.
- Literal `{{` in code must be escaped by doubling: `{{{{` produces `{{`.
  (Nested MUSHcode brace groups like `@switch x={{a},{b}}` are fine as-is —
  only exactly-double braces around a simple token are parsed.)
- Only **dbref-typed** configure refs may be used in
  `parent:`/`location:`/`destination:`.

### Object placement

- **Exits** require `location:` (source room) and `destination:`.
- **Rooms** may not declare `location:` (and only exits get `destination:`).
- **Things/players** may declare `location:`; without one they land in the
  Package Manager wizard's inventory.

### Attach mode: managing attributes on an existing object

Some packages need to manage the *softcode on a core object they don't create*
— e.g. the configured HTTP handler, the master room. An object entry with a
`target:` ref is an **attach object**: the package manages only its declared
attributes and never creates, restructures, or destroys it.

```yaml
objects:
  - ref: handler
    target: "{{$http_handler}}"   # an existing object to manage attributes on
    attributes:
      GET: |-
        think routed
```

- Only `ref`, `target`, and `attributes` are allowed — no
  `type`/`name`/`parent`/`location`/`destination`/`flags`/`locks`.
- The `target` must resolve to an object that already exists (the package can't
  create it). Three kinds: `{{$well_known}}`, `{{?configure}}`, or
  `{{dependency/ref}}` — an object **another package provides** (it must be a
  declared dependency). A same-package ref is not a valid target; put the
  attributes on the created object directly.
- The package records the managed attributes (so upgrades three-way-merge and
  uninstall removes them) but **not** the object — uninstall leaves it in place.
- **A provider can't be uninstalled while attached:** if package B attaches to
  an object package A created, A's uninstall is blocked until B is removed (or
  forced). The `http-handler` / `profile-handler` pair are the canonical attach
  packages — `profile-handler` adds its routes as backtick children of
  `http-handler`'s verbs and depends on it.

### Versions and constraints

Versions are SemVer: `MAJOR[.MINOR[.PATCH]][-prerelease]` (`2.4.1`, `1.0`,
`3.0.0-beta.1`). Prerelease precedence follows SemVer 2.0.0 exactly:
`alpha < alpha.1 < alpha.beta < beta < beta.2 < beta.11 < rc.1 < release`.
Build metadata (`+...`) is not supported.

Dependency constraints support `>=`, `>`, `<=`, `<`, `=` and bare versions
(exact match). Space- or comma-separated clauses are ANDed. Caret/tilde
ranges (`^1.2`, `~1.2`) are **not** supported — write `>=1.2`. Add an upper
bound (`>=1.2 <2.0`) only when you know version 2.0 breaks your package; see
[Engine version range](#engine-version-range-format-16).

**Prereleases are never selected implicitly**: `>=1.0` does not match
`2.0.0-beta`. A prerelease only satisfies a constraint when some clause names
a prerelease on the same `major.minor.patch` tuple (`>=1.2.3-alpha` matches
`1.2.3-beta` but not `1.3.0-beta`).

A package cannot depend on itself, duplicate ids are rejected, and an id may
not appear in both `depends:` and `conflicts:`. `provides:`, `recommends:`,
and `suggests:` are reserved for a future format version.

#### Source hints — where to find a dependency

A dependency can say where it lives, so an unmet dependency becomes
"requires who-where >=1.0 — fetch it from this repo?" instead of a dead end.
Use the full mapping form (a `package:` key marks it; this also means
`package` itself is reserved as a dependency id):

```yaml
depends:
  - package: who-where
    version: ">=1.0"            # optional; omit for any release version
    source:                     # optional
      repo: https://github.com/SharpMUSH/SharpMUSH
      path: examples/packages/who-where/  # optional — package directory in a monorepo
      branch: main              # optional — defaults to the remote default
```

`source:` also accepts a bare repo URL string. The hint is advisory: the
installer shows it (with the usual trust warnings for repos that aren't
configured remotes) and the admin decides whether to fetch from it. It never
overrides an already-configured remote for the same package.

### Renames

Objects: list retired ref names in `previous_refs:` so an upgrade treats the
change as a rename (same dbref) instead of destroy-and-recreate — on a live
MUSH, everything pointing at the old dbref would otherwise break. Packages:
`replaces: old-id` carries registry continuity across a package rename.

### Validation: errors vs. warnings

The parser (`PackageManifestService`) validates the whole document and reports
**every** issue with a precise path (e.g. `objects[2].attributes.FN_READ`).

Errors (manifest is rejected): missing/invalid `package`, `version`, or
`objects`; invalid slugs, ref names, or object types; duplicate refs,
attributes, or dependency ids; any invalid or unresolvable `{{token}}`;
parent cycles; exits without location/destination (or location on a room /
destination on a non-exit); configure type violations (dbref defaults,
non-dbref refs in placement fields); self/overlapping depends-conflicts;
an invalid `kind`; an application package missing its `application:` block or
declaring `objects:` (and vice-versa for a softcode package); an invalid
application slug, type, role, or zone; format major newer than supported.

Warnings (manifest is accepted): unknown keys (typo detection); reserved keys
(`provides`, `recommends`, `suggests`, configure `pattern`); declared-but-
unused configure refs; more than 5 keywords; format minor newer than
supported.

## Roles and permissions (format 1.2)

A package can bring the roles and custom permissions its softcode checks, and
the categories they sit in. Declare them beside `objects:` and set
`format: 1.2`; an older server warns and ignores the blocks.

```yaml
format: 1.2
package: requests
version: 1.0.0

categories:                     # each list optional; a category needs a description
  roles:
    - name: Requests
      description: Roles for working the request queue.
  permissions:
    - name: Requests
      description: Permissions for the request queue.

permissions:                    # custom permissions only, checked with permission() or PERM^ locks
  - name: requests.handle
    category: Requests          # declared above, or already in the game
    description: Work on any request.

roles:
  - slug: handler               # what roles() lists and hasrole() takes
    name: Request Handler       # optional display name (defaults to the slug)
    category: Requests
    color: "#4fc3c8"            # optional
    priority: 11                # optional, 1-29: always below the wizard role
    permissions:                # custom permissions only: allow | deny
      requests.handle: allow
```

A role may allow or deny only custom permissions. Built-in ones (`wiki.admin`,
`game.wizard`, ...) are the game's to hand out with `@role`, so installing a
package never grants staff powers. A package cannot declare a system role, and
a plugin (`kind: plugin`) package cannot declare any of these blocks.

What install, upgrade and uninstall do:

- **Install.** An item the game lacks is created and becomes the package's.
  One the game already has (a `Staff` category, a `helper` role) is used as it
  is: the package never changes or removes it. A role or permission another
  installed package owns blocks the plan, as does a role naming a category or
  permission that neither the package nor the game has.
- **Upgrade.** The package's items are merged field by field against what the
  previous version declared: a field the new version changes takes the new
  value, and every other field keeps what the game has. Renaming the package's
  role, or denying one of its permissions on it, survives an upgrade that
  does not touch that field.
- **Dropped items and uninstall.** A role nobody holds, a
  permission no remaining role sets, and an empty category are removed. One
  the game still relies on (a role someone holds, a permission a role still
  sets, a category with something in it) is kept and stops being the
  package's, so reinstalling treats it as the game's own. Removing a
  permission also clears every account and object override of it.
- **Rollback** restores objects and attributes only; roles, permissions and
  categories stay as they are.

### Grants on the game's roles (format 1.15)

`grants:` allows the package's own permissions on roles the game already has,
such as `wizard` and `royalty`, which a package cannot declare. Each role maps
to a list of permissions the package declares under `permissions:`.

```yaml
format: "1.15"
package: requests
version: 1.1.0

grants:
  wizard: [requests.handle]
  royalty: [requests.handle]
```

A role the package declares sets its permissions under `roles:` instead, and a
built-in or another package's permission cannot be granted. The review screen
lists each grant before the apply.

- **Install and upgrade.** The permission is allowed where the role leaves it
  unset, and that grant is the package's. A role that already allows or denies
  it is left alone. A grant the game has since cleared
  (`@role/clear wizard=requests.handle`) stays cleared through upgrades.
- **RhostMUSH's staff levels.** On a game that has them, a grant on `wizard` also
  goes to `immortal`, one on `royalty` to `councilor`, and one on `builder` to
  `architect`. Name only the built-in role. A level made after the package was
  installed gets its grants then, and one the game clears stays cleared.
- **Dropped grants and uninstall.** The permission is cleared from the role if
  the role still allows it, so the permission itself can go with the package.

#### Patterns (format 1.37)

A package whose softcode defines permissions while the game runs can't list them
in the manifest. It can grant a pattern instead: the start of the permissions'
names, and `.*`.

```yaml
format: "1.37"
grants:
  wizard: [softcode.groups.admin, group.*]
```

`group.*` allows the role every custom permission whose name starts with
`group.`, those defined later included. Such a permission must still be defined
with `@permission/define`, and a role that sets one by name keeps that setting.

Use a start that only your package uses. An install stops when the pattern would
cover a permission another installed package declares, and so does one of a
package declaring a permission that an installed package's pattern covers. A
pattern that would cover a built-in permission, such as `wiki.*`, is an error.

## Configuration options (format 1.3)

A package can set configuration options, the ones `@config/set` sets. Declare
them in `settings:` and set `format: 1.3`; an older server warns and ignores
the block.

```yaml
format: 1.3
package: messages
version: 1.0.0

objects:
  - ref: messages
    type: thing
    name: Messages

settings:                       # option name as @config lists it: value
  messages_object: "{{messages}}"   # a dbref option may name one object ref
  noisy_whisper: "yes"          # otherwise the value @config/set would take
```

The option must exist and be one `@config/set` can set (not a file path, a
list with a command of its own, or one of God's options), and a literal value
must be one the option takes; the manifest is refused otherwise. A ref is
allowed only on a dbref option, and must be the whole value. When the package
is planned, each value is also checked against the live configuration: a
value outside the option's range, or one the game's validators refuse, blocks
the plan rather than being clamped. A plugin package cannot declare
`settings:`.

The review screen lists each option with its value now and after, and asks
the installer to confirm before applying a package that changes one.

- **Install.** Each option is set, and the value it replaced is recorded. An
  option another installed package sets blocks the plan: uninstall that
  package first.
- **Upgrade.** A value the new version changes is set again. A value it
  leaves as it was keeps whatever the game has now, so an administrator's
  `@config/set` survives.
- **Dropped options and uninstall.** The option gets back the value the
  package replaced, unless the game has changed it since the package set it;
  then it is left as it is.
- **Rollback** leaves configuration options as they are.

## Wiki pages (format 1.4)

A package can ship wiki pages. Declare them in `wiki:` and set `format: 1.4`;
an older server warns and ignores the block. A package whose `wiki:` is all it
has — a **content pack**, such as a rules reference or a setting primer — may
leave out `objects:` altogether.

```yaml
format: 1.4
package: coast-guide
version: 1.0.0
locale: en                      # the pages' language; default the game's wiki default locale

wiki:
  - page: main:coast_road       # required — namespace:slug, the page's identity; never taken from the title
    title: Coast Road           # required
    categories: [Travel]        # optional — category names
    file: wiki/coast-road.md    # the body: a file inside the package directory...
  - page: category:travel
    title: Travel
    pin: true                   # category pages only: pin the category to the wiki home
    file: wiki/category/travel.md
  - page: main:smugglers
    title: Smugglers
    published: true             # optional — default true; false ships a draft
    requires:                   # optional — what the page itself requires, per action
      view: [coast.gm]          # view | edit | delete
      edit: [wiki.admin]        # a permission, or since format 1.36 a lock: ["@{{jobs/jobs}}/staff"]
    markdown: |                 # ...or inline Markdown; exactly one of file and markdown
      # Smugglers
      The smugglers use the sea caves below the [[Coast Road|main:coast_road]].
```

- **`page`** is `namespace:slug`, such as `main:blinded`,
  `help:orc_license_notice` or `category:conditions`. The namespace is
  required and written in lower case: `main`, `help` or `category`.
  Biographies (`character`) and engine pages (`system`) are the game's, and a
  package cannot ship them. The slug is one the wiki keeps as it is:
  lowercase, `_` for a space, no `#`, `?` or `:`. A `/` makes a subpage
  (format 1.36): `help:house_rules/pets` is below `help:house_rules`. Changing either part
  makes a new page and drops the old one; a page may be listed once. A
  category page's slug is the category's key: `category:lowered_abilities` is
  the page of the category `Lowered Abilities`.
- **Links name pages in full.** Every wiki link in a page's text is
  `[[Display|namespace:slug]]` (the namespace prefix in any case, the slug as
  the wiki keeps it), so it reaches the same page however the game titles it
  and whichever language reads it. A bare `[[Blinded]]`, or a title such as
  `[[Help:ORC License Notice]]`, is an error naming the file and the link. A
  link to a page outside the package is fine; one that looks like a typo for a
  page the package ships — the same slug in another namespace, or a page whose
  title is the slug — is a warning.
- **`file`** is a path relative to the package directory, with `/` between
  folders and no `..`. The file is UTF-8 text of at most 1 MB. It is read
  once, when the package is planned, so the review screen and the install see
  the same text. `sharpmush-package validate` and the repo validator read
  every file the same way.
- **Page text is literal Markdown.** `{{ref}}` tokens are not substituted in
  it, and softcode does not read it: data softcode uses belongs in attributes.
- **`requires`** names, per action, the permissions a reader needs on top of
  the wiki's own rules. Each is built in (`wiki.admin`) or a custom
  permission: declared in the same manifest's `permissions:`, or one the game
  already has, which the plan checks. An undeclared custom permission is a
  warning when the manifest is read.
- **`locale`** is the language the pages are written in; a game that reads
  in several languages translates them from it.

- **`wiki_collection`** (format 1.36) is a top-level key naming a package in
  `depends:`. The pages are then listed on the wiki home in that package's
  collection, instead of a collection of their own. The other package still owns
  the collection's name and landing page, so `wiki_collection_name` and
  `wiki_landing_page` are errors beside it.

A plugin package cannot declare `wiki:`.

Pages are written as the Package Manager wizard, each revision summarised with
the package and version (`coast-guide 1.0.0`). The review screen lists every
page with what the install does to it.

- **Install.** A page the game does not have is created. A page the game
  already has exactly as the package ships it is adopted without a write. A
  page the game has otherwise is a conflict: keep mine (the default) leaves
  the game's page alone and the package does not own it; take theirs writes
  the package's page over it. A page another installed package owns blocks
  the plan: link to a page of your own instead.
- **Upgrade.** Each page merges three ways, the game's page against what the
  package last wrote against the new version. The body merges line by line:
  where only one side changed a passage, that side's lines are kept, and the
  result is written as one revision (`coast-guide 1.1.0, merged`). Where both
  changed the same passage differently, the page is a conflict: the review
  screen shows the base, the game's page, the new version and the merge with
  each clash marked, and the administrator keeps the game's (the default), takes
  the package's, or edits the merge. The title and the published flag merge
  as values; categories, requirements and the pin as sets, so a category
  staff added stays. A page staff deleted stays deleted unless the new
  version changed it, which is a conflict.
- **Dropped pages and uninstall.** A page nobody changed — every field as the
  package wrote it, and no translation of its own — is deleted, after the
  rest of the operation has been saved, and its category is unpinned if the
  package pinned it. A page staff changed stays as the game's page, and the
  notes say so.
- **Rollback** leaves wiki pages as they are; a page's own history is the way
  back for its text.

## Wiki properties (format 1.17)

A page's facts state only properties the game defines (`help wiki facts`).
`wiki_properties:` defines the ones a package's pages state, as
`@wiki/property` would. Each key is the property, `<group>:<name>`:

```yaml
format: "1.17"
package: pf2e-remaster
version: 1.4.0

wiki_properties:
  pf2e:level:
    type: number
    label: Level
  pf2e:tradition:
    type: keyword
    multiple: true
    values: [arcane, divine, occult, primal]
    description: The magic traditions a spell belongs to.
```

- `type`: `number`, `keyword`, `page` or `boolean`; from format 1.18 also
  `text`, `decimal` or `date`. Required.
- `multiple`: `true` if a page may state several values. Default `false`.
- `values`: the keywords a keyword property allows. Omit it to allow any.
- `label` and `description`: what readers see.

The review screen lists each property before the apply.

- **Install.** A property the game lacks is defined, and is the package's. One
  the game already defines is left as it is when it takes what the package
  states: the same type and number of values, and every keyword the package
  lists. Otherwise the install is blocked until staff change or remove it with
  `@wiki/property`. A property another package defines blocks.
- **Upgrade.** Each field merges three ways, so a label staff changed stays
  unless the new version changes it too.
- **Dropped properties and uninstall.** The property is removed. Pages keep the
  facts they state, and defining the property again finds them.

## Attribute entries (format 1.5)

A package can add standard attributes to the game's `@attribute` table: the
default flags every new copy of the attribute gets, and a `limit` or an `enum`
its values must meet. Declare them in `attributes:` and set `format: 1.5`; a
manifest with `attributes:` and an older format is refused. Before 1.5 a
package could only do this from `AINSTALL` softcode.

```yaml
format: 1.5
package: jobs
version: 2.0.0

attributes:                     # attribute name: the entry @attribute would make
  BBPOST_COUNT:
    flags: [no_command, wizard] # default flags, as @attribute/access takes them
  JOB`STATUS:
    enum: [new, staff, player, held, closed]   # as @attribute/enum: a value must name one
  JOB`TITLE:
    limit: '^.{1,60}$'          # as @attribute/limit: a caseless regular expression
  JOB`DUE:
    enum: [this week, next week, someday]
    delimiter: '|'              # choices with spaces need another delimiter
  JOB`OWNER:
    flags: [wizard]
    retroactive: true           # also give these flags to every copy already on an object
```

The name is one `@attribute` takes, upper-cased, with `` ` `` only between
branches. Each flag must be an attribute flag (`branch` is structure, not a
default). A `limit` must compile as `@attribute/limit` compiles it, and an
entry takes a limit or an enum, not both, since each replaces the other. A
plugin package cannot declare `attributes:`. The plan checks each entry against the game's
live table, and its flags against the game's attribute flags.

- **Install.** An entry the game lacks is created and becomes the package's.
  An entry the game already has is the game's: the package uses it as it is
  and never changes or removes it. If the game's entry has a different `limit`
  or `enum` from the one the manifest declares, the plan is blocked and says
  so; different default flags are only noted. An entry another installed
  package owns blocks the plan.
- **Retroactive.** Default flags reach new copies of the attribute only,
  unless the entry sets `retroactive: true`: then, whenever the apply writes
  the entry's flags, or a new version turns `retroactive` on, every copy already on an object gets exactly those flags
  (its `branch` flag kept, its owner unchanged). The review screen shows how
  many existing copies change, and asks the installer to confirm first.
- **Index (format 1.8).** `index:` puts an index on the attribute's values, as
  `@attribute/index` does, so `indexed()` and `lsearch INDEX` can find them:
  `true` for the default (text without case, whole
  values, every object), or the option words as a string or a list
  (`exact`, `numeric`, `split[:<delimiter>]`, `type:<type>`). An entry with
  `internal` in its flags cannot have one. Applying it builds the index in the
  background over the copies already on objects, and the review screen says
  how many ("Builds an index ... on N objects."); until it is done, `indexed()`
  answers `#-1 INDEX BUILDING`. An entry the game already has must already have
  the same index, or the plan is blocked and names the `@attribute/index` line
  that fixes it, since the package's queries rely on its order. The key needs
  `format: 1.8`; in an older manifest it is ignored with a warning, as it was
  before 1.8 gave it a meaning.

  ```yaml
  format: 1.8
  attributes:
    JOB`LEVEL:
      index: numeric type:thing
  ```
- **Watch (format 1.9).** `watch:` makes the attribute watched, as
  `@attribute/watch` does: whenever a copy of it on any object is set, cleared
  or wiped, the event handler runs its attributes matching the pattern, with
  the object, the attribute, the old and new values and the enactor as
  `%0`-`%4`. `true` is the default pattern, `` WATCH`<name> WATCH`<name>`* ``,
  so the package's handler is an attribute such as `` WATCH`HP`<package> `` on
  the event handler; or give the pattern, as a string of space-separated
  wildcards or a list. An entry the game already has must already have the
  same watch, or the plan is blocked and names the `@attribute/watch` line
  that fixes it. The key needs `format: 1.9`; in an older manifest it is
  ignored with a warning.

  ```yaml
  format: 1.9
  attributes:
    HP:
      watch: true
  ```
- **Upgrade.** The package's entries are merged field by field against what
  the previous version declared: the default flags, the limit-or-enum, the
  index and the watch. A
  field the new version changes takes the new value; the other keeps what the
  game has, so an administrator's `@attribute/access` survives.
- **Dropped entries and uninstall.** The entry is deleted from the table,
  with its index and its watch. Values already stored on objects stay as they are.
- **Rollback** restores objects and attributes only; attribute entries stay as
  they are.

## Engine version range (format 1.6)

Three optional keys say which SharpMUSH versions a package runs on. Set
`format: 1.6` to use the last two; an older server warns and ignores them.

```yaml
format: 1.6
package: who-where
version: 1.3.1
requires_server: ">=2.0"    # the lowest version: a server below it cannot install the package
verified_server: "2.4"      # the newest version you tested on
maximum_server: "2"         # the newest version it runs on: here every 2.x, not 3.0
```

- **`requires_server`** is the lowest version, written with `>=` or `>`. A
  server below it refuses the package: the review screen shows why and Apply
  stays off. An upper bound or an exact version here is an error; that is what
  `maximum_server` is for.
- **`verified_server`** is a version you have tested on. When the server is a
  newer *major* version, the review screen warns that nobody has checked the
  package on it. A newer minor or patch version does not warn, because those do
  not break packages.
- **`maximum_server`** is the newest version the package runs on, with one to
  three numbers. What you leave out matches anything: `2` covers every 2.x,
  `2.4` every 2.4.x, and `2.4.1` that version alone. On a newer server the review
  screen warns and asks the administrator to confirm before Apply. If they
  confirm, the package is marked "Past maximum" on the Packages page and the
  audit log records a `package.past-maximum` entry. Applying a version that fits
  the server again clears the mark.

Leave `maximum_server` out unless you know a SharpMUSH version breaks the
package. A maximum you set "to be safe" makes every engine upgrade warn about a
package that still works, and administrators learn to click through the
warning. The same goes for the upper bound of a dependency: write
`plus-help: ">=1.0"`, not `">=1.0 <2.0"`, until plus-help 2.0 exists and you
know it breaks you. The SharpMUSH.Docs guide "Versioning packages" says what
counts as a breaking change.

On a 2.9.0 server, a package with the range above installs without a warning.
On 3.1.0 it is past its maximum: the review screen warns, and Apply turns on
only once the administrator ticks "Install it anyway". On 1.9.0 it is refused.

## Category (format 1.10)

`category:` is the group a package is listed under where packages are offered
together. The setup wizard lists the bundled packages by it; within a category, a
package that needs another of the same category is listed under it (`jobs-app`
under `jobs`), and packages with none come last under Uncategorized. One name, up to 40
characters. Write the format quoted, `format: "1.10"`, so YAML tools that type
numbers do not read it as 1.1; below 1.10 `category:` is ignored with a warning.

## Function invocation limits (format 1.19)

`function_invocation_limit:` on an object the package creates gives the code that
object runs its own budget of function calls per command, in place of the game's
`function_invocation_limit` (100000 by default). It is what `@livewire/funceval`
and `/funcover` set by hand: a number from 1 to 1000000000, which applies whether
it is above or below the game's.

```yaml
format: "1.19"
objects:
  - ref: core
    type: thing
    name: PF2e Core
    function_invocation_limit: 200000
```

The count of calls is shared by the whole command. When code on one object calls
into another's (`u({{tables}}/...)`), give that object a limit too.

The review screen shows the limit as the object's `WIREFUNCEVAL` attribute,
`<limit> 1`, and an upgrade, a rollback and an administrator's change to it are
handled as for any other attribute. An attach (`target:`) object cannot declare
one, and a manifest cannot write `WIREFUNCEVAL` itself. Below 1.19 the key is
ignored with a warning.

## Subcategory and bridges (format 1.20)

`subcategory:` names a group within the category: the package library (Admin →
Packages → Browse) lists a category's packages under a heading for each
subcategory, so a repository of game systems keeps its Fate packages together.
`bridge: true` marks a package that joins two others, both listed in `depends:`;
the library lists it under the first of them the same repository holds and names
both. A bridge with fewer than two dependencies is refused; below 1.20 both keys
are ignored with a warning.

```yaml
format: "1.20"
package: sheet-fate-help
category: Game System
subcategory: Fate
bridge: true
depends:
  - package: sheet-fate
    version: ">=1.0"
  - package: plus-help
    version: ">=1.0"
```

## Preferences (format 1.21)

`preferences:` declares settings each player chooses for themselves, such as
keyboard shortcuts or how a sheet is shown. It maps a group name (lowercase
letters, digits and hyphens) to the group's `scope`, `label`, `description` and
`keys`. A group's id is `<package>.<group>`.

- `scope: account` keeps the values on the player's account (`#acct:<key>`), so
  every character and every computer shares them; `scope: character` keeps them
  on each character.
- Each key (lowercase letters, digits and underscores) has a `type`: `text`,
  `number`, `integer`, `boolean`, `choice` or `json`. A `default` is checked as
  a value written to the key is; `values` lists a choice's options, `min` and
  `max` bound a number, and `max_length` caps text or JSON (4096 unless given,
  at most 65536). `label` and `description` are what the portal shows.
- A `json` key may name the `version` of its value's shape (format 1.23; a
  whole number, 1 unless given). Each value is stored with it, as
  `{"version":<n>,"value":<the JSON>}`, so a package version that changes the
  shape raises the number and moves older values on as it reads them. A value
  stored without a version counts as version 1.

A value is stored as the attribute ``PREF`<PACKAGE>`<GROUP>`<KEY>`` on the account
or character, set NO_COMMAND. Softcode reads it as any attribute, with
``default(account(%#)/PREF`...`, <default>)`` for an account group; players
change it on the portal's Game preferences page, and a portal application uses
`GET`, `PUT` and `DELETE` on `api/preferences/<package>.<group>`. The portal
shows a stored value the declaration no longer allows as the default, so a new
version may change a key. Uninstalling the package leaves the values in place.
Any kind of package may declare preferences. Below 1.21 the block is ignored
with a warning.

```yaml
format: "1.23"
package: client-prefs
preferences:
  keyboard:
    scope: account
    label: Keyboard shortcuts
    keys:
      zoom_in:
        type: text
        default: Ctrl+=
        max_length: 20
      volume:
        type: integer
        default: 70
        min: 0
        max: 100
      theme:
        type: choice
        values: [dark, light]
        default: dark
      triggers:
        type: json
        version: 2                # format 1.23: the shape of the list
        default: '[]'
  sheet:
    scope: character
    keys:
      compact:
        type: boolean
        default: off
```

## Staff level (format 1.25)

`privilege:` gives an object the staff level it works at, named by its job, so
one manifest works whichever staff roles the game chose in setup:

| `privilege:` | SharpMUSH staff roles | RhostMUSH levels |
|---|---|---|
| `admin` | Wizard | Immortal |
| `staff` | Royalty | Wizard |
| `builder` | Builder | Architect |

`admin` is the level just below God, for an object that must control every
player. The installer gives the object that role, the review screen shows it in
the object's details, and switching the game's staff roles in setup moves every
installed object to its level's role under the new set (the server checks again
at each start). A WIZARD HTTP or event handler is at `admin` too and moves with
them, so a route on it can still `@force` the package's objects. Don't write a WIZARD or ROYALTY flag beside `privilege:`; the
manifest is refused. Every bundled package that needs a staff object uses
`privilege: admin`. Below 1.25 the key is ignored with a warning.

## Commands (format 1.24)

`commands:` lists the commands a softcode package adds. Each entry names the
command, the `object` (a ref under `objects:`) and the `attribute` on it that
runs when someone types the command; `nobreak: true` keeps an `@break` in that
code from stopping the action list that ran the command.

The installer adds each command as `@command/add` would and hooks it with
`@hook/override/inline/localize/clearregs` to its attribute, so what the player
typed is evaluated as that player, as a built-in command's argument is, and a
register the argument sets never reaches the code. The attribute holds a
`$`-command that matches what is typed. The server adds the commands again
every time it starts, an upgrade adds the new ones and removes the ones a
version no longer lists, a rollback puts back the revision's, and uninstalling
the package removes them. The package needs no `STARTUP`, and its object needs
no WIZARD flag, to have commands.

A command name has no spaces and none of `: ; " # \ & [ ] = /`. The review
screen lists every command. An apply is refused when one of its commands is a
built-in or plugin command, another name for one, or another installed
package's command. Below 1.24 the block is ignored with a warning.

```yaml
format: "1.24"
package: time
commands:
  - name: "+time"
    object: time
    attribute: CMD`TIME
  - name: "+timezone"
    object: time
    attribute: CMD`TIMEZONE
    nobreak: true
objects:
  - ref: time
    type: thing
    name: Time
    attributes:
      CMD`TIME: |-
        $+time*:@pemit %#=It is [time()].
      CMD`TIMEZONE: |-
        $+timezone *:@pemit %#=Your zone is %0.
```

## Slots and contributions (format 1.28)

A slot is a named place where other packages' code runs inside a package's
work: the `+scene` info card passing its text through each contribution in
turn, or a plugin's service wrapped by other plugins. The host declares the slot
in `slots:`; a package fills it in `contributes:`. A slot's full name is the
host's package id, a slash, and its name, such as `scene/card`. A slot's own
name may hold dots (`scene/pose.button`); only the slash separates the host.
The server's own slots start with `engine/`, so no package may be called
`engine`.

`slots:` lists the slots a package declares.

- **`name`** - lower-case letters, digits and hyphens, words joined by dots,
  such as `card` or `scene.pose`.
- **`kind`** - what happens when several packages contribute:
  `exclusive` (one owner), `list` (all shown, in order), `pipeline` (each gets
  the previous one's output, as `chain()` runs them), `listener` (all run, none
  sees another's result) or `feed` (one sender).
- **`since`** - the package version that first had the slot, no later than the
  package's own `version`. A contribution depends on at least this version.
- **`description`** - what a contribution receives and returns.
- **`limit`** - for a `list` slot only: how many show before the rest go into a
  More menu.

A softcode package's slot takes attributes. It names the `object` (a ref under
`objects:`) and the `attribute` the package manager writes the ordered
contributions into, as a list of `obj/attr` pairs. The object must not set that
attribute itself. A plugin's slot takes C# classes; it names the full name of
the `interface` a contribution implements, from the plugin's Abstractions
assembly. `accepts: attribute` or `accepts: type` may be written out, and must
match the package's kind.

`contributes:` lists what a package puts in slots, one entry per slot.

- **`slot`** - the slot's full name. A package may fill a slot of its own,
  which it must then declare.
- **`object`** and **`attribute`** - for a softcode package: the attribute on
  one of its objects that runs in the slot.
- **`type`** - for a plugin: the full name of the class, with `+` before a
  nested class.

A contribution does not say where it runs among a slot's other contributions:
that is the admin's choice. One rule is fixed: a contribution runs after every
other contribution to the slot from a package it needs, through `depends:` or
a dependency's dependencies. Within that, a new contribution goes last, and the
admin moves any of them with `@package/slot/order` or the arrows on the
portal's Slots tab.

Only softcode packages and plugins have slots or contributions. Below 1.28 both
blocks are ignored with a warning.

Filling another package's slot makes that package a dependency, as if
`depends:` named it at any version, so the review proposes installing it and
uninstalling it proposes removing the package that fills it. The review lists
each slot the package declares and fills, and an apply, batch or rollback is
refused when:

- a filled slot's host is not installed, or its version has no such slot;
- a slot takes the other form (a plugin's classes, or a softcode package's
  attributes);
- an `exclusive` or `feed` slot already has a contributor (uninstall that
  package first, even one this package names in `replaces:`);
- packages fill each other's slots, or a slot and `depends:` together make a
  loop;
- a host's new version, or the revision a rollback goes to, drops a slot
  another package fills, or changes its kind, its form or its interface.

The package manager keeps each attribute slot's contributions, in the order
they run, in the attribute the slot names: `<objid>/<attribute>` words,
space-separated, rewritten on every install, update, rollback and uninstall,
and cleared when nothing fills the slot. That list is also where the admin's
order lives: a rewrite keeps the contributions already in it in their places,
adds new ones at the end, and moves one earlier only to put it after a
contribution it needs. The package that declares the slot
runs them with `chain()` (a pipeline), or `map()` or `iter()` (a list or
listener):

```
&FUN`CARD logger=chain(v(SLOT`CARD),%0,%1)
```

Softcode is not always a package, so the bundled hosts also run what a game
sets on the host object by hand: each ``TRANSFORM`<point>`<name>`` that is not
already a contribution, in name order, after the packages'. The server knows
nothing of that pattern; it is the host's own softcode:

```
&FUN`TRANSFORMS logger=setunion(v(SLOT`%0),iter(lattr(%!/TRANSFORM`%0`*),%!/%i0),,keep)
&FUN`CARD logger=chain(u(%!/FUN`TRANSFORMS,CARD),%0,%1)
```

`@package/slots` lists the slots and who fills each; `@package/slot
<package>/<slot>` shows one, with its contributions in order and what each
needs. `@package/slot/order <package>/<slot>=<package> [<package> ...]` puts
the named packages first, in that order, and the rest after them as they were:

```
@package/slot/order scene/card=card-seal scene-availability
```

A package named before one it needs runs after it anyway, and the command
says so.

The engine declares slots of its own. Plugins fill these:

- `engine/command` (`ICommandInterceptor`, pipeline)
- `engine/connection` (`IConnectionHook`, listener)
- `engine/object` (`IObjectLifecycleHook`, listener)
- `engine/map-view` (`IMapViewSource`, list; plugin contract 4.2.0) adds views
  to the World map page.
- `engine/map-effect-kind` (`IMapEffectKindSource`, list; plugin contract 4.3.0) adds
  kinds of map effect that a script of the plugin draws.

A softcode package fills `engine/map-effect` (list) with an attribute that puts
effects on maps; see [Map effects](#map-effects-format-134). It fills
`engine/map-mark` (list) with an attribute that puts signs on rooms; see
[Signs on a map's rooms](#signs-on-a-maps-rooms). It fills `engine/time-of-day`
(exclusive) with an attribute that gives the game a time of day in place of the
real one; see [The time of day](#the-time-of-day).

```yaml
format: "1.28"
package: scene
version: 1.31.0
slots:
  - name: card
    kind: pipeline
    since: 1.31.0
    object: logger
    attribute: SLOT`CARD
    description: "The body of a scene's card (+scene <id>). %0 the body so far, %1 the scene; returns the body."
```

```yaml
format: "1.28"
package: casefiles-scene
contributes:
  - slot: scene/card
    object: scene_card
    attribute: TRANSFORM`CARD`CASEFILES
```

```yaml
format: "1.28"
package: scene-untitled
kind: plugin
contributes:
  - slot: scene/service
    type: SceneBehavior.UntitledSceneBehavior
```

## Map effects (format 1.34)

A World map with tile pictures can have effects over it: light, fog, rain, birds
(`help world tile effects`). A softcode or tile map package can bring kinds of
effect of its own in `map_effects:`, and a package may be nothing else.

```yaml
format: "1.34"
package: blossom
title: Cherry Blossom
version: 1.0.0
map_effects:
  - id: petals
    name: Cherry blossom
    lies: anywhere
    fields:
      - strength
      - wind
      - { id: flutter, name: Flutter, type: number, least: 0, most: 2, step: 0.1, default: 0.8 }
    parts:
      - draw: tint
        set: { colour: "#ffd8e6", strength: 18 }
      - draw: particles
        picture: { file: art/petal.png, frames: 6, speed: 5 }
        set: { count: 900, size: 4, fall: 0.9, sway: { from: flutter } }
```

A builder finds "Cherry blossom" among the kinds in a map's settings, with the
three fields as its controls. The map keeps it as
`{"kind":"blossom/petals","wind":40}`.

- **`id`** - lower-case letters, digits and hyphens. On a map it follows the
  package's name and a slash.
- **`name`** - what the map settings call it; the id when left out.
- **`lies`** - where it may be: `anywhere` (the default; the whole level, or the
  places a builder names), `places` (only places named), or `level` (always the
  whole level).
- **`fields`** - at most 16 settings a builder has. One that a part has too, such
  as `strength`, `colour` or `wind`, is its name alone and is as that part has
  it. Others give a `type` (`number`, `colour`, `choice`, `switch`, `terrain`,
  `sprite`, `picture`), a `default`, and `least`, `most` and `step` or `choices`.
- **`parts`** - one to eight things to draw. `draw` says which, `set` gives its
  settings: a value, or `{ from: <field> }` for one the builder chooses. A
  setting that is not in `set` takes the field of its own name when there is
  one. The effect's `strength` scales the `strength` of each part.

What a part can draw, and what `set` can hold:

| `draw` | What it is | Settings |
|---|---|---|
| `glow` | light on the ground around places | `colour`, `strength`, `reach`, `flicker` |
| `haze` | fog on the ground | `colour`, `strength`, `drift` |
| `tint` | a colour over the land | `colour`, `strength` |
| `night` | the tile set's `night` colours, or part of the way there; needs `lies: level` | `strength`, `warmth` |
| `particles` | many small things in the air | `shape` (`streak`, `grain`, `flake`, `spark`, `shaft`), `colour`, `strength`, `size`, `length`, `fall`, `height`, `sway`, `carry`, `wind`, `count`, `splash` |
| `plume` | smoke that rises from places | `colour`, `strength`, `size`, `rise`, `from`, `wind` |
| `flock` | one of the tile set's sky pictures | `sprite`, `count` |
| `flash` | lightning | `strength` |
| `backdrop` | what is behind the map | `top`, `bottom`, `picture` |
| `ground` | ground past the map's edge | `ground`, `reach` |

`size` and `length` are in sixteenths of a tile; `fall` and `height` in tiles.
A negative `fall` rises.

`particles` can be a picture of the package's own instead of a `shape`:
`picture:` is the path of a PNG, or a mapping with its `file`, its `frames` (one
below another, at most 16) and its `speed` in frames a second. A frame is at
most 128 by 128 pixels and a file 32 KB. A `backdrop` takes a picture too, PNG
or WebP, of at most 192 KB. All of a package's effect pictures are at most 384 KB.

The files are data and pictures only, never code for the browser. An effect that
needs a script of its own is a plugin's; see "An effect over the World map" in
`docs/guides/writing-a-plugin.md`.

### Effects a package puts on every map

An attribute in the slot `engine/map-effect` puts effects on maps by itself, such
as one weather for the whole game:

```yaml
format: "1.34"
package: map-weather
title: Map Weather
version: 1.0.0
objects:
  - ref: sky
    type: thing
    name: Map Weather
    attributes:
      DATA`WEATHER: |-
        rain
      EFFECT`WEATHER: |-
        if(gte(%0,0),json(object,kind,json(string,v(DATA`WEATHER)),strength,json(number,80)))
contributes:
  - slot: engine/map-effect
    object: sky
    attribute: EFFECT`WEATHER
```

It is evaluated for each player who looks at a map with tile pictures, as the
package's object. `%#` is that player, `%0` the level and `%1` the map. It gives
one effect as JSON, a JSON list of them, or nothing. Its effects lie under the
map's own. Anything else it gives is passed over.

A map leaves a package's effects out with an effect of its own that has the
package's name: ``&MAP`EFFECT`MAP-WEATHER <map>=none``. The map settings list
the package with a button that does this.

## Signs on a map's rooms

An attribute in the slot `engine/map-mark` puts signs on rooms in the portal's
maps. A sign says what a room offers. This package puts a sign for a travelling
fair on the room its ``DATA`ROOM`` names:

```yaml
format: "1.28"
package: travelling-fair
title: Travelling Fair
version: 1.0.0
objects:
  - ref: fair
    type: thing
    name: Travelling Fair
    attributes:
      DATA`ROOM: |-
        #120
      MARKS`FAIR: |-
        json(object,room,json(string,v(DATA`ROOM)),label,json(string,Travelling fair),icon,json(string,flag),tone,json(string,green))
contributes:
  - slot: engine/map-mark
    object: fair
    attribute: MARKS`FAIR
```

It is evaluated for each player who has a map open, every 10 seconds, as the
package's object. `%#` is that player and `%0` the map. It gives one sign as
JSON, a JSON list of them, or nothing. Give only what that player may know. The
server leaves out signs on rooms the player does not see on the map, and checks
nothing else.

- `room`: the room's dbref.
- `label`: the words, up to 80 characters.
- `icon`: a map icon's name, or a character or two. Optional.
- `tone`: a colour `tone()` takes. Optional.
- `link`: the portal page the sign opens, as a path such as `/scenes/4`. Optional.

A sign without a room and a label is left out. So are signs after a package's
first 500, and after the first four on one room. A room's own sign, from its
``MAP`MARK``, is shown as well.

## The time of day

`timeofday(<room>)` returns the time of day in a room as `HH:MM`, and the World
map takes its light from it. It is, in this order:

1. the room's own `ICTIME`, such as a scene's room set to the evening
2. what the package that fills the slot `engine/time-of-day` gives
3. the real time, in the server's time zone

A package that reads the time of day needs no dependency for it. A package with a
calendar or clock of its own fills the slot. One package can fill it at a time:

```yaml
format: "1.28"
package: long-days
title: Long Days
version: 1.0.0
objects:
  - ref: clock
    type: thing
    name: Long Days
    attributes:
      SLOT`TIME:
        value: |-
          timefmt($H:$M,div(%1,2),UTC)
        flags: [funsyntax]
contributes:
  - slot: engine/time-of-day
    object: clock
    attribute: SLOT`TIME
```

The attribute runs as its object. `%0` is the room and `%1` the moment, in
seconds. It gives a time from `00:00` to `23:59`. When it gives anything else,
`timeofday()` returns the real time. In this example a day takes two real days.

`ICTIME` is watched on every game: ``WATCH`ICTIME`<name>`` on the event handler
runs when a room gets another one.

## Stylesheets (format 1.28)

`styles:` lists CSS files in the package for what the package puts in the
portal: its applications, and the widgets those applications place. The portal
applies them inside that content only, and stops at another package's content
placed inside it, so a package's rules match nothing on the rest of the page
and nothing in another package's content. What is inherited still passes down:
a `color`, `font` or custom property such as `--accent` set on `:scope` reaches
another package's content placed inside, unless that package sets its own.

```yaml
format: "1.28"
package: lore
styles:
  - css/lore.css
```

```css
/* css/lore.css */
:scope { display: block; }
.entry.entry { padding: var(--space-4); border-radius: var(--radius); }
.entry .title { color: var(--accent); font-size: var(--text-lg); }
@media (max-width: 600px) { .entry.entry { padding: var(--space-2); } }
```

- Use the theme's tokens (`var(--accent)`, `var(--space-4)`, `var(--text-lg)`,
  ...) for colours, spacing and type, so the content follows whatever theme the
  game and the player choose.
- `:scope` is the package's own box around its content.
- The portal's components carry their own rules, written like
  `.entry[b-1x2y3z]`. To win over one, write the class twice (`.entry.entry`),
  as a theme's stylesheet does.
- Refused, because a browser would end the package's `@scope` early and apply
  the rest to the whole portal: braces, brackets or parentheses that do not
  balance, a comment or string that is not closed, a string that runs past the
  end of its line, and a `\` at the end of a line.
- Shown as warnings on the review, for the admin to decide: at-rules other
  than `@media`, `@supports`, `@container` and `@starting-style` (`@keyframes`,
  `@font-face` and `@property` name things for the whole page, `@layer`
  reorders the cascade); `!important`, which beats the portal's own rules and
  the theme; `url()`, `image()`, `image-set()` and the other functions that
  make each player's browser load something; `attr()`; `<`.
- At most 8 files and 32 KiB of CSS in all. A theme package lists no `styles:`;
  each of its themes has a `stylesheet`.
- A plugin's Blazor components do not get their `.razor.css` files in the
  portal. Ship the CSS under `styles:` instead.
- A UI package (`kind: ui`) runs its page in a frame
  of its own and does not get these files. Its page gets the theme's tokens as
  a `:root` rule at the top of its `<head>`, and again whenever the theme
  changes, so `var(--accent)` works there too.

### Global stylesheets

`global_styles:` lists CSS files that apply to the whole portal, outside the
package's own content: a site-wide banner, a font the game's pages share, a
change to the portal's own layout.

```yaml
format: "1.28"
package: harbour-look
global_styles:
  - css/site.css
```

```css
/* css/site.css */
@font-face { font-family: "Harbour"; src: local("Georgia"); }
.portal-header { border-bottom: 2px solid var(--accent); }
```

- The review warns of every global stylesheet, since it can restyle any page,
  other packages' content and the game's theme. The admin decides.
- The checks are those of `styles:`, except that an at-rule is no warning of
  its own here. Brackets, comments, strings and escapes must still close, so a
  broken sheet cannot spill into the next package's.
- Global sheets come before every package's scoped sheet, so a package's own
  rules win in its own content when the selectors are equal.
- A file is listed under `styles:` or `global_styles:`, not both. The 8-file and
  32 KiB limits count both lists together.

The portal reads all installed packages' stylesheets as one file,
`/api/package-styles.css`, and reads it again after a package is installed,
updated, rolled back or removed.

## Application packages (`kind: application`)

Most packages are **softcode** packages (`kind: softcode`, the default): they
create objects and manage attributes. An **application** package
(`kind: application`) is the portal counterpart — it registers a
[Dynamic Application](../../docs/design/dynamic-applications.md) (Area 21) and
owns **no objects of its own**. Instead it `depends:` on the softcode package
that provides its HTTP-handler routes (the schema/data/submit attributes).

```yaml
format: "1.31"
package: chargen-app
title: Character Application
kind: application                 # softcode (default) | application
version: 1.0.0
depends:
  - chargen: ">=1.0"              # the softcode package providing the routes

configure:
  access:                         # an application field can be admin-configured
    label: "Minimum role"
    type: string
    default: player

application:                      # required for kind: application; forbidden otherwise
  slug: chargen                   # URL key; the app renders at /apps/chargen (defaults to the package id)
  display_name: Character Application
  icon: assignment_ind            # optional Material icon name
  type: page                      # page | widget
  schema_url: http/chargen/schema # GET → Portal Schema Document
  data_url: http/chargen          # optional GET → data (view display / form prefill)
  submit_route: http/chargen      # optional POST base for actions
  minimum_role: "{{?access}}"     # guest|player|builder|royalty|wizard|god, or a {{?configure}} ref
  nav_placement: Play             # optional nav section (page apps): Play, World, Build, Manage, or a new name
  nav_url: http/chargen/nav       # optional GET → the app's own sidebar links (page apps in a section of their own)
  unread_url: http/chargen/unread # optional GET → the viewer's unread count (page apps, format 1.31)
  zones: [MainContent]            # optional layout zones (widget apps)
  scope: play                     # optional layout scope the widget belongs to (e.g. play)
  oob_package: chargen.status     # optional OOB package whose latest push is the widget's data
  permission: chargen.review      # optional permission scope the viewer must also hold
  order: 50                       # optional sort order
```

`permission` gates the application beyond `minimum_role`: the nav entry is
hidden and `/apps/{slug}` shows the no-access card unless the viewer holds that
scope (a built-in one or a custom permission from `@role`). It is portal-side
only, like `minimum_role`; the softcode routes still decide for themselves.

`nav_url` gives a page app in a section of its own (a `nav_placement` that is
not Play, World, Build or Manage) its own sidebar. The portal reads the route
for the viewer on every visit to the section and draws its links in place of
the app's single link:

```json
{ "groups": [
  { "label": "", "items": [
    { "label": "Needs attention", "path": "/apps/jobs", "icon": "inbox", "count": 3 },
    { "label": "Closed", "path": "/apps/jobs?filter=old", "icon": "inventory_2" } ] },
  { "label": "Buckets", "items": [ … ] } ] }
```

`path` must be a portal address (it starts with one `/`); `icon` is a Material
icon name and `count` is optional. A link is current when both its path and its
query match the address. No groups, or a route that fails, leaves the app's
single link.

`unread_url` (format 1.31) answers how many things are new for the viewer, as
`{ "count": 3 }`. The portal reads it for the signed-in character when the
character changes, when the player opens an application and once a minute,
and shows the number beside the app's nav entry. While Play is out of sight a
rise in the count also marks the browser tab, which the player switches per
application in Game preferences › Play. A failed read shows no number. Only
page applications have one; before 1.31 the key is ignored with a warning.

`scope` names the page a widget belongs to: the Play page lists the `play`
apps for its right-hand zone and its sidebar, a character's profile its
`profile` apps, a name card its `card` apps, and the scene schedule its
`schedule` apps, a card each under the list or the calendar. `oob_package` replaces
`data_url` for live data: the widget still loads its schema from
`schema_url`, but renders the latest payload the game pushed under that OOB
package (a `{ "fields": { … } }` data document) and re-renders on every new
push. A missing or malformed payload shows the widget's empty state.

The string fields (`display_name`, `icon`, `schema_url`, `data_url`,
`submit_route`, `minimum_role`, `nav_placement`, `nav_url`, `unread_url`, `scope`, `oob_package`,
`permission`, `zones`) accept the same
`{{?configure}}` / `{{$well_known}}` / `{{dependency/ref}}` refs as attribute
values, resolved at apply — so one published application package adapts its
role, placement, and endpoints to each game it is installed on. Applying the
package registers the application (the same record `/admin/applications`
creates by hand); uninstalling it removes the registration. A `kind:
application` manifest must **not** declare `objects:` — keep the softcode in a
separate package and depend on it.

## Theme packages (`kind: theme`, format 1.22)

A **theme** package ships portal themes: the same colours, style choices and
stylesheet a theme made under Admin → Themes has, plus the pictures that
stylesheet shows. Installing one adds its themes to the game's. Players can
choose them at once, staff can make one the default, and a new version of the
package replaces them. A theme package owns no objects and ships nothing else:
`objects:`, `wiki:`, `settings:`, `configure:`, `plugins:` and the role,
permission and attribute blocks are refused.

```yaml
format: "1.22"
package: theme-harbor-lights
title: Harbor Lights
version: 1.0.0
kind: theme
category: Themes
requires_server: ">=1.2"
themes:
  - id: harbor-night               # lower-case slug; never changes
    name: Harbor Night             # 1 to 40 characters, as the theme chooser shows it
    dark: true                     # true for a dark theme, false for a light one
    tokens:                        # as the theme editor saves them
      bg: "#0f1720"
      surface: "#16212c"
      # ...every colour token, then any style choices (font-display, corners, texture, ...)
    stylesheet: harbor-night.css   # optional CSS file in the package
    images:                        # optional pictures the stylesheet shows
      - images/harbor-night.webp
```

- `tokens` takes every colour token as a `#rrggbb` colour and any of the style
  choices, as the Themes editor saves them. A missing
  colour or a choice that does not exist is refused.
- `stylesheet` names a `.css` file in the package. It is checked as a
  staff-written stylesheet is (no `@import`, no `<`, nothing loaded from another
  site; see the portal themes guide), so it names its pictures by their path in
  the package: `url("images/harbor-night.webp")`. A `url()` naming a picture the
  theme does not list in `images` is refused.
- `images` lists PNG, JPEG, GIF, WebP, AVIF or SVG files, at most 20 a theme,
  4 MB each and 32 MB a package. A picture whose bytes are not what its name
  says, or an SVG holding script, is refused. Installing stores each picture with
  the game's media and points the stylesheet at it.

The review screen lists each theme with a swatch, what it carries, and whether
it is added, updated or removed. A theme is blocked when another theme (built
in, made by staff, or another package's) has its id or its name, and an upgrade
is blocked when it would drop the game's default theme or turn it from dark to
light. Uninstalling is refused while one of the package's themes is the default;
force-removing it puts the built-in default back. Characters who chose a theme
that goes see the game's default. Staff cannot edit or delete a packaged theme:
they duplicate it to make one of their own. A theme package cannot be rolled
back; install the version you want instead.

## Wiki packages (`kind: wiki`, format 1.26)

A **wiki** package is the game's own wiki, kept in a repository. Its pages
join the game's pages rather than a collection of their own: they are listed
under the game on the wiki home and in `/wiki/collections/game`, and the
categories it pins sit on the wiki home beside the ones staff pinned. Install,
upgrade, the three-way merge, revisions, rollback and uninstall work as they
do for any package with wiki pages.

```yaml
format: "1.26"
package: coastline-wiki
title: Coastline wiki
version: 1.0.0
kind: wiki
settings:                          # optional: the wiki home's heading
  wiki_home_title: Coastline
  wiki_home_tagline: The coast, its towns and the people who sail it.
  wiki_home_image: images/harbour.webp   # a picture listed under images:
wiki:
  - page: main:coastline
    title: Coastline
    file: wiki/coastline.md
  - page: main:council_minutes
    title: Council minutes
    file: wiki/council-minutes.md
    private:                       # see "Private pages" below
      members: [role:harbour-council/contributor]
  - page: category:setting
    title: Setting
    pin: true
    file: wiki/category/setting.md
  - page: category:towns
    title: Towns
    pin: true
    file: wiki/category/towns.md
pin_order: [setting, towns]        # optional: the order of this package's pins
images:                            # optional: see "Pictures" below
  - images/harbour.webp
  - images/greywater.jpg
```

- A wiki package needs at least one `wiki:` page. Besides the header keys it
  takes `depends`, `conflicts`, `wiki`, `wiki_properties`, `categories`,
  `permissions`, `roles`, `grants`, `settings` and `pin_order`. `objects:`,
  `application:`, `binaries:`, `themes:`, `commands:`, `attributes:`,
  `plugins:`, `configure:`, `preferences:`, `wiki_collection_name`, `wiki_collection` and
  `wiki_landing_page` are refused.
- **One per game.** A game has at most one wiki package. Planning a second
  one is blocked and names the installed one; uninstall that first to switch.
  A new version of the installed one upgrades as usual.
- **`page:` is the page's identity.** The title never decides the slug, so a
  page may be titled `Final Kingdom χ` and still be `main:final_kingdom`.
- **`pin_order`** lists category keys. When an install or upgrade pins
  categories, they go after the ones already pinned, in this order. Pins that
  were already there keep the order staff gave them. A key the package does
  not pin is a warning, as is a key listed twice.
- **`settings:`** sets game options as in any package. `wiki_home_title`
  (at most 80 characters) and `wiki_home_tagline` (at most 200) replace the
  portal's own heading and line on the wiki home, and `wiki_home_image` the
  picture behind them; uninstalling puts the game's values back.
- **Uninstall.** Pages nobody changed are deleted and pages staff changed
  stay as the game's. Pins the package set are removed. Members on a page
  that stays are kept.

The review screen says that the pages become the game's own wiki.

### Pictures (format 1.26)

A wiki package or a content pack can carry the pictures its pages show. It
lists them under `images:`, and a page names one by its path in the package:

```markdown
![The harbour at Greywater](images/greywater.jpg)
```

- `images` lists PNG, JPEG, GIF, WebP, AVIF or SVG files, at most 100 a
  package, 4 MB each and 32 MB in all. A picture whose bytes are not what its
  name says, or an SVG holding script, is refused. Only a package with
  `wiki:` pages may list them.
- A page names a picture as an image or link target (`![..](path)`,
  `[..](./path)`), a reference definition (`[map]: path`) or an
  `<img src="path">`. A setting names one by a value that is only its path,
  such as `wiki_home_image: images/harbour.webp`. A category page's first
  picture is its cover on the wiki home.
- Installing stores each picture with the game's media, private and owned by
  the Package Manager, and points the pages and settings at where the game
  serves it. A page that shows a path the package does not list is a warning.
- **Upgrade.** A picture with the same name and bytes keeps its address, so a
  page that shows it does not change. A changed picture is stored again.
  A picture the new version no longer shows is deleted, unless a page staff
  changed or a game option still shows it.
- **Uninstall** deletes the package's pictures that no page or option shows.
- A package whose pages show its pictures cannot be rolled back; install the
  version you want instead.

The review screen lists each picture, its size, and whether it is added,
updated, unchanged or removed.

### Private pages (format 1.26)

Any package page, in a wiki package or a content pack, can be private: read
only by its members and by staff with `wiki.admin`.

```yaml
private:
  lead: "{{$package_manager}}"     # optional; this is the default
  members:
    - role:harbour-council/contributor
    - "{{coast-archive/archivist}}/reader"   # an object of a package under depends:
  listed: true                     # optional, format 1.27; false by default
```

- **`lead`** is the page's lead: a ref the package can name. It defaults to
  the Package Manager.
- **`members`** are `<principal>/<level>`, quoted when they start with `{{`.
  The principal is a ref (in a wiki package, which owns no objects, a
  well-known ref or one of a dependency's objects), or
  `role:<slug>` for everyone holding a role; the level is `reader`,
  `contributor` or `lead`. A role must be declared under `roles:` or exist in
  the game; the plan checks, and a missing role blocks it. A principal listed
  twice is an error.
- A manifest below 1.26 warns and ignores `private:`.
- **Upgrade.** Members merge as a set. A member staff added stays, and so
  does a level staff changed. A member the new version drops is removed,
  unless staff changed that member's level. The page always keeps a lead.
- **`listed`** (format 1.27) shows the page's title to everyone who can read
  the wiki: in categories, page lists and title search, marked locked. Only
  its members read it. A manifest below 1.27 warns and ignores `listed:`.
  On upgrade the flag merges like any other field: a value staff changed
  with `@wiki/listed` stays as staff left it, and the review screen shows
  "listed" or "unlisted" when the new version changes it.
- A reader who is not a member and opens the page from a link sees that it
  is restricted to its members, with no text. Search, categories and page
  lists leave it out, unless the page is listed.

## Repos, discovery, and releases

A git repo holds one or more packages. A repo root may carry an `index.yaml`
for fast discovery; without one, the repo is scanned for `package.yaml` files.
Index entries may carry `package`/`version`/`description` so browsers can
render without parsing every manifest (duplicate ids in an index are errors):

```yaml
name: SharpMUSH Packages
description: Official softcode packages.
packages:
  - path: who-where/
    package: who-where
    version: 1.2.0
    description: +who and +where commands
```

### The bundled catalogue

A handful of these packages are also embedded in the server assembly and appear
in the portal under the reserved remote name **`bundled`** — no clone, no
network, no configured remote. Two different decisions live there:

- **Shipped**: the package is in the image and can be installed from the
  catalogue at any time.
- **Installed at first boot**: a new game gets it without being asked.
  `http-handler`, `profile-handler`, `room-contents`, `comm-feed`,
  `plus-help`, `plus-config`, `scene`, `scene-help`, `scene-config` and
  `scene-here` are; `wiki-reader` ships
  available and unenabled, because it puts a `+wiki` object in the master room.
- **Offered at setup**: the setup wizard lists it ticked, and it is installed
  when the administrator finishes the wizard.
- **A bridge**, such as `jobs-help` or `jobs-config`, is not a
  choice of its own: it is installed as soon as every package it joins is,
  whether by boot, the setup wizard or the packages page, unless the
  administrator removed it. A package under the same id from a remote or a
  fork does not get one, since it may not have the objects the bridge names.

Every folder here with a `package.yaml` is in the catalogue. Its `bundle.yaml`
says when a game gets it, with a comment that says why:

```yaml
# +who and +where are names a running game may already use, so it is not installed by itself.
install: setup
```

| `install:` | When a game gets the package |
| --- | --- |
| `first-boot` | Every new game has it. |
| `setup` | The setup wizard offers it ticked. |
| `with-dependencies` | It is installed wherever everything it depends on is. |
| `by-hand` | An administrator chooses it. |

Without a `bundle.yaml`, a package whose manifest says `bridge: true` is
`with-dependencies`, and any other is `by-hand`. Changing a `bundle.yaml` needs no
new version.

The server's list, `SharpMUSH.Server/Services/BundledPackages.List.cs`, is written
from these files. After adding or removing a package, or changing its `bundle.yaml`,
what it depends on or the handler it attaches to, run this (CI fails when the list is
out of date):

```bash
python3 .github/scripts/bundled_packages.py write
```

A catalogue package without a `README.md` gets one written from its manifest. A catalogue package may only depend on another
catalogue package — otherwise its offline install would need the network after
all. Anything installed from the catalogue records `bundled:sharpmush` as its
source repo and is upgraded in place when a later build ships a newer version.

**A fix between two releases.** To give games on the last release a newer version of a bundled package, add its
name and version to [`newer-versions.yaml`](newer-versions.yaml) once the package's change is on `main`. The
"Newer bundled packages" workflow puts every listed version into that release's code, runs the release's integration
tests, and attaches the packages to the release as `bundled-packages.zip`. A game's "Check for updates" then offers
them (`BundledPackageUpdates`). List a version only when it works on that release: one that calls a function or a
plugin the release lacks waits for the next release. The version listed is taken from history, so the package may
move on afterwards. After a release, `server:` names the new version and the list is emptied.

**Releases are git tags** named `<package-dir>/v<version>` — e.g.
`who-where/v1.2.0` (the Go-modules monorepo convention). The version list in
the browser is the tag list; installing a version checks out its tag; HEAD is
the development channel. Release tags are immutable: never move or delete one
— republish a fix as a new version. The installer records the commit it
applied and warns loudly if a tag it installed from no longer points there.

### The package's README

Put a `README.md` beside `package.yaml` (`README.MD`, `readme.md` and
`Readme.md` are found too). The portal shows it in **Browse** before an install
and on the **Packages** page after one, from the Installed row and, for a plugin,
the Plugins row. The installed copy is read from the same commit, upload or
catalogue entry as the manifest and kept with the revision, so it always matches
the installed version: an upgrade replaces it, a rollback restores its
revision's, and an upload carries it at the top of the `.zip`.

It is rendered like a wiki page (raw HTML removed). Links and images whose URL
is not absolute — `../profile-handler/`, `docs/setup.md`, `shot.png` — point
into the package folder, which the game does not serve, so they show as their
text; `https://` and `mailto:` links, `#` anchors and `[[Namespace:slug]]` wiki
links stay. A README over 256 KB or not UTF-8 is left out, and the package
installs without it.

## Ownership and upgrade model

Installed objects are owned by the dedicated **Package Manager wizard**
(`#3`, configurable via the `package_manager` database option). The system
database tracks which package created which object and which package manages
which attribute — including the full as-installed baseline value of every
managed attribute, which powers three-way upgrades (base vs. your live edits
vs. the new version) with a real base pane. Every apply is recorded as a
revision (resolved manifest, your configure answers, and the pre-apply values
of everything it changed), so an install or upgrade can be rolled back, and
upgrades never re-ask configure questions you've already answered.

## Authoring tips

- Write MUSHcode substitutions bare: `%0`, `%q<name>` — brackets are for
  function calls only.
- Prefer `firstof()` over nested `if()` chains for priority fallbacks.
- Name attributes as trees, ``<kind>`<section>`<Name>``: ``CMD`BBPOST``,
  ``FUN`DISPLAY`LIST``, ``DATA`CONFIG`<NAME>``.
- Keep function objects `no_command` and put `$command` patterns on a separate
  global object — see `who-where/` for the shape.
- Never hardcode a dbref. Use `{{?configure}}` for game-specific objects and
  `{{$well_known}}` for universal ones.
- Quote ref-only fields (`parent: "{{x}}"`) — a bare leading `{` is YAML flow
  syntax.
