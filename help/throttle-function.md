<!-- help-article
{
  "corpus": "help",
  "id": "throttle-function",
  "lookup": "throttle()",
  "since": "unreleased",
  "aliases": [],
  "sections": []
}
-->
# throttle()

`throttle(<player>[, <limit>])`

Returns the input and output limits that apply to a player, as a `|`-separated list of `<limit> <value>`, or the value of one `<limit>`. A value is a number or `none`. You may read your own; anyone else's needs the `players.moderate` permission. [@throttle] explains the limits.

```sharp
> think throttle(me)
input_limit 5242880|input_rate none|output_limit 5242880|output_rate none
> think throttle(*Mallory, input_rate)
20
```

Output: your own limits, then how many lines a minute Mallory may send.

::: seealso
- [@throttle]
:::
