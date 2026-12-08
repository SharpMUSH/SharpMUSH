<!-- help-article
{
  "corpus": "help",
  "id": "size-function",
  "lookup": "size()",
  "since": "0.9.0",
  "aliases": [
    "size"
  ],
  "sections": []
}
-->
# size()

`size(<player>[, <type>])`

size() is RhostMUSH's measure of the bytes a player and what they own hold, counted as [objmem()] counts. It returns `#-1` when `<player>` matches nothing or you do not control it.

- Type 0, the default: everything the player owns, as [playermem()] gives.
- Type 1: the names of everything the player owns, without attributes or locks.
- Type 2: the player alone, as [objmem()] gives.
- Type 3: like type 2, for any object.

Only wizards may use size().

```sharp
> think [size(*Rook)] [size(*Rook,1)] [size(*Rook,2)]
119 7 99
```

::: seealso
- [objmem()]
- [playermem()]
:::
