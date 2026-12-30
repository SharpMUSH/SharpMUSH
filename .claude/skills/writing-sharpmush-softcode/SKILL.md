---
name: writing-sharpmush-softcode
description: Use when writing, reviewing, or debugging SharpMUSH softcode — $-commands, +commands, MUSH functions, attribute code, event handlers, HTTP endpoints, or softcode packages for a SharpMUSH game. Covers SharpMUSH's own idioms — pre-seeded #8/#9 handlers, routed HTTP, pipeline functions, backtick attribute trees, role and permission checks, layout functions, forms and charts for screens, package slots — and how to look the rest up in its helpfiles.
---

# Writing SharpMUSH Softcode

SharpMUSH is a functional MUSH server with its own idioms: handlers come pre-populated, HTTP is routed, and pipeline functions cover what used to take contortions.

**Work from the docs.** Category index (`help function types`, or the top of `sharpfunc.md`) → `help <topic>` → write. `@list/functions` lists every function on the game; `@function` the game's own globals. Helpfiles: `SharpMUSH.Documentation/Helpfiles/SharpMUSH/*.md`, also published as `SharpMUSH.Guide` on Context7. Open the index whenever the question is "who or what is in X" — one function usually answers it, and reaching for `iter`/`filter` first is how you miss it.

## Read the part you need

This page holds what every piece of softcode needs. Before you write one of these, read its file:

| Writing | Read |
|---|---|
| A `$`-command, a guard chain, an `@input` prompt, or a command that never fires | [commands.md](references/commands.md) |
| Anything a player sees: boxes, sheets, tables, notices, command links | [screens.md](references/screens.md) |
| Pictures, forms, charts, moments, named regions | [web.md](references/web.md) |
| Stored records, staff settings, protected data on players | [data.md](references/data.md) |
| "May this person do that", approval, account data | [roles.md](references/roles.md) |
| Events on `#9`, HTTP routes on `#8`, startup, the command palette | [platform.md](references/platform.md) |
| A `package.yaml`, slots, or code that works with another package | [packages.md](references/packages.md) |
| A radio, text messages, a log people read back | [feeds.md](references/feeds.md) |
| Brackets, conditions, named arguments or registers that behave oddly | [language.md](references/language.md) |

**Before you call it done, check the code against [mistakes.md](references/mistakes.md).**

## Language rules

- **Brackets only where a call follows something.** A call that starts an attribute body, a function argument or a command argument evaluates bare: `` if(%0,u(FUN`A)) ``, `think setq(total,0)`. A call after text, a substitution or another call needs them: `Total: [add(%0,%1)]`, `` %q<label>[u(FUN`A)] ``, `ibreak()[add(%0,1)]`.
- **Literal `[ ] ( )` are `%[` `%]` `%(` `%)`.** A bare `(` in an argument ends the call early. A literal `;` in a command list is `%;`.
- **Text with a comma goes in `{ }`**: `notice(JOBS,{Give its number, as in +job 12.},warn)`, not `%,` or `\,`. The braces don't print. A call inside them needs brackets, one at the start too: `{[name(%#)], hello}`. `%,` is for an argument already inside another braced one: [language.md](references/language.md).
- **No `t()` in a condition.** `if()`, `cand()`, `not()`, `@assert` and the rest already test for truth: `if(match(yes no,%0),…)`. False is empty, `0` and anything starting `#-` (with `tiny_booleans` on, anything that does not start with a nonzero integer).
- **`cand()`/`cor()`, not `and()`/`or()`.** They stop at the argument that settles it.
- **`&` stores, `@set` evaluates.** `&ATTR obj=<code>` typed at a client keeps the code as written; `@set obj=ATTR:<v>` evaluates it first, and `@set obj/ATTR=<flag>` sets a flag on the attribute. Run from inside an attribute, `&` evaluates too: brace what must survive.
- **Clear with no `=`**: `&ATTR obj`.
- **Typed input is one command.** `;` splits commands only inside attributes and command arguments.
- **Pass values by name.** ``uargs(me/FUN`ROW,name,%<name>,count,3)`` and ``@include/args me/INC`STEP=who,%q<who>`` are read as `%<name>` and `%<who>`. Events, feeds and routes name theirs too.
- **A q-register lasts the whole queue entry**, through every `@include` and `u()`. Fence a callee that sets its own with `ulocal()`, `localize()` or `@include/localize`. Never use `args`, `ls`, `rs`, `lsac`, `equals` or `switches` as names: every command sets them.
- **Names are backtick trees**: `` CMD`SETRANK ``, `` FUN`GET`MEMBERS ``, `` DATA`<id>`NAME ``. No `:` in a name, so an objid is never a key; no `/`.

Substitutions: `%0`–`%9` args · `%#` enactor dbref · `%:` enactor objid · `%!` executor · `%L` enactor's location · `%q<name>` register · `%<name>` named argument · `%i0` current iteration element · `%b` space · `%r` newline.

## Core tools

| Need | Use |
|---|---|
| Read stored data (SAFE — no evaluation) | `get(obj/attr)`, `v(attr)` |
| Evaluate a code attribute | `u(obj/attr, args…)`; `ulocal()` when the callee touches q-registers |
| Set data | `&ATTR obj=value` / `attrib_set()` — effects belong in commands, not side-effect functions |
| Resolve a player from input | `locate(%#, %0, PFym)`, `pmatch(%0)` |
| Store a reference long-term | **objid** (`objid(obj)`) — dbrefs get recycled, names change |

**Never re-evaluate stored player text.** Player input arrives already evaluated once; substitution does not re-scan, so storing and re-emitting it is safe. `u()` on an attribute a player wrote runs whatever is hidden in it with your object's permissions. Read player-authored values with `get()`/`v()`. Don't "sanitize" with `s()` (re-evaluates) or `secure()` (blanks `()[]{}$%,^;`). Corollary: text that must survive a round-trip through evaluation goes through `decompose()`.

## Lookups — reach for these before `iter`/`filter`

| Need | Use |
|---|---|
| Connected players, as a mortal sees them | `mwho()` — correct on a privileged global. `lwho(<viewer>)` renders from `<viewer>`'s view but needs See_All |
| Players in a location | `lvplayers()` — connected, non-dark. `lplayers()` includes disconnected |
| Contents, things, exits | `lcon()`, `lthings()`, `lexits()`; `lv*` forms drop dark objects |
| Where someone is | `loc()` — honours `UNFINDABLE` |
| A map of the rooms around someone, or of a position | `mapdraw(%#)`: the map where the player is, as they see it, at their `width()` and `height()`. `mapdraw(%#,<map>/<x> <y>)` draws a position. Rooms already have their type's tone, their name on hover and a link where the player may go. An attribute can draw each room (`%0` room, `%1` character) and each exit. It goes into `card()`, `areas()` and `flex()` as it is. `mapinfo()`, with the same first five arguments, gives the map, `rooms`, `types` and more, or `json` |
| A picture of a World map | `image(mapimage(%#), The land around you)`: the land around the player, drawn with the map's tile set. `mapimage()` returns an address, so give it to `image()` or `figure()`. `mapimage(%#, <map>/<x> <y>, 640, 400)` draws a position at a size in pixels. An attribute as the sixth argument can change what each place is drawn as. Call it each time; do not store the address. |
| Places on a world map | `worldcell()` for one, `worldrow()` for a row, `worlddraw()` with fields for a square: one read each, so never `iter()` over `worldcell()`. `json` among the fields gives JSON. `worldrows()` returns the terrain of a rectangle in the form that `@world/paint/rows` takes, or with `height`, `tile`, `ground` or `decor` last, that detail in the form that `@world/paint/<detail>/rows` takes. Use the two to copy or restore land in one command instead of one `@world/paint` per place. On a graph map, `@world/move` moves places with their names and ways |
| Objects matching a condition | `lsearch(all, <class>, <restriction>, …)` — attribute-lock `elock` is free, eval classes evaluate per object |

**Privilege is part of the signature.** `lvplayers()`/`lcon()` need presence or control; `lwho(<viewer>)` needs See_All; `loc()` needs examine rights or `@whereis`. These return **empty rather than erroring**, so the code works when staff test it and shows players nothing.

## Pipeline functions

| Function | Shape | Use for |
|---|---|---|
| `chain(<attrs>, <base>[, args…])` | each attr's result → next attr's `%0`; side-args as `%1…`; `ibreak()` short-circuits | multi-step transformation |
| `jiter(<attrs>, <input>[, <osep>])` | every attr gets the SAME `%0`; results joined | record fields from one object |
| `every`/`some(<pred>, <list>[, <delim>[, <reg>]])` | 1/0; register captures the failures / non-matches | validation naming offenders |
| `filterq(<reg>, <pred>, <list>[, …])` | filter() + rejects into the register | A/B split in one pass |
| `json_group_by(<keyattr>, <list>)` | key computed per element; JSON object of arrays, **keys in first-seen order** | bucketing |
| `json_map(<attr>, <json>[, <osep>[, args…]])` | `%0` type, `%1` value (a string as its text, an array or object as its JSON), `%2` key or index, args from `%3` | consuming a grouped object |
| `map`/`fold`/`filter`/`filterbool`/`iter` | classic | transform / reduce / select |

`` @assert every(FUN`IS`NUM, %0, , bad)=@pemit %#=Not numbers: %q<bad> `` beats filter+setr gymnastics.

## The shape of a command

Guard with `@assert`, one specific error for each check, real work last:

```sharp
@permission/define guild.rank=Staff/Set guild ranks
@role/allow <rank-manager role>=guild.rank
&CMD`SETRANK obj=$+setrank *=*: @assert permission(%#,guild.rank)=@pemit %#=Permission denied.; @assert isdbref(setr(who, locate(%#, %0, PFym)))=@pemit %#=No such player: %0; @assert member(recruit member officer, lcstr(%1))=@pemit %#=Rank must be one of those.; @include me/INC`SETRANK=%q<who>,lcstr(%1)
```

- `@assert <bool>=<action>` stops the list unless true; `@break` is the inverse. Neither is an if-then: for a conditional effect, compute the value with `if()`.
- Check `%#`, never `me`: a global object is a wizard and passes everything.
- A target the player names is a way to write on someone else. Resolve it with `locate()` and check permission before touching it.
- Tell the player what happened with `notice(<SOURCE>,<text>,ok|warn|error)`, and draw screens with `box()`, `fields()` and `datatable()`, with no width given.

## Where things live

- One fact per leaf, never several packed in a delimited value. Data about a character goes on the character, under a root flagged `wizard no_command` with `@attribute/access`.
- A setting staff may change is a `` DATA`CONFIG`<NAME> `` attribute, not a number in the code.
- `#8` answers HTTP and `#9` hears events. Both exist and are configured: add an attribute, nothing more.
