<!-- help-article
{
  "corpus": "help",
  "id": "token-command",
  "lookup": "@token",
  "since": "unreleased",
  "aliases": ["tokens"],
  "listedIn": ["commands with @"],
  "sections": [
    {"id": "token-move", "heading": "Moving a token", "lookup": "@token move", "aliases": ["@token/move", "@token/done"]},
    {"id": "token-act", "heading": "Doors, targets and pointing", "lookup": "@token open", "aliases": ["@token/open", "@token/close", "@token/target", "@token/ping"]},
    {"id": "token-add", "heading": "Adding and removing tokens", "lookup": "@token add", "aliases": ["@token/add", "@token/add/hidden", "@token/remove"]},
    {"id": "token-bar", "heading": "Bars and conditions", "lookup": "@token bar", "aliases": ["@token/bar", "@token/condition"]},
    {"id": "token-set", "heading": "Settings of a token", "lookup": "@token set", "aliases": ["@token/set"]}
  ]
}
-->
# @token

`@token/<switch> [[<tabletop>/]<token>=]<value>`

Plays a token on a [@tabletop]. Without a token's name, a command is about your own character's. Name one by its number, its name, or the beginning of its name.

- [@token move]: walk to a square, or a step at a time, and end your turn
- [@token open]: doors, targets, and pointing at a square
- [@token add]: for the storyteller, put tokens on the map and take them off
- [@token bar]: for the storyteller, hit points and conditions
- [@token set]: colour and picture, and for the storyteller size, speed and more

The same can be done with a mouse, a finger or the arrow keys on the World map in the portal.

See Also: [@tabletop], [tabletop functions]

## Moving a token

`@token/move [<token>=]<x>,<y>`<br>
`@token/move [<token>=]<direction> [<direction> ...]`<br>
`@token/done [<token>]`

Walks to a square by the shortest way round walls and shut doors, or step by step: `n`, `ne`, `e` and so on. When a step can't be taken, the token stays where it began. While tokens take turns, a walk costs one for each square, or more on land the rules call difficult, and a token can't go further than its speed. Another player's token or a foe can be passed, but not stood on.

`/done` ends your token's turn. The storyteller puts any token on any square, at any time.

```sharp
> @token/move e e ne
> @token/move 5,2
> @token/done
```

Output:
```
[TABLETOP] Done: Anna is at 3,3.
[TABLETOP] Warning: There is no way there from where Anna stands.
[TABLETOP] Round 1. It is Ghoul's turn.
```

## Doors, targets and pointing

`@token/open [<token>=]<direction>`<br>
`@token/close [<token>=]<direction>`<br>
`@token/target [<token>=][<token>[, <token> ...]]`<br>
`@token/ping [<tabletop>/]<x>,<y>`

`/open` and `/close` work the door on that side of your token's square. `/target` says whom your token has as its targets, for the attacks of a game system's buttons; with nothing after it, there is none. You can only choose a token you see. `/ping` points at a square for everyone who looks at the map.

```sharp
> @token/open e
> @token/target Ghoul
> @token/ping 5,2
```

Output:
```
[TABLETOP] Done: Anna opens the door.
[TABLETOP] Done: Anna targets Ghoul.
[TABLETOP] Done: You point at 5,2.
```

## Adding and removing tokens

`@token/add[/hidden] [<tabletop>/]<name>=<x>,<y>`<br>
`@token/remove [<tabletop>/]<token>`

For the storyteller. A `*` before the name adds a player's character, who moves the token from then on. Any other name is a foe or a thing the storyteller plays. A second Ghoul becomes "Ghoul 2". A token added with `/hidden` is seen and moved by the storyteller alone, even a character's, until `@token/set <token>=hidden:no`.

A name can't hold any of `[ ] { } ( ) % \ ; $ , = /`.

```sharp
> @token/add *Anna=0,2
> @token/add Ghoul=5,2
> @token/add/hidden Wight=6,4
```

Output:
```
[TABLETOP] Done: Anna is token 1 of The Barrow.
[TABLETOP] Done: Ghoul is token 2 of The Barrow.
[TABLETOP] Done: Wight is token 3 of The Barrow.
```

## Bars and conditions

`@token/bar <token>=<name>:[<now>[/<most>]]`<br>
`@token/condition <token>=<condition>`

For the storyteller. A bar shows an amount, such as hit points, on the token. `HP:9/12` sets both numbers, `HP:9` the first, and `HP:` takes the bar away. `/condition` gives a token a condition, or takes it away when it has it.

A game system may show bars and conditions of its own from a character's sheet. Those change with the sheet, not here.

```sharp
> @token/bar Ghoul=HP:9/12
> @token/condition Ghoul=prone
```

Output:
```
[TABLETOP] Done: Ghoul has HP 9/12.
[TABLETOP] Done: Ghoul is prone.
```

## Settings of a token

`@token/set [<token>=]<setting>:[<value>]`

You set these about your own token, the storyteller about any:

- `tone`: its colour, a name [tone()] knows
- `picture`: an address that begins with `https://`, or with `/` on this server. A character's token shows their portrait without one

The storyteller sets these too:

- `name`, and `hidden`: `yes` or `no`
- `size`: how many squares wide it is, 1 to 6
- `speed`: how far it goes in a turn
- `sight`: how many squares far it sees, 0 to 40
- `order`: its place in the turn order; the highest goes first
- `character`: whose token it is

Leave the value out to go back to what the rules or the character say.

```sharp
> @token/set Ghoul=speed:4
```

Output:
```
[TABLETOP] Done: Set the speed of Ghoul.
```
