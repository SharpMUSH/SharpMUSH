# Language details

Brackets, truth tests, evaluation, named arguments, registers and attribute names, in full.

**Contents:** Brackets: only where a call follows something · `t()` inside a condition: never · Text with a comma: braces · Evaluation · Substitutions · Registers and their scope · Attribute names

## Brackets: only where a call follows something

A call evaluates without `[]` wherever it starts a piece of code. Brackets are needed only for a call that comes after something else in the same piece. Each pair is an extra evaluation step, about 0.5 to 1 microsecond on the profile harness, and inside a loop body it is paid per element: `iter(lnum(20),[add(%i0,1)])` runs 10-20% slower than `iter(lnum(20),add(%i0,1))`. Write them where they change the result and nowhere else.

**Where a piece of code starts** (no brackets needed):

- An attribute body that `u()`, a lock or an event evaluates: `` &FUN`NEXT obj=add(%0,1) ``.
- Each argument a function evaluates: `add(mul(2,3),1)`, `` if(%0,u(FUN`A),u(FUN`B)) ``, `iter(%0,name(%i0))`. `lit()`, `@@()` and the other functions that take an argument as text evaluate nothing in it, brackets or not: `lit(add(1,2))` gives `add(1,2)`.
- Each command argument: after the command word (`think setq(total,0)`), after `=` (`` @pemit %#=u(FUN`DISPLAY) ``, `@assert cand(…)=…`, `` @dolist lattr(me/DATA`*)=… ``), and after each `,` of a command that splits on commas (`` @include me/INC`SETRANK=%q<who>,lcstr(%1) ``).

Spaces after the command word, `=`, `(` and `,` are skipped. Anything else first (text, a `%`-substitution, `%b`, a space at the start of an attribute body, a `(`) makes the call plain text.

Text after a leading call is still evaluated, so only a *later* call needs brackets: `name(%#) says hello`, `setq(total,0)%q<total>`, `` v(DATA`DRAFT)[if(…,%r)]%0 ``.

**Where brackets are needed:**

| A call after | Write |
|---|---|
| literal text | `think Total: [add(%0,%1)]` |
| a substitution | `%q<label>[add(%0,1)]`, `%r[rule()]` |
| another call | `ibreak()[add(%0,1)]`, `a()[b()]` |
| text inside an argument | `iter(%0,%i0: [name(%i0)])` |
| an opening brace inside an argument | `` if(%0,{[u(FUN`A)]}) ``: braces stop calls being recognised, brackets inside them start it again |

The argument case breaks more than the one call: the unevaluated call's own `,` and `)` split and close the outer call. `cat(a,b add(1,2))` gives `a b add(1 2)`, and `iter(1 2,%i0: add(%i0,1))` gives `: add(  2: add( 2)`. That is with `paren_groups` off, the default; with it on, a bare `(` opens a group of text that keeps its `,` and `)` (`help compatibility config`).

**Never needed:** round a whole attribute body (`[add(%0,1)]`), a nested call (`add([mul(2,3)],1)`), a whole argument (`` if(%0,[u(FUN`A)]) ``), a whole command argument (`think [setq(…)]`, `@pemit %#=[u(…)]`, `@assert [cand(…)]=`), a substitution (`[%0]`), or another pair (`[[add(1,2)]]`). Each gives the same result as without, except in an argument the function does not evaluate, where they stay as text: `lit([add(1,2)])` gives `[add(1,2)]`.

**Brackets are not what makes code evaluate.** Run from inside an attribute, `&OUT obj=add(1,2)` stores `3`, brackets or not; brace the value (`&OUT obj={add(1,2)}`) to store it as written. Typed at a client, `&` stores its value as written either way.

**Traps:**

- A function's name with `(` straight after it, at the start, is a call even when you meant text: `@pemit %#=Last(minute) changes are fine` prints `minute changes are fine`. Write `\Last(minute)`, or put other text first. `add (1,2)`, with a space, is text.
- A second call straight after a call is text: `add(1,2)mul(2,3)` gives `3mul(2,3)`. Write `add(1,2)[mul(2,3)]`.
- An unknown name is text outside brackets (`Smile(s) all round` prints as typed) and an error inside them (`[smile(s)]` gives `#-1 FUNCTION (SMILE) NOT FOUND`).
- `@@(<note>)` heads code bare; `[@@(<note>)]` is the same comment, but turns the call after it into a call after text.
- **A literal `[ ] ( )` needs `%[` `%]` `%(` `%)`.** An unescaped `(` inside a function argument closes the call early — `` [rule(Home ([wiki(%0,namespace)]))] `` prints `Home (main` and leaks the `)` after the rule. `\[` also escapes, but only where the backslash survives to evaluation: it does in a value the package manager or `@set` wrote, and inside a `[...]` region, but a client-typed `&ATTR obj=A\[B\]C` stores `A[B]C` and the bracket is then read as an evaluation bracket. `%[` survives every path — prefer it.
- **`[[]x[]]` is not an escape for `[x]`.** An empty `[]` evaluates to nothing, as in PennMUSH, so `A[[]x[]]B` gives `AxB`. Escape them.

These are PennMUSH's rules too: its parser looks for a function only at the start of an expression and inside brackets, and reports an unknown one only inside brackets. `BracketEvaluationGuideTests` in SharpMUSH checks these rules.

## `t()` inside a condition: never

Every condition turns its value into true or false with the same test `t()` uses, so `t()` inside one tests a value twice and gives the same answer, for the cost of one more call. That holds with `tiny_booleans` on as well, since both read the option. The conditions:

- Functions: `if()`, `ifelse()`, `cond()`, `condall()`, `ncond()`, `ncondall()`, `not()`, `and()`, `or()`, `xor()`, `nand()`, `nor()`, `cand()`, `cor()`, `ncand()`, `ncor()`, and the predicate of `filterbool()`, `every()` and `some()`.
- Commands: `@break`, `@assert`, `@if`/`@ifelse`.

Write the test bare:

| Not | But |
|---|---|
| `if(t(match(yes no,%0)),…)` | `if(match(yes no,%0),…)` |
| `@assert t(member(%q<list>,%0))=…` | `@assert member(%q<list>,%0)=…` |
| `not(t(get(%0/HIDDEN)))` | `not(get(%0/HIDDEN))` |
| `cand(t(pos(=,%1)),…)` | `cand(pos(=,%1),…)` |
| `if(t(%0),1,0)` | `t(%0)` |

A position, count or lookup is a condition already. `match()`, `member()` and `words()` give `0` when there is nothing, and `pos()` and `num()` give `#-1`, which is false like every value starting `#-`.

**Where `t()` changes the result,** the value is used as text, not tested:

- `filter()` keeps only elements whose result is exactly `1`: with `&ITSELF me=%0`, `filter(me/ITSELF,1 2 abc 0)` gives `1`. Use `filterbool()` rather than wrapping the predicate.
- `switch()`, `case()`, `@switch` and `@select` compare text: `switch(1,match(a b c,c),yes,no)` gives `no`, because `match()` gave `3`. Use `cond()` for a ladder of tests.
- Arithmetic: `add(t(abc),t(0),t(5))` counts two true values (one with `tiny_booleans` on, where text is false), and without `t()` `add()` refuses `abc` with `#-1 ARGUMENTS MUST BE NUMBERS`.
- A flag that is stored or printed and must read `1` or `0`.

`strlen()` is a different test, not a longer spelling: `0` is false, but `strlen(0)` is `1`. Use it only where the empty string must be the only false value.

PennMUSH works the same way: its `t()`, `if()`, `@break` and `@assert` all call `parse_boolean()`, and its `filter()` keeps only `1`. `TruthinessGuideTests` in SharpMUSH checks these rules.

## Text with a comma: braces

A comma ends an argument, so an argument with a comma in its text goes in `{ }`. The braces don't print:

```sharp
@pemit %#=notice(CHALLENGE,{A roll is an ability or a number, such as Archery, 3x Archery or 3x Archery/+2.},warn)
```

This works for any argument of a function, and for the arguments of a command that splits on commas: `` @include me/INC`SAY={The two names differ, so nothing was deleted.},warn ``. A separator can go in braces too: `iter(%0,name(%i0),%b,{,%b})`.

Inside the braces:

- Substitutions and `[…]` work as before: `{%q<who> is here, with [words(%0)] others}`.
- **A call needs brackets even at the start.** `if(1,name(%#)%, hello)` becomes `if(1,{[name(%#)], hello})`. Without the brackets, the braces print the call as text.
- `%[` and `%]` stay escaped. `;`, `(` and `)` can be written plainly.
- A second pair of braces prints: `strcat({a {b}, c})` gives `a {b}, c`.

**Where a comma needs neither.** Outside any call, a comma is text: `` &FUN`HINT obj=Pick a board, or post here. ``, `@pemit %#=Hello, [name(%#)].`

**Where to write `%,`:**

- **In an argument that is inside another braced argument.** Most functions print the inner braces: `strcat({a, [ucstr({b, c})]})` gives `a, {B, C}`. Write `strcat({a, [ucstr(b%, c)]})`. Only `if()`, `ifelse()`, `cond()` and `localize()` take off braces of their own there: `strcat({a, [if(1,{b, c})]})` gives `a, b, c`. The same goes for a call inside a braced command argument, such as `think {x [ucstr({a, b})]}`. The braces round a list of commands, as in `@if %0={…}`, don't count.
- **In an argument with braces of its own that must not print.**

`lit()` prints its argument as written, braces and `%,` included, and needs neither: `lit(a, b)` gives `a, b`.

`BracketEvaluationGuideTests` in SharpMUSH checks these rules.

## Evaluation

- **Player-typed input is single-command mode**: a typed `;` is literal. Command lists exist only inside stored attributes and command arguments. Brace `{}` a segment whose own `;` must not split the list.
- **`&` vs `@set` on the value.** `@set obj=ATTR:<v>` always evaluates `<v>` (`@set obj/ATTR=<flag>` is another command: it sets attribute flags). `&ATTR obj=<v>` stores verbatim when typed at a client — which is why `&` stores code — but evaluates when run from inside an attribute. Brace `{}` what must survive.
- **Executor identity depends on how you were called.** A hardcode-invoked template — a `` RENDERMARKUP`<ELEMENT> `` for `rendermarkdowncustom()` — is evaluated with the **caller** as executor, so `me`/`%!` is not the object holding it and `` me/FUN`X `` silently resolves against the wrong object. Address its helpers by explicit dbref. A global `@function` is the opposite: it runs as its backing object. Check which you have before writing `me/`.
- **Clearing: omit the `=`.** `&ATTR obj` always clears. `&ATTR obj=` clears only when `empty_attrs` is off; otherwise it stores empty. Cleanup written with `=` works on one game and silently leaves data on another.
- **Truthiness.** With `tiny_booleans` off, the default, empty, `0` and anything starting `#-` are false and everything else is true, including `{}`, so an empty JSON object is *true*: test the list you built it from. With it on, only a value that starts with a nonzero integer is true. A condition needs no `t()` (see `t()` inside a condition).
- **Booleans: `cand()`/`cor()`, not `and()`/`or()`.** The `c` forms stop at the first argument that settles the answer and never evaluate the rest, so a costly test placed last runs only when it matters, and a later argument can rely on the earlier ones: `` cand(isdbref(%0), u(me/FUN`IS`MEMBER, %0)) `` never calls the predicate on a non-object. Same for the negations: `ncand()`/`ncor()` over `nand()`/`nor()`. `and()`/`or()` evaluate every argument; reach for them only when each argument has a side effect that must run.
- **`@assert` is not if-then** — it *stops the list*. For a conditional effect, compute the value instead: `&WORN obj=if(strmatch(%q<w>,%q<old>),%q<new>,%q<w>)`.

## Substitutions

`%0`–`%9` args · `%#` enactor dbref · `%:` enactor objid · `%!` executor · `%L` enactor's location · `%q<name>` named register (`setq`/`setr`; case-insensitive) · `%<name>` named argument · `%i0`/`itext(0)` current iteration element · `%b` space · `%r` newline.

- **Values the game hands you have names: read them.** Every event passes its arguments by name as well as by position (`` player`connect `` gives `%<objid>`, `%<connections>`, `%<descriptor>`; `help event list`); feed tie-ins and taps get `%<id>`, `%<speaker>`, `%<text>`, `%<recipient>` and the rest (`help @feed tie-ins`); an `/http` route gets `%<path>`, `%<body>`, `%<viewer>`, `%<headers>` and `%<hdr.<name>>`. The positions are there for PennMUSH code; `%<style>` says what it is, `%2` makes the reader look it up.
- **Hand values to a helper by name, not in q-registers.** ``uargs(me/FN`ROW, name, %<name>, count, 3)`` for a function, ``@include/args me/INC`STEP=who, %q<who>, rank, %1`` for an include (each value also takes its numbered slot from `%0`; the caller's slots past those stay), `@trigger/args` for queued work; also `stepargs()`, and `@function/args` for a global function. A `setq()` lasts the whole queue entry, so a register set for a helper leaks into everything after it and a helper reading one picks up whatever the last caller left there. A value with commas in it arrives whole. Use `uargs()` over a `u()` of four or more positions, whose meaning the reader has to look up. Keep q-registers for what they are good at: state one command shares across its steps (its parsed parts), values a helper hands BACK to its caller, and caches.

## Registers and their scope

A q-register lives for the whole queue entry: set it in one command and every later command in the list reads it, and so does code the list runs with `@include` or `@trigger/inline` (a queued `@trigger` gets a copy). That is what makes `think [setq(…)]` before the real work useful, and it is also how a callee overwrites a register its caller still needs.

Fence a callee off when it sets registers of its own:

| Running | Use | Registers it sets |
|---|---|---|
| a function attribute | `ulocal(obj/attr, …)` in place of `u()` | discarded on return |
| an expression | `localize(<expr>)` | discarded |
| an expression with a few set for it | `letq(<reg>, <value>, …, <expr>)` | only the listed ones restored |
| an attribute of commands | `@include/localize`, `@trigger/localize` (`@trigger/inplace` includes it) | restored after |
| a list per item, or per case | `@dolist/localize`, `@switch/localize`, `@force/localize` | restored after each run |
| a hooked command | `@hook/localize` (`@hook/inplace` includes it) | restored after |
| an `@function` | `@function/preserve`, or the `localize` restriction | discarded on return |

Add `/clearregs` to start the callee with no registers at all. `listq([<pattern>])` lists the registers set in the current scope and `unsetq([<patterns>])` clears them; both are the way to see what reached you.

Every built-in command also sets registers for what it runs: always `ARGS` (its whole argument text), `LS` and `LSAC` (how many arguments), `RS` and `EQUALS` when it was split on `=`, `SWITCHES` when it has switches, and `LSA1`, `LSA2`… per argument. They reach `@trigger`ed code and the rest of a queued list, and `listq()` shows them, so never use those names for your own registers. A command's own arguments do not see its set: `think %q<ls>` typed at the prompt gives nothing.

## Attribute names

- **Trees use backticks**: `` CMD`SETRANK ``, `` DATA`GUILD`<key> ``. `*`/`?` stop at a backtick; `**` crosses it.
- **A tree path is just a name.** Backticks are part of the name, not separate syntax, so anywhere a name is accepted a path is: `get()`, `lattr()` patterns, `@attribute/access`, attribute locks — `` lsearch(all,type,player,elock,GROUP`IRONGUARD:*) `` finds every player holding that leaf, free.
- Legal characters are limited (no `:`, so **an objid cannot be a key**; no `/`, which ends the object in `<obj>/<attr>`, so `` POSE`BEFORE `` not `POSE/BEFORE`). Validate player input before it becomes a name: `` @assert regmatch(setr(key,ucstr(%0)),^[A-Z0-9_-]+$) ``.
