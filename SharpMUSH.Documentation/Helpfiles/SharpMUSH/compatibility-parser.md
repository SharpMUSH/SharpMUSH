<!-- help-article
{
  "corpus": "help",
  "id": "compatibility-parser",
  "lookup": "compatibility parser",
  "aliases": [],
  "sections": [
    {
      "id": "the-command-word-is-not-evaluated-for-built-in-dispatch",
      "heading": "The command word is not evaluated for built-in dispatch",
      "lookup": "compatibility parser the command word is not evaluated for built in dispatch"
    },
    {
      "id": "malformed-expressions-are-an-error-not-silent-text",
      "heading": "Malformed expressions are an error, not silent text",
      "lookup": "compatibility parser malformed expressions are an error not silent text"
    },
    {
      "id": "function-arguments-are-not-evaluated-before-an-argument-count-error",
      "heading": "Function arguments are not evaluated before an argument-count error",
      "lookup": "compatibility parser function arguments are not evaluated before an argument count error"
    },
    {
      "id": "evaluation-stops-at-the-first-limit",
      "heading": "Evaluation stops at the first limit",
      "lookup": "compatibility parser evaluation stops at the first limit"
    },
    {
      "id": "call-limit-counts-calls-not-parser-recursion",
      "heading": "`call_limit` counts calls, not parser recursion",
      "lookup": "compatibility parser call limit counts calls not parser recursion"
    },
    {
      "id": "in-iter-is-data-not-code",
      "heading": "`##` in `iter()` is data, not code",
      "lookup": "compatibility parser in iter is data not code"
    },
    {
      "id": "in-case-and-if",
      "heading": "`#$` in `case()` and `if()`",
      "lookup": "compatibility parser in case and if"
    },
    {
      "id": "function-names-cannot-be-produced-by-evaluation",
      "heading": "Function names cannot be produced by evaluation",
      "lookup": "compatibility parser function names cannot be produced by evaluation"
    },
    {
      "id": "a-literal-tab-after-or-is-layout",
      "heading": "A literal tab after `(` or `,` is layout",
      "lookup": "compatibility parser a literal tab after or is layout"
    },
    {
      "id": "unescaped-commas-are-never-absorbed-by-a-final-argument",
      "heading": "Unescaped commas are never absorbed by a final argument",
      "lookup": "compatibility parser unescaped commas are never absorbed by a final argument"
    },
    {
      "id": "a-command-that-crashes-says-so",
      "heading": "A command that crashes says so",
      "lookup": "compatibility parser a command that crashes says so"
    },
    {
      "id": "a-failing-function-says-why",
      "heading": "A failing function says why",
      "lookup": "compatibility parser a failing function says why"
    },
    {
      "id": "a-refusal-says-why",
      "heading": "A refusal says why",
      "lookup": "compatibility parser a refusal says why"
    },
    {
      "id": "a-set-function-s-delimiter-can-be-longer-than-one-character",
      "heading": "A set function's delimiter can be longer than one character",
      "lookup": "compatibility parser a set function s delimiter can be longer than one character"
    },
    {
      "id": "a-wizard-s-mailstats-is-their-own",
      "heading": "A Wizard's `mailstats()` is their own",
      "lookup": "compatibility parser a wizard s mailstats is their own"
    },
    {
      "id": "is-the-last-command-s-output",
      "heading": "`%>` is the last command's output",
      "lookup": "compatibility parser is the last command s output"
    },
    {
      "id": "and-pipe-a-command-s-output",
      "heading": "`;|` and `%|` pipe a command's output",
      "lookup": "compatibility parser and pipe a command s output"
    },
    {
      "id": "m-is-the-running-command",
      "heading": "`%m` is the running command",
      "lookup": "compatibility parser m is the running command"
    },
    {
      "id": "name-is-an-attribute-or-argument",
      "heading": "`%=<name>` is an attribute or argument",
      "lookup": "compatibility parser name is an attribute or argument"
    },
    {
      "id": "text-is-a-list-separator",
      "heading": "`%*<text>` is a list separator",
      "lookup": "compatibility parser text is a list separator"
    }
  ]
}
-->
# Compatibility Parser

Deliberate differences in how a line is parsed, dispatched and evaluated. SharpMUSH does not intend to change any of these to match PennMUSH.

## The command word is not evaluated for built-in dispatch

**A choice.**

**PennMUSH** evaluates the first word of a command line before matching it, so `[strcat(th,ink)] hello` runs `think`.<br>
**SharpMUSH** matches the built-in command word literally.<br>
**Why.** A command name that only exists after evaluation cannot be checked against a lock, a hook or a restriction before it runs.<br>
**Workaround.** Build command names as literal text, or dispatch through `@switch`.

```sharp
> think [strcat(th,ink)] hello
think hello
```

This applies only to built-in command names. When no built-in command matches, `$`-commands are matched against the fully evaluated line, in a later stage.

## Malformed expressions are an error, not silent text

**A choice.**

**PennMUSH** evaluates almost anything: an unclosed `[`, `(`, or `{`, or a trailing `\` still produces output.<br>
**SharpMUSH** answers `#-1 PARSER FAILURE` for an unbalanced expression.<br>
**Why.** Silent recovery turns a typo into output that looks deliberate.<br>
**Workaround.** Balance your brackets. Orphaned closers with no opener, such as a stray `]`, are still literal text, as in PennMUSH.

```sharp
> think [add(1,2)
#-1 PARSER FAILURE: ...
> think add(1,2)]
3]
```

## Function arguments are not evaluated before an argument-count error

**A choice.**

**PennMUSH** runs the arguments for their side effects first: `not(setq(0,x),1)` sets `%q0` and then reports the arity error.<br>
**SharpMUSH** validates the argument count first, so those side effects do not happen.<br>
**Why.** A miscalled function should not change the world.<br>
**Workaround.** Do not rely on side effects in the arguments of a miscalled function.

```sharp
> think [not(setq(0,x),1)]%q0
#-1 FUNCTION (NOT) EXPECTS 1 ARGUMENTS BUT GOT 2
```

## Evaluation stops at the first limit

**A choice.**

**PennMUSH** continues past a function-invocation, recursion, call-depth or output limit.<br>
**SharpMUSH** stops evaluating the rest of the expression.<br>
**Why.** The limits exist to bound the work a single line can cause; continuing past one does not.<br>
**Workaround.** Expect no output after the point where a limit is reached.

An attribute that calls itself reaches the recursion limit. PennMUSH goes on to append an `x` for every call that had already started and counts the result, answering 86 here; SharpMUSH stops:

```sharp
> &RECURSE me=[u(me/RECURSE)]x
> think strlen(u(me/RECURSE))
#-1 FUNCTION RECURSION LIMIT EXCEEDED
```

## `call_limit` counts calls, not parser recursion

**A choice.**

**PennMUSH** counts every recursive call of its expression parser against `call_limit` (each bracket, function argument and attribute body, `src/parse.c:2128`) and ships it at 100.<br>
**SharpMUSH** counts function calls and attribute evaluations, about a third as many for the same code, and starts a new game at 1000.<br>
**Why.** At 100 the call limit would trip before `function_recursion_limit` (50) on ordinary self-recursion, so `&X me=[u(me/X)]` would report `CALL LIMIT EXCEEDED` where PennMUSH reports `FUNCTION RECURSION LIMIT EXCEEDED`. 1000 keeps the recursion limit the one that answers.<br>
**Workaround.** None needed. A game that wants a tighter bound can lower it with `@config/set`.

PennMUSH answers `100`:

```sharp
> think config(call_limit)
1000
```

## `##` in `iter()` is data, not code

**A choice.**

**PennMUSH** splices each list element into the pattern as text and then evaluates it, so element text containing softcode executes.<br>
**SharpMUSH** reads `##` as the element and `#@` as its position, from the outermost `iter()` or `@dolist` they are written in, and does not re-evaluate element text. Inside `lit()` or after `\` they stay `##` and `#@`, where PennMUSH has already spliced the value. `#$` in `switch()`, `reswitch()`, `@switch` and `@select` works the same way: it reads the subject of the outermost one whose action it is written in, and the subject is never re-evaluated. The `innermost_tokens` option makes all three name the innermost loop or switch instead, as TinyMUX does.<br>
**Why.** Splice-then-evaluate is a code-injection path: any list whose contents a player can influence becomes executable.<br>
**Workaround.** Use `u()` or an explicit evaluation where you meant to run the element.

```sharp
> think iter(a b,##)
a b
> think iter(a b,#@:##)
1:a 2:b
> &CODE me=[add(1,2)]
> think iter(CODE,u(##))
3
```

## `#$` in `case()` and `if()`

**A choice.**

**PennMUSH** replaces `#$` only in `switch()`, `switchall()`, `reswitch()`, `@switch` and `@select`. In `case()`, `caseall()`, `if()` and `ifelse()` it is plain text.<br>
**SharpMUSH** also replaces it in the action of `case()` and `caseall()`, with their subject, and in the branch of `if()` and `ifelse()`, with the evaluated condition, as TinyMUX does. A `switch()` around them or inside them still takes `#$` first, so code written for PennMUSH reads the same switch it read there. The branch of an `if()` or `ifelse()` also counts as a switch for `stext()`, `%$<n>` and `slev()`, so `%$0` there is the condition and `%$1` the switch around it.<br>
**Why.** The token then means the same thing in every function that matches or tests a value.<br>
**Workaround.** Write `\#$` or `lit(#$)` where you want the text `#$`. Inside an `if()`, use `%$1` or `stext(1)` for the switch around it, or `%$L` for the outermost.

```sharp
> think case(moof,moof,#$)
moof
> think if(abc,<#$>)
<abc>
> think switch(a,*,case(b,b,#$))
a
> think case(b,b,\#$)
#$
> think switch(a,*,if(1,%$0 %$1 [slev()]))
1 a 2
```

## Function names cannot be produced by evaluation

**A choice.**

**PennMUSH** builds the called function's name from evaluated output, so `[setq(0,add)]%q0(1,2)` calls `add`.<br>
**SharpMUSH** recognises function names lexically; a name that only appears after substitution is ordinary text.<br>
**Why.** The same reason as the command word: a call that does not exist until evaluation cannot be restricted.<br>
**Workaround.** `switch()` on the name, or store the call in an attribute and `u()` it.

PennMUSH answers `3` to the first line:

```sharp
> think [setq(0,add)]%q0(1,2)
add(1,2)
> think switch(add,add,add(1,2),sub,sub(1,2))
3
```

## A literal tab after `(` or `,` is layout

**A choice.**

**PennMUSH** keeps a tab character typed straight after a function's `(` or an argument's `,`, and trims only spaces there, so `strlen(<tab>a)` is 2.<br>
**SharpMUSH** treats a tab in that position like a newline, as layout that separates tokens, and drops it: `strlen(<tab>a)` is 1, and `strlen(<tab>)` is 0 where PennMUSH answers 1. A tab anywhere else in an argument is kept, so `strlen(a<tab>b)` is 3 on both.<br>
**Why.** It lets softcode be indented over several lines, with tabs, without changing what it evaluates to.<br>
**Workaround.** Write the tab as `%t`, or put anything evaluated, even an empty `[space(0)]`, in front of it. `%t` is kept in every position on both servers:

```sharp
> think strlen(%ta)
2
> think strlen(a%tb)
3
```

## Unescaped commas are never absorbed by a final argument

**A choice.**

**PennMUSH** lets the last argument of functions such as `pemit()`, `emit()` and `capstr()` swallow extra unescaped commas (`capstr(a,b,c)` capitalises the string `a,b,c`), and warns that this is deprecated.<br>
**SharpMUSH** treats every comma as an argument separator, so `capstr(a,b,c)` is a too-many-arguments error.<br>
**Why.** It avoids silently changing what counts as an argument.<br>
**Workaround.** Escape the commas (`\,`) or brace the text.

```sharp
> think capstr({a,b,c})
A,b,c
```

Where SharpMUSH gives a function an optional argument PennMUSH does not have (see [compatibility arguments]), a PennMUSH-era call with an unescaped comma does not fail: it passes that argument instead. `strlen()` is one. Under the `mux` and `rhost` dialects, the one-argument functions of TinyMUX and RhostMUSH read their commas as text: see [compatibility dialects commas in one argument functions].

## A command that crashes says so

**A choice.**

**PennMUSH** has no equivalent.<br>
**SharpMUSH** answers `#-1 EXCEPTION: <json>` when an internal error escapes a command, and notifies the player with the same text.<br>
**Why.** Producing no output at all is indistinguishable from a command that did nothing on purpose.<br>
**Workaround.** See [exception] for the payload and what a mortal versus a wizard is shown.<br>
**No example.** A command that crashes is a defect, and none is kept around to show this with. Once one is found it is fixed, so there is no command whose output could stand as the example.

## A failing function says why

**A choice.**

**PennMUSH** answers many failures with a bare `#-1` (or `#-2`, `#-3`), sometimes notifying the reason separately and often not giving one at all.<br>
**SharpMUSH** puts the reason after the number: `#-1 PERMISSION DENIED`, `#-1 NO MATCH`, `#-1 NO ZONE SET`, `#-1 NO DROP-TO`, `#-2 I DON'T KNOW WHICH ONE YOU MEAN`, `#-2 VARIABLE DESTINATION`, `#-3 HOME`, and so on. Where PennMUSH notified a reason and returned a bare `#-1`, as `hidden()` did, the reason is now the return value and nothing is notified. A function that looks an object up still says "I can't see that here." when the match fails, as PennMUSH's does.<br>
**Why.** A bare `#-1` reads the same whether the object was missing, refused, or had nothing to report, and a notification sent from inside `iter()` arrives once per element.<br>
**Workaround.** Test the prefix, as PennMUSH's own test suite does: `strmatch(%0,#-*)`, or `t()`, which is false for anything starting `#-`. Code that compares with `=` or `eq()` against exactly `#-1` needs the prefix test instead. `namelist()` keeps one-word `#-1` and `#-2` entries, because each entry is a position in a list.

```sharp
> think zone(me)
#-1 NO ZONE SET
> think [strmatch(zone(me),#-*)] [t(zone(me))]
1 0
```

## A refusal says why

**A choice.**

**PennMUSH** tells a player who may not do something "Permission denied." and nothing more.<br>
**SharpMUSH** adds the reason: `Permission denied. You need the players.moderate permission.`, `Permission denied. You do not control Widget.`, `Permission denied. You do not control Lab, and it is not OPEN_OK.`, `Permission denied. Only God can do that.` A command's own restrict message still replaces the whole line. A function refused for one of these reasons returns it too, in capitals and without names: `#-1 PERMISSION DENIED: NEEDS GAME.WIZARD OR GAME.HALT`, `#-1 PERMISSION DENIED: NOT CONTROLLED`, `#-1 PERMISSION DENIED: GOD ONLY`. An attribute flag only staff may set names who may (PennMUSH: "Unrecognized attribute flag."), and a locked attribute says `Permission denied. You cannot change the WA attribute on Box.` `@tel` to a place it cannot find says "I can't see that here." (PennMUSH: "No match."). A refusal is never answered with nothing or a fallback: `default()`, `edefault()`, `udefault()` and `message()` return `#-1 NO PERMISSION TO GET ATTRIBUTE` for an attribute the caller may not read, where PennMUSH gives the default, and `@message` says `Permission denied. You cannot read the FN attribute on Box.` and sends nothing.<br>
**Why.** A bare "Permission denied." does not say what to ask staff for, and staff cannot tell which permission to grant.<br>
**Workaround.** Match the start: a `@listen` or `$`-pattern of `Permission denied.*` hears both servers, and `strmatch(%0,#-1 PERMISSION DENIED*)` or `t()` tests a function's answer on both.<br>
**Example.** The parity case `admin.denied` in `tools/parity/scenarios/20-admin-commands.scn`, `tools/parity/scenarios/68-permission-wording.scn` and `tools/parity/scenarios/69-mortal-reach.scn`.

## A set function's delimiter can be longer than one character

**A choice.**

**Affects** `setunion() setdiff() setinter() setsymdiff()`.<br>
**PennMUSH** answers `#-1 SEPARATOR MUST BE ONE CHARACTER` to a `<delimiter>` longer than one character, once either list is non-empty.<br>
**SharpMUSH** splits both lists on the whole `<delimiter>` and joins the answer with it, unless an `<osep>` is given.<br>
**Why.** Data held in softcode lists often already contains every single character.<br>
**Workaround.** Use a one-character `<delimiter>`; it means the same on both servers.

```sharp
> think setunion(a::b,b::c,::)
a::b::c
> think setinter(a::b,b::c,::)
b
```

## A Wizard's `mailstats()` is their own

**A choice.**

**Affects** `mailstats() maildstats() mailfstats()` with no `<player>`.<br>
**PennMUSH** turns a Wizard's empty `<player>` into "all mail" (`extmail.c:2238-2242`), then rejects that as no player before its all-mail branch is reached. The Wizard is told ": No such player." and gets nothing back.<br>
**SharpMUSH** gives a Wizard their own statistics, as it gives everyone else.<br>
**Why.** [mailstats()] documents `mailstats([<player>])` as your own statistics, and PennMUSH's answer is an error nobody could have relied on.<br>
**Workaround.** None needed: `mailstats(me)` means the same on both servers.

```sharp
> think words(mailstats())
2
```

## `%>` is the last command's output

**A choice.**

**PennMUSH** has no `%>` substitution, so it evaluates `%>` to a plain `>`.<br>
**SharpMUSH** substitutes the output of the last command run in the same queue entry: after `@dig Kitchen`, `%>` is the new room's dbref. A typed line starts with it empty. See [command output].<br>
**Why.** It lets one command's result feed the next without a search or a register.<br>
**Workaround.** Write a plain `>`, which means the same on both servers. Importing a PennMUSH database names every attribute that uses `%>`.

PennMUSH answers `a>b` to the first line:

```sharp
> think a%>b
ab
> think a>b
a>b
```

## `;|` and `%|` pipe a command's output

**A choice.**

**PennMUSH** has no command piping. It evaluates `%|` to a plain `|`, and runs `;|` as a `;` followed by a command that starts with `|` (`; |` too).<br>
**SharpMUSH** pipes as TinyMUX does: in an action list, a command followed by `;|` has what it shows you passed to the next command, which reads it as `%|`. Everywhere else `%|` is empty. See [piping].<br>
**Why.** It lets softcode use what a command shows, which has no function of its own (`look`), and TinyMUX code that pipes runs unchanged.<br>
**Workaround.** Write a plain `|`, which means the same on both servers. No command starts with `|` on either server, so `;|` had no use in PennMUSH. Importing a PennMUSH database names every attribute that uses `%|` or `;|`.

PennMUSH answers `a|b` to the first line:

```sharp
> think a%|b
ab
> think a|b
a|b
```

## `%m` is the running command

**A choice.**

**PennMUSH** has no `%m` substitution, so it evaluates `%m` to a plain `m`.<br>
**SharpMUSH** substitutes the running command as it was written, as TinyMUX does: `%m` is `%c`.<br>
**Why.** TinyMUX code that reads the command runs unchanged.<br>
**Workaround.** Write a plain `m`, which means the same on both servers, and `%c` for the command. Importing a PennMUSH database names every attribute that uses `%m`.

PennMUSH answers `m|think %m|%c` to the line:

```sharp
> think %m|%c
think %m|%c|think %m|%c
```

## `%=<name>` is an attribute or argument

**A choice.**

**PennMUSH** evaluates `%=` to the attribute being evaluated, such as `#1/FN`, and `<name>` after it is text, so `%=<desc>` in an attribute is `#1/FN<desc>`.<br>
**SharpMUSH** reads `%=<name>` as TinyMUX does: the executor's attribute `<name>`, as `v(<name>)` would, or, when `<name>` is a number, that argument, as `%<name>` would. `%=` on its own is still PennMUSH's: the attribute being evaluated, such as `#1/FN`, or `#LAMBDA/<code>` inside a `#lambda`, and empty outside one.<br>
**Why.** TinyMUX code that reads attributes, and arguments past `%9`, this way runs unchanged.<br>
**Workaround.** Use `v(<name>)` for an attribute, which means the same on both servers, and `%<name>` for a numbered argument. Importing a PennMUSH database names every attribute that uses `%=<`.

```sharp
> &MUXDOC me=hello
> think %=<muxdoc>
hello
```

## `%*<text>` is a list separator

**A choice.**

**PennMUSH** has no `%*` substitution and prints the character after the `%`, so `%*<|>` is `*<|>`. RhostMUSH and TinyMUX do the same.<br>
**SharpMUSH** reads `%*<text>` as `<text>` marked as a list separator. A list function given a marked delimiter splits only where it is marked: see [list separators].<br>
**Why.** A list item can then hold its delimiter's characters, such as a `|` in a box border, without splitting.<br>
**Workaround.** Write `*<` without the `%` where the text was meant. Importing a PennMUSH database names every attribute that uses `%*<`.

```sharp
> think words(a|b%*<|>c,%*<|>)
2
```
