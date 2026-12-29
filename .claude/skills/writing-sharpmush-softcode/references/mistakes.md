# Common mistakes

Check finished code against this table.

## Mistake and fix

| Mistake | Fix |
|---|---|
| Player text packed into a `\|`- or `^`-delimited list | Mark the delimiter (`%*<\|>`) and put typed text through `unmark()`; a plain `\|` in the text splits the item, and so does a `%*<\|>` the player typed |
| A command behind a `cmdlink()` that trusts whoever clicked | The click is the reader typing it; check `%#` in the command |
| `@create Event Handler` + `@config/set event_handler=…` | `#9` exists and is configured — just `` &EVENT`NAME #9=… `` |
| `$GET /path:` for HTTP, `@pemit %#=` as body, telnet-port URL | `` GET`PATH `` on `#8`; `think` = body; URL under `/http/` |
| `CMD.NAME`, `GUILD.56` dot-namespaces | Backtick trees: `` CMD`NAME ``, `` DATA`<guild>`NAME `` |
| `name\|date\|dues` packed values | One leaf per datum |
| Nested `@switch` validation ladder | `@assert` chain, one error per guard |
| `@assert` used as if-then | It stops the list; compute the value with `if()` instead |
| Storing a dbref or player name as a reference | If you must store one at all, store the **objid** |
| Using an objid as an attribute-tree key | `:` is illegal in attribute names — key by something else, keep objids in values |
| `@assert %#` to detect system events | `%#` is `#1` there; gate on event args |
| `ibreak()add(…)` trailing function unevaluated | `ibreak()[add(…)]` |
| `[…]` round a whole attribute body, argument or command argument (`think [setq(…)]`, `if(%0,[u(…)])`) | Drop them: a call that starts the code evaluates on its own. Brackets are for a call after text, a substitution or another call |
| `[[]x[]]` to print `[x]`; a bare `(` inside `rule()`/`align()` | `%[x%]`; `%(` `%)`. An empty `[]` evaluates to nothing, and a bare paren closes the call |
| `%,` or `\,` for each comma in a message | Put the whole argument in braces: `notice(JOBS,{Give its number, as in +job 12.},warn)`. A call at its start then needs brackets, and an argument inside another braced one keeps `%,`: see [language.md](language.md) |
| `and(…)`/`or(…)` as the default boolean | `cand()`/`cor()` stop at the first deciding argument; `and()`/`or()` evaluate everything |
| `if(t(<x>),…)`, `@assert t(<x>)`, `not(t(<x>))` | Drop the `t()`: every condition already tests truthiness the same way. Keep it only where the value is compared or counted (`switch(1,t(…),…)`, `add(t(…),…)`); use `filterbool()` over `filter()` with `t()` |
| `##`/`#@` in a nested `iter()`/`@dolist`, meant for the inner loop | They name the outermost loop they are written in, as in PennMUSH (the innermost one with `innermost_tokens` on, as in TinyMUX). Use `%i0`/`inum(0)` for the inner loop and `%i1` for the one around it. The value is inserted as text and never run as code. In `lsearch` eval classes `##` is the object being tested |
| `%$0`/`stext(0)` inside an `if()` or `ifelse()`, meant for the switch around it | The branch of an `if()` counts as a switch on its evaluated condition, so `%$0` is the condition and `slev()` counts it. Use `%$1`/`stext(1)`, or `%$L` for the outermost. PennMUSH has no switch in `if()`: see `help compatibility parser` |
| `#$` meant as text inside `case()`, `caseall()`, `if()` or `ifelse()` | Unlike PennMUSH, it is replaced there: by the subject in a `case()`, by the condition in an `if()`. A `switch()` around or inside them still takes it first. Write `\#$` for the text |
| `$`-command correct but never fires | Room or Master Room, not `HALTED`/`No_command`, passes `@lock/use` + `@lock/command` |
| `@set obj=no_command` to protect a data attribute | Object flag — kills every `$`-command. Attribute flag needs the slash |
| `@set obj=ATTR:<code>` to store code | `@set` evaluates first; `&ATTR obj=<code>` stores verbatim from a client |
| `@teleport obj=#2` before setting its attributes | Name matching reaches only your location and inventory — publish last |
| `json_query(<grouped>, get, %2)` inside `json_map` | `json_map` already handed you the value as `%1` |
| `ansi()` around an `align()` column's content | Put it in the column spec: `28X(hc)` |
| `align()` rows with `sub(width(%#),N)` column maths | `box()` round a `datatable()`/`datacolumns()`; no width given |
| `[ansi(h,rjust(%0:,14))] %1` label gutters | `fields(, <label>, <value>, …)` |
| `width(%#)` passed to a layout function | Leave it empty; each reader gets their own width |
| `{{"delim":"\n"}}` inline | `{{"delim":"%r"}}` |
| Carrying JSON through a render and querying per row | Flatten to a record list once, then `first()`/`rest()` |
| Parallel trees keyed the same (`` TITLE`<k> `` + `` MOD`<k> ``) | One tree — containment makes the invariant structural |
| Game data on a player left unflagged | They control themselves and can set it; flag the root |
| `@wipe` on a protected tree from a wizard object | God-only for wizard-changeable attributes — clear the leaves |
| A wizard global that takes a target without checking who asks | Target `%#`, or check `permission(%#, …)` first; the object authorizes nothing on its own |
| `orflags(%#,Wr)`, `hasrole(%#,wizard)` or a `&STAFF` dbref list as the gate | `permission(%#, <perm>)`; define a custom one for the job |
| `permission(me, …)` on a wizard global | Check `%#`; `me` is the global, not the player |
| A Deny role to take a permission from one player | Any other role's Allow wins; `@permission/deny <player>=<perm>` |
| Role priority as an "outranks" check | Priority only orders role management; control is ownership, zones, locks |
| Making a player-owned tool wizard "so it can work" | Control rule 8 — an object controls its owner already |
| Evaluating stored player text to interpret `%r` | Store literal; formatting comes from the player's own `@desc`. `decompose()` to round-trip |
| Flagging the event handler wizard "so it can act" | Seeded `#9` already is; only custom handlers need it |
| `flags: [WIZARD]` on a package object | `privilege: admin` (or `staff`, `builder`) with `format: "1.25"` or later and `requires_server: ">=1.1.2"` |
| A positional `%0`–`%9` in an event, feed tie-in or route | Its name, such as `%<how>` in `` player`create ``, `%<speaker>` in a feed formatter, `%<body>` in a route |
| `%q<viewer>`, `%q<hdr.host>` in an `/http` route | `%<viewer>`, `%<hdr.host>`: named arguments, not registers |
| ``think setq(who,…); @include me/INC`STEP`` | ``@include/args me/INC`STEP=who,…``, read as `%<who>` |
| ``u(me/FN`ROW,%0,%1,%2,%3,%4)`` | ``uargs(me/FN`ROW,name,…,rank,…)`` |
| `setq(ls,…)`, `setq(args,…)` as your own registers | Every command sets `%q<args>`, `%q<ls>` and `%q<lsac>` for its own run, and `%q<rs>`, `%q<equals>`, `%q<switches>`, `%q<lsa1>`… when it has them, so a command between your `setq()` and its use overwrites yours. Pick other names; see [language.md](language.md) |
| A `;` in message text inside a command list (`@pemit %#=Use 30m; or 2h`) | A bare `;` ends the command and runs the rest as another (`Huh?`); inside `[…]` it makes the whole list do nothing, silently. Write `%;` |
| Member lists and history in attributes for a radio or text system | A feed kind: `help @feed` |
| `@input` session that only ends on its timeout, or one attribute branching on every line | A pattern and attribute per key (`` q,INPUT`READER`QUIT,*,INPUT`READER`KEY ``); the first pair is the required exit, and its attribute also runs at the timeout (`r(reason,args)`) |
| `setunion(<a>,<b>, ,\|)` (any set function) with the separator fourth, as in TinyMUX | The fourth argument is a sort type, as in PennMUSH, so `\|` is read as one. Leave the sort type empty and give the separator fifth: `setunion(<a>,<b>, ,,\|)`. TinyMUX's order, separator then sort type, works when both are given: `setunion(<a>,<b>, ,\|,a)` |
| `%m` or `%=<name>` in PennMUSH code, meant as `m` or as `%=` followed by text | `%m` is the running command and `%=<name>` the executor's attribute (or `%=<0>` an argument), as in TinyMUX. `%=` on its own is still the attribute being evaluated. Write `m`, or `[%=]<name>` |
