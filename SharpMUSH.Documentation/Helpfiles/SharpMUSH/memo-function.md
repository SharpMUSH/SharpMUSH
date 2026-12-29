<!-- help-article
{
  "corpus": "help",
  "id": "memo-function",
  "lookup": "memo()",
  "since": "1.0.0",
  "aliases": [
    "memo"
  ],
  "sections": [
    {
      "id": "refused-code",
      "heading": "Refused code",
      "lookup": "memo refused code"
    },
    {
      "id": "kept-answers",
      "heading": "Kept answers",
      "lookup": "memo kept answers"
    },
    {
      "id": "answers-not-kept",
      "heading": "Answers not kept",
      "lookup": "memo answers not kept"
    },
    {
      "id": "memo-examples",
      "heading": "Memo examples",
      "lookup": "memo examples"
    }
  ]
}
-->
# memo()

`memo([<object>/]<attribute>[, <arg0>[, ... , <arg29>]])`

memo() runs `<attribute>` as [u()] does, and keeps the answer. A later call that is the same gets the kept answer without running the code again. Use it for slow code that is called often with the same arguments, such as working out a character's derived stats for every line of a listing.

The code may not change anything, and its answer may not vary from call to call; see [memo refused code].

The code sees only its arguments: it starts with no q-registers and the ones it sets are gone when it ends, and it cannot see or stop the caller's iter() or switch. Pass what it needs as arguments.

`<attribute>` may also be a #lambda (see [anonymous attributes]).

::: seealso
- [u()]
- [ulocal()]
- [cache()]
:::

## Refused code

- If the code names a side-effect function anywhere, even in a branch it would not take, memo() returns `#-1 MEMO REFUSES SIDE EFFECTS`. Side-effect functions are the ones the `function_side_effects` option turns off, such as set(), pemit() and create(), and also stopevent(). A function's reading form, such as name() with one argument, is allowed.
- If the code names a function whose answer varies, such as rand(), shuffle(), roll(), secs(), time() or pid(), or timefmt() without a time, memo() returns `#-1 MEMO REFUSES NONDETERMINISTIC FUNCTIONS`. So does a function about who is connected or how, such as lwho(), nwho(), cwho(), conn(), idle(), ports(), doing() or width(). So does a substitution for the running command or the queue, such as %c, %u, %j or %?.

Code reached through u() is checked as it runs: there, such a function answers #-1 FUNCTION DISABLED and memo() returns the same errors. Nothing is kept.

```sharp
> &MARK me=[set(me,SEEN:1)]done
> think memo(MARK)
#-1 MEMO REFUSES SIDE EFFECTS
```

Output: #-1 MEMO REFUSES SIDE EFFECTS

```sharp
> &PICK me=first(shuffle(%0))
> think memo(PICK,a b c)
#-1 MEMO REFUSES NONDETERMINISTIC FUNCTIONS
```

Output: #-1 MEMO REFUSES NONDETERMINISTIC FUNCTIONS

## Kept answers

Two calls are the same when they run the same code on the same object, called by the same object, for the same enactor (%#), with the same arguments. Colour in an argument counts.

A kept answer is dropped when:

- an attribute the code read now reads differently, or is gone, or a list of attributes it read (lattr(), grep() and the like) has changed;
- an object the code looked at has changed: its name, flags, roles, powers, locks, owner, location, home, parent or zone. A change to one of its attributes counts only if the code read that attribute;
- what is in a room or container the code looked into has changed;
- a @config option, or what a role allows, has changed;
- the code itself is changed;
- `memo_window` seconds have passed (an hour by default); or
- `memo_max_entries` answers (10000 by default) or `memo_max_bytes` of memory (16 MiB by default) are kept and it is the least recently used.

These options are under [@config limits].

A change to a @function, or to what a plugin's own functions answer, is not noticed until the window passes. See [memo answers not kept] for code that runs every time.

Messages the code sends to the caller, such as "I can't see that here.", are only sent when it runs.

## Answers not kept

memo() runs the code every time when it cannot tell when the answer changes. That is so when the code:

- searches the game, as lsearch() and children() do;
- reads mail, id sets, channel members or wiki pages;
- asks for a modification time, as mtime() does;
- asks whether a player is connected through the flags, as hasflag(<player>,connected) and flags(<player>) do;
- draws a layout at the width of the reader's client; or
- reads an attribute through indexed() or an alias lookup.

An answer that hit a function limit, or is longer than 65536 characters, is not kept.

## Memo examples

```sharp
> &FIB me=if(lt(%0,2),%0,add(u(FIB,sub(%0,1)),u(FIB,sub(%0,2))))
> think u(FIB,30)
#-1 FUNCTION INVOCATION LIMIT EXCEEDED
> &MFIB me=if(lt(%0,2),%0,add(memo(MFIB,sub(%0,1)),memo(MFIB,sub(%0,2))))
> think memo(MFIB,30)
832040
```

Output: 832040. FIB works out each smaller number again every time it needs it, over a million calls for 30, and runs out of function calls. MFIB keeps each answer, so it works each number out once.

```sharp
> &BONUS me=10
> &TOTAL me=add(%0,v(BONUS))
> think memo(TOTAL,5)
15
> &BONUS me=20
> think memo(TOTAL,5)
25
```

Output: 25, because TOTAL read BONUS and BONUS changed.
