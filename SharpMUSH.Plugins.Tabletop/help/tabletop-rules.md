<!-- help-article
{
  "corpus": "help",
  "id": "tabletop-rules",
  "lookup": "tabletop rules",
  "since": "unreleased",
  "aliases": ["@tabletop/rules"],
  "listedIn": ["commands with @"],
  "sections": [
    {"id": "tabletop-system", "heading": "Speed, costs and order", "lookup": "tabletop system", "aliases": ["TABLETOP`SYSTEM"]},
    {"id": "tabletop-sheet", "heading": "Bars from a sheet", "lookup": "tabletop sheet", "aliases": ["@tabletop/refresh"]},
    {"id": "tabletop-offers", "heading": "Bars and conditions on offer", "lookup": "tabletop offers", "aliases": ["TABLETOP`SYSTEM`BARS", "TABLETOP`SYSTEM`CONDITIONS", "tabletop bars", "tabletop conditions"]},
    {"id": "tabletop-check", "heading": "Refusing what a player does", "lookup": "tabletop check", "aliases": ["TABLETOP`CHECK"]},
    {"id": "tabletop-event", "heading": "Hearing what happened", "lookup": "tabletop event", "aliases": ["TABLETOP`EVENT"]},
    {"id": "tabletop-action", "heading": "Buttons for a token", "lookup": "tabletop action", "aliases": ["TABLETOP`ACTION"]},
    {"id": "tabletop-details", "heading": "What each act tells", "lookup": "tabletop acts", "aliases": []}
  ]
}
-->
# Tabletop Rules

`@tabletop/rules <tabletop>`

A tabletop knows walls, doors, turns and sight. All else is softcode, asked in this order until one answers:

1. attributes on the stage's map, such as `` TABLETOP`CHECK`MOVE ``, for that map alone
2. attributes of the same names on the tabletop's house rules: an object chosen with `+tabletop/set <tabletop>/rules=<object>`, for every stage of it
3. packages, for every tabletop, through the slots `tabletop/system`, `check`, `event`, `action`, `bars` and `conditions` ([@package slots])

- [tabletop system]: speed, the cost of land, corner steps, turn order, sight
- [tabletop sheet]: a token's bars and conditions, from a character's sheet
- [tabletop offers]: which bars and conditions there are to give
- [tabletop check]: refuse a move, a target or a door
- [tabletop event]: act when something happened, such as a trap
- [tabletop action]: give a token buttons, such as an attack
- [tabletop acts]: the values code reads by name, such as `%<token>`

Code runs as the object that holds it, with `%#` the player. `/rules` shows whose rules there are, and what went wrong lately.

See Also: [@tabletop], [tabletop functions], [@package slots]

## Speed, costs and order

`` &MAP`LEGEND`<TYPE>`COST <map>=<number> ``<br>
`` &TABLETOP`SYSTEM`<QUESTION> <map>=<code> ``

What a square of a type of land costs to enter is a number in the map's legend. The other questions are answered by code that reads `%<stage>`, `%<token>` and the rest of [tabletop acts]. A package reads the question from `%<act>`.

- `SPEED`: how far a token goes in a turn. 6 when nothing answers
- `COST`: what a square of the type `%<land>` costs. 1
- `DIAGONAL`: `one`, a corner step costs as much as any other; `alternate`, every second one costs two; `none`, there are none. `one`
- `ORDER`: a token's place in the turn order. 1d20
- `SIGHT`: how many squares far a token sees. The stage's `range`
- `TOKEN`: its bars and conditions (see [tabletop sheet])
- `BARS` and `CONDITIONS`: those on offer (see [tabletop offers])

An empty answer leaves the question to the next to be asked. Answers but the order are kept for ten seconds: `@tabletop/refresh <tabletop>` asks again at once.

```sharp
> &MAP`LEGEND`RUBBLE`COST Barrow=2
> &TABLETOP`SYSTEM`SPEED Barrow=if(strmatch(tabletop(%<token>),Ghoul*),4)
```

## Bars from a sheet

`` &TABLETOP`SYSTEM`TOKEN <map>=<code> ``<br>
`@tabletop/refresh <tabletop or character>`

Returns a JSON object about the token `%<token>`, with any of these:

- `bars`: a list of `{"name", "value", "max"}`, and whatever else [tabletop offers] has for one
- `conditions`: a list of names, or of objects as in [tabletop offers]
- `size`: how many squares wide the token is
- `picture`: the address of its picture. `cutout`: 1 lets it stand out of the ring. `scale`: its size in percent

A bar the storyteller gives with `+tabletop/bar` counts before one with the same name.

`@tabletop/refresh` tells the tabletops that something changed, so that everyone sees it at once: a character's sheet, or all of a tabletop. A sheet package runs it after damage.

```sharp
> &FOE`OGRE Barrow={"size":2,"bars":[{"name":"HP","value":30,"max":30}]}
> &TABLETOP`SYSTEM`TOKEN Barrow=v(FOE`[first(tabletop(%<token>))])
> @tabletop/refresh 5
```

Output:
```
[TABLETOP] Done: The rules of Thursday are asked again.
```

## Bars and conditions on offer

`` &TABLETOP`SYSTEM`BARS <map>=<JSON list> ``<br>
`` &TABLETOP`SYSTEM`CONDITIONS <map>=<JSON list> ``

Which bars, such as hit points or stress, and which conditions the menus of a token offer. The tabletop has none of its own. Each entry is an object:

- `name`; and `tone`, a colour
- `command`: what changes it, in place of `+tabletop/bar` or `/condition`. `<token>` and `<address>` stand for the token. In a bar's, `<change>` is the amount, such as `-5`; in a condition's, `<state>` is 1 or 0
- a bar: `max` and `value`, 10 when left out; `steps`, the amounts of its buttons, `1 5`; and `new`, 1 to give it to every new token
- a condition: `icon`, a map icon or the address of a picture; and `hint`, what it means

Packages add theirs through the slots `tabletop/bars` and `tabletop/conditions`, where `%<rules>` is 1 when the game has a system. The tabletop package adds HP and common conditions to a game without one: `+config tabletop/bars=0` and `+config tabletop/conditions=0` turn them off.

```sharp
> &TABLETOP`SYSTEM`BARS Barrow=lit([{"name":"Stress","max":9,"value":0,"new":1}])
> &TABLETOP`SYSTEM`CONDITIONS Barrow=Vulnerable|Hidden
```

## Refusing what a player does

`` &TABLETOP`CHECK`<ACT> <map>=<code> ``

Runs before a `move`, a `door`, a `target` or an `end-turn`. It returns the reason to refuse it, which the player reads, or nothing to allow it. Nobody asks when a storyteller puts a token down, changes a door from afar, chooses targets or ends a turn.

When the code has an error, the act is refused and the storyteller sees the error in `+tabletop/rules`. A check can't change the tabletop; an event can.

```sharp
> &TABLETOP`CHECK`MOVE Barrow=if(strmatch(%<land>,rubble),You would fall.)
> +tabletop/move 3,3
```

Output:
```
[The Barrow] Warning: You would fall.
```

## Hearing what happened

`` &TABLETOP`EVENT`<ACT> <map>=<code> ``

Runs after something happened, whoever did it. The code is commands, as [@trigger] runs them. The acts and what each tells are in [tabletop acts].

```sharp
> &TABLETOP`EVENT`MOVE Barrow=@if strmatch(%<land>,rubble)=@pemit %#=Dust falls.
> +tabletop/move 3,3
```

Output:
```
[The Barrow] Anna is at 3,3.
Dust falls.
```

## Buttons for a token

`` &TABLETOP`ACTION <map>=<code> ``

Gives the token someone has chosen on the World map its buttons. `%<token>` is the token and `%#` who chose it. It returns a JSON list of objects:

- `label`: what the button says
- `command`: what it types for the player. `<token>` stands for the token's name, `<targets>` for the names of its targets, `<address>` and `<stage>` for the addresses of the token and its stage
- `target`: 1 when the button needs a target
- `icon`, `tone`, `hint`: a map icon, a colour, and what it does

```sharp
> &TABLETOP`ACTION Barrow=[lit([{"label":"Taunt","command":"say Come here, <targets>!","target":1}])]
```

## What each act tells

Code reads these by name, as in `%<token>`:

- `act`, the act or the question; `who`, whose doing it is
- `tabletop`, `stage` and `token`: full addresses, empty when it is about none
- `character`: whose token it is; `storyteller`: who runs the stage

An act adds its own:

- `move`: `from` and `to`, as `<x>,<y>`, `cost`, and the type of `land` there
- `door`: `state`, `open` or `closed`; `at`, the place; and `side`
- `target`: `targets`, the addresses
- `end-turn`: `round`

These only happen, and no check is asked:

- `place`, a token is put down: `from`, `to`, and `left`, the stage it left
- `add`: `to`. `remove` tells nothing more
- `turn`, a token's turn begins: `round`. `start` and `stop`, of all turns, tell nothing more
- `member`: `person` and `part`. About a stage, `part` is `member` or `none`. About the tabletop, no map hears of it

The act is the last part of the attribute's name: `` TABLETOP`EVENT`END-TURN ``.
