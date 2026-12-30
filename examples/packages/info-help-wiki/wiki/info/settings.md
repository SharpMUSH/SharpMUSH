`+config info` lists the settings, and `+config info/<setting>=<value>` changes one. Changing them needs `config.admin`.

- `name-length`: the longest name of a file, or title of an entry, in characters, 1 to 60. 30 by default.
- `length`: the longest text of a file or entry, in characters. 8000 by default. The game's own limit on an attribute's length caps it too, and a text over that limit is refused rather than cut.
- `summary-length`: the longest summary of a file, in characters, 1 to 4000. 500 by default.
- `approval-lock`: `1` leaves an approved character's `+info` and `+pinfo` files to staff. `0` by default.
- `markdown`: `1` shows the text of files and entries as Markdown, `0` as typed. `1` by default.
- `kinds`: more kinds of file, each with a command of its own. See below.

## Kinds of file

`+config/add info/kinds/<word>=<title>` adds a kind of file with the command `+<word>`, which takes every switch `+info` does. `+config info/kinds/<word>/<field>=<value>` sets how it works:

- `noun`: what messages call one of the files.
- `aliases`: more command words for the same files.
- `private`: `1` when only the character and staff read them.
- `approval`: `lock` leaves the files to staff once the character is approved, `open` leaves them to the player, and `setting`, the default, does what `approval-lock` says.
- `value`: what a number staff give each file is called, such as `Rank`. `+<word>/value` sets it. Empty, the files have none.
- `order`: the place of this kind among the kinds.

```
> +config/add info/kinds/spell=Spells
> +config info/kinds/spell/noun=spell
> +spell Spark=Lights a candle.
[INFO] Done: Your spell Spark is saved.
```

`+config/remove info/kinds/<word>` takes the command away and leaves the files on the characters.
