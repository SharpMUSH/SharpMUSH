# Commands

How a `$`-command is built, why one never fires, who owns it, and how it reads what a player types.

**Contents:** The break-early shape · Reachability — a correct command that never fires · Classify code attributes by role · Staff-level versus player-level systems · Free-text input: `@input` · Long-running work

## The break-early shape

Guard with `@assert`/`@break`, one specific error per check, real work last:

```sharp
@permission/define guild.rank=Staff/Set guild ranks
@role/allow <rank-manager role>=guild.rank
&CMD`SETRANK obj=$+setrank *=*: @assert permission(%#,guild.rank)=@pemit %#=Permission denied.; @assert isdbref(setr(who, locate(%#, %0, PFym)))=@pemit %#=No such player: %0; @assert member(recruit member officer, lcstr(%1))=@pemit %#=Rank must be one of those.; @include me/INC`SETRANK=%q<who>,lcstr(%1)
```

- `@assert <bool>=<action>` stops the list unless true; `@break` is the inverse.
- Factor steps into `` INC`<NAME> `` and pull them in with `@include` — runs inline, its `@break` stops the caller; `/nobreak`, `/localize`, `/clearregs` fence that off.
- **Run another object's code as that object: `@trigger/inline/nobreak/args`, not `@include`.** An `@include`d attribute runs as the caller, so `%!`, `v()` and a package's `{{ref}}`s read the caller and a package API breaks when another object includes it. `@trigger/inline` runs it as its holder and, without `/localize`, hands back the registers it sets (`%q<result>`); `/nobreak` keeps its `@assert` from stopping the caller.
- `` @include/chain me/INC`A me/INC`B=%0 `` — same args to every link, shared registers, first failure short-circuits. Use plain sequential `@include` when links need *different* args.
- **Parameterize a guard by register name** so one include serves twice in a command: `` &INC`IS`VALIDSLOT obj=@assert regmatch(setr(%1,ucstr(trim(%0))),…)=… `` called as `` …=%0,slot `` then `` …=[rest(%0,=)],new ``.
- **Stage registers with `think`, not `@assert`.** `think <text>` is `@pemit/silent me=<text>`, so on a global object it reaches the object and not the player — the command for running `setq()` before the real work. `@assert [setq(…)]=@@` has nothing to assert and stops the list silently if it ever fails.
- **`setq()` takes multiple pairs** — `setq(a,1,b,2)` — but evaluates *every* argument before setting *any* register, so a value that reads an earlier register needs its own `setq()`. Two `think`s, not one.
- **Document in the code, not the file.** A manifest's or script's `#` comments do not survive install; `examine obj/ATTR` shows only the attribute. `@@ <text>;` heads a command list, `@@(<text>)` heads a function expression, and both evaluate to nothing. Two traps: a `;` inside an `@@` comment splits the command list and runs the tail as a command, and a comment heading a function expression is its leading call, so the call after it needs brackets: `@@(<text>)[add(…)]`. (`@@()` does not evaluate its argument; `null()` does, and exists to swallow output.)
- **Flag each code attribute `cmdsyntax` or `funsyntax`** so `examine` and `@grep/PRINT` lay it out as the dialect it is — `cmdsyntax` for command lists, `funsyntax` for function expressions, `cmdsyntax` winning when both are set. Display only: they never change how an attribute runs. They do **not** propagate down a tree, so they go on every leaf; the `Inheritable` flag they carry is parent-*object* inheritance, a different axis.
- **Match switches loosely, validate inside.** `$+desc/save *` then split on `=` beats `$+desc/save *=*`, which fails to match and gives a bare `Huh?`. Two patterns where one line matches both will both fire.
- Regex commands need the attribute flagged `Regex`; read named captures with `r(<name>, args)`.

## Reachability — a correct command that never fires

- **Location.** Only objects in the enactor's room are checked, plus everything in the **Master Room** (`#2`; `master_room=<dbref>`). Exits are never checked.
- **Scope follows `nearby()`** — same location, *or one inside the other*. An object in a player's inventory is inside them, so its commands match for the carrier alone; an object on the floor matches for everyone in the room. Carried tools therefore need no authorization tier, but they answer whoever carries them: `give` hands a tool on with its owner unchanged, so a tool whose commands change its owner's data checks `%#` against `owner(me)` or takes a `@lock/command`.
- **Object flags.** Not `HALTED` (`@halt`/`@restart`), not set `No_command` — the *object* flag, one `/` from the attribute flag: `@set obj/DATA=no_command` scopes a branch, `@set obj=no_command` kills every `$`-command on the object.
- **Locks.** Enactor must not be `GAGGED` and must pass `@lock/use` and `@lock/command`. `$`-commands on yourself need `@lock/use me==me`.
- **Build where you are, publish last.** Name matching reaches only your location and inventory, so `` &FUN`X <object>=… `` stops resolving once the object is in `#2`. Set everything, `@teleport` last — that also gives you a private window to test.
- **Failure message.** A lock failure with no other match gives a bare `Huh?`; set `` COMMAND_LOCK`FAILURE `` (with `OFAILURE`/`AFAILURE`).

## Classify code attributes by role

`` INC`IS`<X> `` assertions · `` INC`CAN`<X> `` authorization · `` INC`DISPLAY`<X> `` output · `` INC`DO`<X> `` shared effects · `` FUN`IS`<X> `` predicates · `` FUN`GET`<X> `` lookups · `` FUN`DISPLAY`<X> `` formatting. A guarded command then reads as a sentence:

```sharp
&CMD`KICK obj=$+group/kick *=*: @include/chain me/INC`IS`GROUP me/INC`CAN`MODERATE me/INC`IS`PLAYER me/INC`IS`MEMBER=%0,%1; @include me/INC`DO`CLEARMEMBER=%q<who>,%q<key>; @include me/INC`DISPLAY`SUCCESS=Removed [name(%q<who>)] from %q<gname>.
```

- **Route every player-facing message through `` INC`DISPLAY`* ``** — guards report failures down the same path as successes, so prefix, colour and tone live in one attribute.
- **Set the class branches** to a one-line description, so `examine` shows the taxonomy. A branch that a leaf write created is there already, with an empty value.
- Restrictive flags propagate, so a class locks as a unit: `` @set obj/INC`DO=no_command ``.
- **`@include` reads the object's own attributes freely.** The helpfile's "visible to the enactor" governs including *another* object's attribute; no `visual` needed for your own.

## Staff-level versus player-level systems

The same feature needs a different shape depending on who owns it.

| | Wizard global | Player-owned |
|---|---|---|
| Lives in | `#2`, wizard-flagged | the owner's inventory |
| Storage | on each player | on the object itself |
| Protecting the tree | `@attribute/access <ROOT>=…` — **wizard-only**, one line, covers players who don't exist yet | `@set obj/<ROOT>=no_command` on its own branch; restrictive flags propagate |
| Authorization | required in softcode: `permission(%#, …)`, see [roles.md](roles.md) | none while its owner carries it; a tool that can be given away checks `%#` against `owner(me)` or takes a `@lock/command` |
| Reach | anyone | whoever carries it, normally the owner |

- **A wizard object writing to players targets `%#`, unless it has checked that `%#` may act on someone else** — the object authorizes nothing on its own, so a target taken without a `permission(%#, …)` check is a way to rewrite someone else's data.
- Player-owned tools work because of **control rule 8**: an object and its owner share an owner, so the object controls the player and can set their `@describe` with no wizard bit. (Rule 8 needs the player not set `TRUST`.)
- Attributes are owned by whoever set them, and **only players can own attributes** (`@atrchown`). A wizard global writing to a player leaves the attribute owned by the global's owner — harmless while unlocked, decisive once `@atrlock` is involved.

## Free-text input: `@input`

`@input/start[/wild|/regex] <prompt>=<exit pattern>,<exit attr>[,<pattern>,<attr>...][,<seconds>]` captures every line the player sends and runs the attribute of the first pattern it matches. Nothing typed runs as a command, which is the point: plain text with no risk of setting off other commands. The first pair is the exit and is required: its line ends the session, then its attribute runs; save the work there. Later pairs keep the session open; `*` takes any other line. A line nothing matches runs nothing and the player is told the exit. Patterns are exact (trimmed, any case) unless `/wild` or `/regex`, which capture into `%0`-`%9` like `$`-commands; exact and `*` pass the line in `%0`. `r(reason,args)` is `exit`, `input` or `timeout` (a named argument, gone after the run). Attributes are `attr` on the executor or `obj/attr`. Pick an exit nobody types as text (`.done`, not `done`) and name it in every prompt. At expiry the exit attribute runs with `timeout`; **never let the timeout be the way out**, it fires a fixed time after the start whether or not the player is still typing. The player's own `@input/cancel` escape runs nothing, so it saves nothing.

```sharp
&CMD`NOTE Notepad=$+note:@assert strmatch(%#,owner(me))=@pemit %#=This is not your notepad.; &DATA`DRAFT me; @input/start Type your note. Send .done on a line by itself to save it.=.done,INPUT`NOTE`DONE,*,INPUT`NOTE`LINE,1800
&INPUT`NOTE`LINE Notepad=&DATA`DRAFT me=v(DATA`DRAFT)[if(hasattr(me,DATA`DRAFT),%r)]%0; @input/prompt Next line, or .done to save:
&INPUT`NOTE`DONE Notepad=&DATA`NOTE me=v(DATA`DRAFT); @pemit %#=if(strmatch(r(reason,args),timeout),{Time ran out, so your note was saved as it was.},Note saved.)
```

This notepad is one player's. On an object several players share, keep each draft on the player or in a leaf of its own, or two of them write into one text.

`%0` is data: storing or substituting it never evaluates brackets or runs `;`. To evaluate typed text on purpose, evaluate it as the player, once, in the exit attribute: `` objevals(%#,v(DATA`DRAFT)) ``. `objeval()` would only substitute the attribute and give the text back. Never `s()` typed text, and only do this from an object that controls its players (wizard-owned), since `objevals()` otherwise falls back to the object's own privileges. `` &DATA`DRAFT me `` with no `=` clears the draft; `` &DATA`DRAFT me= `` leaves an empty attribute.

## Long-running work

Prefer queued `@dolist` (with `/notify` + semaphore `@wait`) over `/inline` for anything long — yielding keeps the game responsive. `/inline` suits small fast loops; an `@break` inside stops it.
