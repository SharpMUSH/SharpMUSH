<!-- help-article
{
  "corpus": "help",
  "id": "tabletop-command",
  "lookup": "@tabletop",
  "since": "unreleased",
  "aliases": ["tabletop", "tabletops"],
  "listedIn": ["commands with @"],
  "sections": [
    {"id": "tabletop-new", "heading": "Starting and ending a tabletop", "lookup": "@tabletop new", "aliases": ["@tabletop/new", "@tabletop/end", "@tabletop/list"]},
    {"id": "tabletop-turns", "heading": "Taking turns", "lookup": "@tabletop turns", "aliases": ["@tabletop/turns", "@tabletop/next", "@tabletop/stop"]},
    {"id": "tabletop-door", "heading": "Doors", "lookup": "@tabletop door", "aliases": ["@tabletop/door"]},
    {"id": "tabletop-set", "heading": "Settings of a tabletop", "lookup": "@tabletop set", "aliases": ["@tabletop/set"]}
  ]
}
-->
# @tabletop

`@tabletop[/<switch>] [<tabletop>][=<value>]`

A tabletop is a game with tokens on a painted map (see [@world]). The storyteller who starts it puts tokens on the map for characters and foes. Players move their own tokens round walls and through doors, and see what their characters can see. The World map in the portal draws it, and [@token] does the same by typing.

`@tabletop` draws the tabletop round your token and lists the tokens you see. Without a number, a command is about the newest tabletop you run or have a token on.

- [@tabletop new]: start one, list them, end one
- [@tabletop turns]: tokens act one after another
- [@tabletop door]: put doors on the map
- [@tabletop set]: sight, name and storyteller
- [@token]: add tokens, move them, open doors
- [tabletop functions]: read a tabletop from softcode
- [tabletop rules]: speed, costs, limits and buttons of a game system

The storyteller, anyone who controls them, and anyone who controls the map run the tabletop. A game has tabletops while its `tabletop` package is installed.

See Also: [@token], [@world], [tabletop functions], [tabletop rules]

## Starting and ending a tabletop

`@tabletop/new <map>[/<level>[/<reality>]]=<name>`<br>
`@tabletop/list`<br>
`@tabletop/end [<tabletop>]`

`/new` starts a tabletop on one level of a map made with [@world], and says its number. You need control of the map, or have to pass its lock: `@lock/user:TABLETOP <map>=<key>`. A map can have several tabletops at once.

`/list` shows those you may look at. `/end` ends one: its tokens and doors are gone, and the map is as it was.

```sharp
> @tabletop/new Barrow=The Barrow
```

Output:
```
[TABLETOP] Done: The Barrow is tabletop 5. Put tokens down with @token/add
 <name>=<x>,<y>.
```

## Taking turns

`@tabletop/turns [<tabletop>]`<br>
`@tabletop/next [<tabletop>][=<token>]`<br>
`@tabletop/stop [<tabletop>]`

Until turns begin, every token moves freely. `/turns` gives each token its place in the order, as the game's rules roll it, or by 1d20. From then on a token moves only on its turn, and only as far as its speed allows: 6 squares when the rules say nothing.

`/next` ends the turn of the token whose turn it is. With a token, the turn goes to that one, and back at the top of the order a new round begins. `/stop` ends the turns, and every token moves freely again.

```sharp
> @tabletop/turns
> @tabletop/next =Ghoul
```

Output:
```
[TABLETOP] Round 1. It is Anna's turn.
[TABLETOP] Round 1. It is Ghoul's turn.
```

## Doors

`@tabletop/door [<tabletop>/]<x>,<y>/<side>=closed|open|locked|secret|none`

Puts a door on one side of a square, or changes the one there. Sides are named as in [@world wall]: `n`, `e`, `s` and `w` on a square map. A shut door stops tokens and hides what is behind it.

- `closed`: a token beside it opens it with `@token/open <side>`
- `open`: nothing is in the way, even where the map has a wall
- `locked`: only the storyteller opens it
- `secret`: players see a wall there. Put it on a side that is a wall
- `none`: the side is again as the map has it

A side the map locks with [@world lock] is a locked door already. A character who passes the lock opens it.

```sharp
> @tabletop/door 3,2/e=closed
```

Output:
```
[TABLETOP] Done: The door is closed.
```

## Settings of a tabletop

`@tabletop/set [<tabletop>]=<setting>:<value>`

- `sight`: `on`, and players see only what their tokens see; `off`, and they see all of the map and every token that isn't hidden
- `range`: how many squares far a token sees when nothing else says, 0 to 40. It is 20 at first
- `open`: `on` lets everyone look at the tabletop, not only those with a part in it
- `name`: what it is called
- `system`: the package whose rules it uses, when several bring some (see [tabletop rules])
- `storyteller`: hands it to another character

```sharp
> @tabletop/set =range:8
```

Output:
```
[TABLETOP] Done: Set the range of The Barrow.
```
