# Data

Where facts live, settings staff can change, who may write, and shaping data in one pass.

**Contents:** One datum per leaf · Settings: `` DATA`CONFIG `` and `+config` · Flags and ownership · Composing: transform once, then consume

## One datum per leaf

Never pack fields into one delimited value. One branch per record, one leaf per fact:

```sharp
&DATA obj=Guild records, one branch per guild.
@set obj/DATA=no_command
&DATA`1`NAME obj=Ivory Syndicate
&DATA`1`DUES obj=150
&FUN`GET`MEMBERS obj=lsearch(all, type, player, elock, DATA`GUILD:%0)
```

**Association lives on the member**, not as a list on the record: each player carries `` DATA`GUILD ``, and the search finds them. A destroyed player leaves the search on its own — cleanup for free, no stale entry. Avoid maintaining lists of dbrefs where a search over data on the objects will do. The cost is deletion: removing a record means sweeping members with a queued `@dolist`.

**Key once.** Grouping by kind at the root is namespacing — that is what `` CMD` ``/`` FUN` ``/`` DATA` `` are. What goes wrong is keying two *different* roots by the same value: `` TITLE`<key> `` beside `` MOD`<key> `` leaves the relationship with no node of its own and lets the halves drift. Give it a node: `` GROUP`<key> `` with `` GROUP`<key>`TITLE `` and `` GROUP`<key>`MOD `` beneath, so everything about one membership is in one place and one `lattr` finds it. **The tree does not cascade a delete**: clearing `` GROUP`<key> `` leaves `` GROUP`<key>`MOD `` sitting there. Only `@wipe` removes a subtree, and it refuses wizard-changeable attributes for anyone but God — which is exactly what flagging the root `wizard` makes them. So clear every leaf explicitly when a relationship ends, and keep the membership check where the role grants authority; containment makes the cleanup findable, not automatic.

**Enumerating.** Setting a leaf creates the branches above it, so `` lattr(obj/DATA`*) `` lists `` DATA`1 `` once `` DATA`1`NAME `` is set, with an empty value. Use `**` for every depth, or match a leaf (`` DATA`*`NAME ``) to list only the records that have one.

## Settings: `` DATA`CONFIG `` and `+config`

A setting staff may change (a duration, a column count, a default view) is a `` DATA`CONFIG`<NAME> `` attribute on the object whose code reads it, holding the value, with leaves saying what it accepts: `TYPE` (`text integer number boolean duration choice list pattern object timezone table`), `DEFAULT`, `DESCRIPTION`, `LABEL` (display name), `EXAMPLE`, `MIN`/`MAX`, `CHOICES`, `PATTERN`, `DELIMITER` (a list's separator when not a space), `OBJECTTYPE`, `CHECK`, `PERMISSION`. Register the object with the bundled `plus-config` package (a package attaches `` SYSTEM`<system> `` to `{{plus-config/registry}}`; hand-made code uses `+config/register <system>=<object>`), and `+config <system>/<name>=<value>` checks and writes it; `config.admin` changes it unless `PERMISSION` names another.

- **Read it where it lives**: `` v(DATA`CONFIG`HOURS) ``, or `` get(<obj>/DATA`CONFIG`HOURS) `` from another object. No dependency on `+config` to read.
- **Stored form is the usable form**: durations in seconds, booleans `1`/`0`, objects as objids, lists joined by their `DELIMITER`. Write the value and `DEFAULT` that way in the manifest. Give each setting a `LABEL` and `DESCRIPTION`, and the system a `` DATA`CONFIG`LABEL ``.
- **A list of objects gets `@attribute/objids`** (package manifest: `objids: true`, format 1.35). The server stores each dbref as an objid and removes a destroyed object from every list, so code that reads the list never checks whether its objects still exist.
- **No settings object, no staff-only `+mything/set`, no `@config` option** for a package's own knob.
- **Records staff curate are a `table`**: named entries with the same fields (the statuses on offer, each with means, tag, lasts, logoff). The entries stay where the code reads them, on the `STORE` object under `PATH` (`` <PATH>`<ENTRY> `` holds the `ENTRY` field, other fields are leaves beneath); each field is declared under `` DATA`CONFIG`<table>`FIELD`<field> `` with the same leaves as a setting. `+config <system>/<table>/<entry>/<field>=<value>` changes one field, `+config/add` and `/remove` change entries, and `ACONFIG` hears `%<action>` `add`/`remove` to tidy up. The store needs the system object's owner and `NO_COMMAND`. No `+mything/options` command for them.
- Details: `+help config writing` on a game with the package.

## Flags and ownership

Data kept on a player is data the player can rewrite — they control themselves — so flag the root: `@attribute/access <ROOT>=wizard no_command` (persists, wizard-only to set). That flags new copies only; `/access/retroactive` also flags those already set, and makes whoever runs it their owner. Propagation is not uniform:

- `no_inherit`, `no_command`, `mortal_dark` propagate — flag the branch, every leaf inherits.
- `wizard` propagates for **writes only** and gates no reads at any level. One `wizard` root blocks mortal writes to every leaf beneath, including leaves added later, while leaving the data readable — usually exactly right for a roster.
- `no_clone` and `veiled` do not propagate. Granting flags like `visual` do not propagate either, and must be set on branch *and* leaf.
- `@wipe` refuses wizard-changeable attributes for anyone but God, so a wizard object cannot drop a protected tree in one call — clear the known leaves.

## Composing: transform once, then consume

Shape the data in one pass and let each stage consume the last, rather than re-asking the game for what you already hold.

- **Use everything a stage hands you.** `json_map()` gives value in `%1` and key in `%2`; taking `%2` and fetching the value back with `json_query(…, get, %2)` re-walks the structure per key for data already in hand.
- **Flatten once the structure has done its job.** A delimited record list — `` <key>:<v1> <v2>|<key>:… `` — is read directly by `first(%0,:)`, `rest(%0,:)`, `iter`, `words`, `filterq`, where JSON costs a call per access. Pick separators the data cannot contain: dbrefs are safe with `:` and `|`, **objids are not**.
- **Another syntax's escaping is not softcode's.** Markdown writes a literal pipe as `\|`, but `iter(<list>,|)` still splits at it — the splitter knows nothing about the escape, so "the source cannot contain a bare delimiter" is not a safety argument. When a payload can contain your delimiter, carry it as JSON and let `json_query()`/`json_map()` unescape.
- **Order the input, not the output** — `json_group_by()` preserves first-seen order.
- **Split with `filterq()`**: matches returned, rest into a register, one pass for both halves.
- **Pass computed values down.** A section that knows it is the IC section hands the row its label and colour instead of re-deriving per row.
- **One attribute can be both test and data**: `` &FUN`ONLINE obj=mwho() `` guards with `` @assert u(me/FUN`ONLINE) ``, supplies the list, counts with `words()`.
- `sortby()` calls its ufun O(n log n) times; a built-in `sort()` type (`namei`, `conn`, `idle`, `loc`, `attr:<name>`) sorts in hardcode. And add no ordering that was not asked for.
