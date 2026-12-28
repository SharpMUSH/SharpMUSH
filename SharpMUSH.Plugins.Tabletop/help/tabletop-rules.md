<!-- help-article
{
  "corpus": "help",
  "id": "tabletop-rules",
  "lookup": "tabletop rules",
  "since": "unreleased",
  "aliases": ["@tabletop/rules", "@tabletop rules"],
  "listedIn": ["commands with @"],
  "sections": [
    {"id": "tabletop-system", "heading": "Speed, costs and order", "lookup": "tabletop system", "aliases": ["TABLETOP`SYSTEM"]},
    {"id": "tabletop-tokens", "heading": "Bars from a sheet", "lookup": "tabletop sheet", "aliases": ["@tabletop/refresh"]},
    {"id": "tabletop-check", "heading": "Refusing what a player does", "lookup": "tabletop check", "aliases": ["TABLETOP`CHECK"]},
    {"id": "tabletop-event", "heading": "Hearing what happened", "lookup": "tabletop event", "aliases": ["TABLETOP`EVENT"]},
    {"id": "tabletop-action", "heading": "Buttons for a token", "lookup": "tabletop action", "aliases": ["TABLETOP`ACTION"]},
    {"id": "tabletop-details", "heading": "What each act tells", "lookup": "tabletop acts", "aliases": []}
  ]
}
-->
# Tabletop Rules

`@tabletop/rules [<tabletop>]`

A [@tabletop] knows walls, doors, turns and sight. All else is softcode: an attribute on the map, for that map alone, or a package, for every tabletop. The map is asked first.

- [tabletop system]: speed, the cost of land, corner steps, turn order, sight
- [tabletop sheet]: hit points and conditions from a character's sheet
- [tabletop check]: refuse a move, a target or a door
- [tabletop event]: act when something happened, such as a trap
- [tabletop action]: give a token buttons, such as an attack
- [tabletop acts]: the arguments a check and an event get

`/rules` shows the storyteller which rules the map and the packages bring, and what went wrong lately. Code runs as the object that holds it, with `%#` the player.

A package brings its rules to the slots `tabletop/system`, `tabletop/check`, `tabletop/event` and `tabletop/action`; [@package slots] says how.

An answer about speed, costs, sight or a sheet is kept for ten seconds. After you change such an attribute, `@tabletop/refresh <tabletop>` asks again at once.

See Also: [@tabletop], [tabletop functions], [@package slots]

## Speed, costs and order

`` &MAP`LEGEND`<TYPE>`COST <map>=<number> ``<br>
`` &TABLETOP`SYSTEM`<QUESTION> <map>=<code> ``

What a square of a terrain type costs to enter is a number in the map's legend. The other questions are answered with `%0` the question, `%1` the tabletop, `%2` the token and `%3` the terrain type:

- `SPEED`: how far a token goes in a turn. 6 when nothing answers
- `COST`: what a square of the type `%3` costs. 1
- `DIAGONAL`: `one`, a corner step costs as much as any other; `alternate`, every second one costs two; `none`, there are none. `one`
- `ORDER`: a token's place in the turn order. 1d20
- `SIGHT`: how many squares far a token sees. The tabletop's `range`
- `TOKEN`: its bars and conditions (see [tabletop sheet])

An empty answer leaves the question to the next to be asked.

```sharp
> &MAP`LEGEND`RUBBLE`COST Barrow=2
> &TABLETOP`SYSTEM`SPEED Barrow=if(strmatch(tabletoken(%1,%2,name),Ghoul*),4)
```

## Bars from a sheet

`` &TABLETOP`SYSTEM`TOKEN <map>=<code> ``<br>
`@tabletop/refresh <tabletop>|<character>`

Returns a JSON object about the token `%2`, with any of these:

- `bars`: a list of `{"name", "value", "max", "tone"}`
- `conditions`: a list of names, or of `{"name", "icon", "tone"}`
- `size`: how many squares wide the token is
- `picture`: the address of its picture

A bar the storyteller gives with [@token bar] counts before one with the same name.

`@tabletop/refresh` tells the tabletops that something changed, so that everyone sees it at once: a character's sheet, or all of a tabletop. A sheet package runs it after damage.

```sharp
> &FOE`OGRE Barrow={"size":2,"bars":[{"name":"HP","value":30,"max":30}]}
> &TABLETOP`SYSTEM`TOKEN Barrow=v(FOE`[first(tabletoken(%1,%2,name))])
> @tabletop/refresh 5
```

Output:
```
[TABLETOP] Done: The rules about The Barrow are asked again.
```

## Refusing what a player does

`` &TABLETOP`CHECK`<ACT> <map>=<code> ``

Runs before something happens. It returns the reason to refuse it, which the player reads, or nothing to allow it. Nobody asks when the storyteller does it. The arguments are in [tabletop acts].

When the code has an error, the act is refused and the storyteller sees the error in `@tabletop/rules`. A check can't change the tabletop; an event can.

```sharp
> &TABLETOP`CHECK`MOVE Barrow=if(strmatch(%6,rubble),The rubble is loose. You would fall.)
> @token/move 3,3
```

Output:
```
[TABLETOP] Warning: The rubble is loose. You would fall.
```

## Hearing what happened

`` &TABLETOP`EVENT`<ACT> <map>=<code> ``

Runs after something happened, whoever did it. The code is commands, as [@trigger] runs them. The arguments are in [tabletop acts].

```sharp
> &TABLETOP`EVENT`MOVE Barrow=@if strmatch(%6,rubble)=@pemit %#=Dust falls.
> @token/move 3,3
```

Output:
```
[TABLETOP] Done: Anna is at 3,3.
Dust falls.
```

## Buttons for a token

`` &TABLETOP`ACTION <map>=<code> ``

Gives the token someone has chosen on the World map its buttons. `%0` is the tabletop, `%1` the token and `%#` who chose it. It returns a JSON list of objects:

- `label`: what the button says
- `command`: what it types for the player. `<token>` stands for the token's name, `<targets>` for the names of its targets
- `target`: 1 when the button needs a target
- `icon`, `tone`, `hint`: a map icon, a colour, and what it does

```sharp
> &TABLETOP`ACTION Barrow=[lit([{"label":"Taunt","command":"say Come here, <targets>!","target":1}])]
```

## What each act tells

A check and an event get `%0` the act, `%1` the tabletop, `%2` the token, and then:

- `move`: `%3` from and `%4` to, as `<x>,<y>`, `%5` the cost, `%6` the terrain type there
- `add`: `%3` the place
- `remove`: nothing more
- `door`: `%3` `open` or `closed`, `%4` the place, `%5` the side
- `target`: `%3` the numbers of the targets
- `start`: turns begin; there is no token
- `end-turn`: `%3` the round

Two more only happen, and no check is asked:

- `turn`: a token's turn begins; `%3` is the round
- `stop`: the turns are over; there is no token

The act is the last part of the attribute's name, such as `` TABLETOP`EVENT`END-TURN ``.
