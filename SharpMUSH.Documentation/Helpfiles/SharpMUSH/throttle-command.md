<!-- help-article
{
  "corpus": "help",
  "id": "throttle-command",
  "lookup": "@throttle",
  "since": "unreleased",
  "aliases": ["input limits", "output limits", "abuse limits"],
  "sections": [
    {
      "id": "throttle-limits",
      "heading": "The four limits",
      "lookup": "@throttle limits"
    },
    {
      "id": "throttle-order",
      "heading": "Which limit applies",
      "lookup": "@throttle order"
    },
    {
      "id": "throttle-over",
      "heading": "Going over a limit",
      "lookup": "@throttle over"
    }
  ]
}
-->
# @throttle

`@throttle <player>`<br>
`@throttle <player>=<limit> <value|none>`<br>
`@throttle/clear <player>[=<limit>]`<br>
`@throttle/recent`

Limits how much one player may send into the game, or have it produce. It needs the `players.moderate` permission, and changes only players who rank below you.

`@throttle <player>` shows the limits that apply to a player and what sets each. With a limit and a value it sets one for that player alone, at once; `none` is no limit. `/clear` takes one off, or all of them.

`/recent`, or `@throttle` alone, lists who went over a limit in the last day.

```sharp
> @throttle Mallory=input_rate 20
Mallory: input_rate is 20 lines a minute.
> @throttle/clear Mallory=input_rate
```

Output: Mallory may send 20 lines a minute, then has whatever her roles or the game's options set.

## The four limits

- `input_limit`: The most characters in one line a player sends, from 128 to 5242880.
- `input_rate`: The most lines a player sends in a minute.
- `output_limit`: The most characters one function may produce for them, from 1024 to 5242880.
- `output_rate`: The most characters a minute their commands and code send to other people.

A pose or a page to many people counts once, and every message counts as at least 80 characters. What players see themselves never counts. A rate holds a minute's worth and refills steadily, so a short burst is fine.

An object's code counts against whoever set it off, queued commands included.

## Which limit applies

The first of these that sets a limit decides it:

1. The player's own, from `@throttle`.
2. The roles assigned to them, from `@role/limit`. When several set it, the lowest applies.
3. The game's option of the same name in [@config limits]. Guests, and connections not logged in, have options of their own that start with `guest_`.

Player #1 has no limits.

```sharp
> @config/set guest_input_rate=60
> @role/limit newcomer=output_rate 20000
> @role/limit storyteller=output_rate none
```

Output: guests may send 60 lines a minute, newcomers may send others 20000 characters a minute, and storytellers any number.

## Going over a limit

A line that is too long, or one too many, is not run. A message past `output_rate` reaches no one. A function past `output_limit` returns `#-1 OUTPUT EXCEEDED MAXIMUM SIZE`, and the rest of the command stops. The player is told why, at most every ten seconds.

Each time also shows in `@throttle/recent` and on the portal's Moderation page, and triggers `PLAYER\`THROTTLE` (see [player events]) at most once a minute for each player and limit.

::: seealso
- [throttle()]
- [@role]
- [@config limits]
- [@boot]
:::
