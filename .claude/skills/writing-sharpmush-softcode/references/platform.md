# Platform

The seeded objects, events, HTTP routes, what survives a restart, and the command palette.

**Contents:** Pre-populated world (already created and configured) · Persistence · Command palette and contexts

## Pre-populated world (already created and configured)

`#0` Room Zero, `#1` God, `#2` Master Room, `#3`–`#6` Ancestors (attribute-only fallback parents; no $-commands; `ORPHAN` opts out), `#7` Package Manager, **`#8` HTTP Handler**, **`#9` Event Handler**. Both handlers are already wizard-flagged and already pointed at by `http_handler`/`event_handler`. Adding your attribute to `#8`/`#9` is the whole setup.

### Events — add an attribute to #9

```sharp
&PLAYER`CONNECT #9=@cemit Admin=name(%0) connected (connection %1).
```

- Names are `` <type>`<event> `` (dump, db, log, object, player, socket, http, signal, sql). Args are per-event — `help event <type>`. `` player`connect `` = (objid, count, descriptor); `` player`create `` = (objid, name, how, descriptor, email).
- The handler runs with **its own** permissions; a custom handler object needs its own wizard flag.
- `%#` is the causer; for system events it is `#1` (God), **never `#-1`**. Distinguish system from player by the event's args, not by `%#`.

### HTTP — add a sub-handler attribute to #8

Verb routers (`&GET`, `&POST`, …) are pre-installed. URLs live under `/http/` on the game's **web server** (the host/port serving the portal — deployment-specific, never the telnet port). `/http/guildroster` maps to `` GET`GUILDROSTER `` (slashes→backticks), 404 if absent. Don't edit the routers; add routes:

```sharp
&GET`GUILDROSTER #8=@respond/type application/json; think json_array(iter(lattr(#300/DATA`*`NAME), json(string, get(#300/%i0))))
```

- `%0` = raw request body, also `%<body>`; `%<path>` the path and query; query params pre-decoded as `%q<form.name>`; headers as named arguments, `%<hdr.host>` etc. (`Authorization`, `Proxy-Authorization` and `Cookie` are withheld); the signed-in caller's objid as `%<viewer>` (empty when anonymous). They reach an `@include`d step, not a `u()` function or queued work: pass a helper the viewer as an argument.
- Everything `think`/`@pemit`-ed during the run **is** the response body; queued work never reaches the client — write inline.
- `@respond <code> <text>`, `@respond/type`, `@respond/header <name>=<value>`.
- Build JSON with `json()`, `json_array()`, `json_group_by()`, `json_merge()` — never hand-concatenate brackets.
- **One object for each item of a list**: ``json_array(iter(%q<ids>,json_fill(v(DATA`TEMPLATE`ROW),/name,name(%i0)),,%r),%r)``. An empty list gives `[]`, and an item that evaluates to nothing is left out.
- **Read several members at once** with `json_get(%0,/title,title,/tags/0,tag)`, then use `%q<title>` and `%q<tag>`. A missing member is empty.
- **Join objects** with `json_merge(<object>,<object>)`; the later value wins. It also takes an array of objects, for member names that come from a list.
- **Fixed JSON lives in an attribute of its own**, such as ``DATA`TEMPLATE`FORM``. Read it with `v()` or `get()`, which never evaluate it, and fill in what changes with ``json_fill(v(DATA`TEMPLATE`FORM),/title,%0)``. A `?` after a pointer, as in `/hint?`, leaves the member out when its value is empty. `json_fill()` cannot add a member, and it drops colour and other markup from the values. Only a short options object, such as `{"cols":2}`, is written where it is used, as `lit({"cols":2})`.
- `lit({...})` returns its text exactly. Braces do not: they only stop function names, so `[` `]`, `%` and `\` inside still evaluate (`{{"a":[1,2]}}` gives `{"a":1,2}`). Use nested `json(object,…)` only when the member names or the number of members are computed.
- `` http` `` events on `#9` *observe* traffic; sub-handlers on `#8` *answer* it.

## Persistence

| Setup | Survives reboot? |
|---|---|
| Attribute flags, `@attribute/access`, `@flag/add`, `@power/add` | Yes |
| `@function` globals, `@hook` | **No — re-register from `@startup`**, added to what `#1`'s `@startup` already runs (`@startup #1=` replaces it): ``@dolist lattr(#100/GLOBAL_FUNS`*)=@function [last(%i0,`)]=#100/%i0`` (the branch scopes what is exported; `last()` names the function, so `` GLOBAL_FUNS`ROSTER `` becomes `roster()`) |
| `@config/set` | Yes |

## Command palette and contexts

The portal's palette (Ctrl+K) offers a command when its object holds a `` PALETTE`<NAME> `` attribute: a JSON object, at least `label` and `line`. The value is data; only `lock` is evaluated. A `<word>` in `line` is a slot the player fills, or a context value of that name fills. Entries are one level deep: `` PALETTE`KEY_NEXT ``, never `` PALETTE`KEY`NEXT ``. `help palette keys` lists every key.

What comes first is the player's context stack. A typed `$`-command pushes its package (or its object) on its own; push anything else with `@context/push <player>=<name>[,<values>[,<lifetime>[,<info>]]]` and take it off with `@context/drop`. Values are a JSON object built with `json()`, never `{…}` (the parser removes braces), and text needs `json(string,…)`: `` @context/push %#=combat,[json(object,target,json(string,%0))],10m,You are fighting %0. ``. An entry with `"when":["combat"]` rises while `combat` is on the stack; add `"urgent":true` for "do this now". `context(<player>[,<count>[,<osep>[,<obj>/<attr>]]])` returns the same list to softcode.

Context names are shared by every package, so an add-on can raise its commands on a name it does not push. Reuse these before inventing one:

| Name | Values | Means |
|---|---|---|
| `scene_here` | `scene` | A scene is running in the player's room (scene-here) |
| `scene_focus` | `scene` | The player joined or created a scene and has not left it (scene) |
| `combat` | your own | The player is in a fight |
| `my_turn` | your own | The player must act now; push with a short lifetime and `urgent` entries |
| `<package id>` | none | The engine's push when the player types one of that package's commands |

Push and drop from the commands and events that change the state (`` OBJECT`MOVE`<PKG> `` on `#9` for "where the player is"), not from a timer.
