<!-- help-article
{
  "corpus": "help",
  "id": "tabletop-functions",
  "lookup": "tabletop functions",
  "since": "unreleased",
  "aliases": [],
  "listedIn": ["function list objects"],
  "sections": [
    {"id": "tabletops", "heading": "tabletops()", "lookup": "tabletops()", "aliases": []},
    {"id": "tabletop-function", "heading": "tabletop()", "lookup": "tabletop()", "aliases": []},
    {"id": "tabletoken", "heading": "tabletoken()", "lookup": "tabletoken()", "aliases": []},
    {"id": "tabletoken-json", "heading": "A token as JSON", "lookup": "tabletoken json", "aliases": []},
    {"id": "tabletopdistance", "heading": "tabletopdistance(), tabletopnear() and tabletopsees()", "lookup": "tabletopdistance()", "aliases": ["tabletopnear()", "tabletopsees()"]},
    {"id": "tabletopdraw", "heading": "tabletopdraw()", "lookup": "tabletopdraw()", "aliases": []}
  ]
}
-->
# Tabletop Functions

These functions read a [@tabletop]. Softcode changes one with the commands, [@tabletop] and [@token].

- [tabletops()]: the numbers of the tabletops on a map, or of a character
- [tabletop()]: whose turn it is, the tokens, and the rest about a tabletop
- [tabletoken()]: where a token is, how far it can go, whom it targets
- [tabletoken json]: all about a token in one read
- [tabletopdistance()]: how far apart two tokens are, which are near, and who sees whom
- [tabletopdraw()]: the map drawn with letters

A tabletop is given by its number. Left empty, it is the newest the object that asks runs or has a token on. A token is given by its number or its name.

Each function answers for the object that asks: a token hidden from it is not there, and a tabletop it may not look at is `#-1 NO SUCH TABLETOP`. Without its package, `tabletops()` is empty and the others return the same.

See Also: [tabletop rules], [world functions]

## tabletops()

`tabletops([<object>])`

The numbers of the tabletops on a map, or of those a character runs or has a token on, the newest first. Without an object, of every tabletop you may look at.

```sharp
> think tabletops(Barrow)
```

Output:
```
5
```

## tabletop()

`tabletop(<tabletop>[, <field>])`

One thing about a tabletop. Without a field it is the name.

- `id`, `name`, `map`, `level`, `reality`, `storyteller`
- `round`: 0 while nobody takes turns
- `turn`: the number of the token whose turn it is
- `order`: the tokens in turn order
- `tokens`: every token you see
- `system`: the package whose rules it uses
- `runs`: 1 when you run it

```sharp
> think tabletop(5,round) [tabletop(5,turn)] [tabletop(5,order)]
```

Output:
```
1 1 1 2 3
```

## tabletoken()

`tabletoken(<tabletop>, <token>[, <field>])`

One thing about a token.

- `id`, `name`, `size`, `hidden`
- `character`: whose it is; nothing for a foe
- `place`: `<x>,<y>`; also `x` and `y`
- `land`: the terrain type it stands on
- `speed`: how far it goes in a turn, `moved` what it has spent, `left` what remains
- `order`: its number in the turn order
- `targets`: the numbers of its targets
- `conditions`: those the storyteller gave it, with `|` between them

```sharp
> think tabletoken(5,Ghoul,place) [tabletoken(5,Ghoul,speed)]
```

Output:
```
5,2 4
```

## A token as JSON

`tabletoken(<tabletop>, <token>)`

Without a field you get all of it as a JSON object, with the bars and conditions the game system adds. Read it with [json_query()].

```sharp
> think json_query(tabletoken(5,Ghoul),extract,$.bars%[0%].value)
```

Output:
```
9
```

## tabletopdistance(), tabletopnear() and tabletopsees()

`tabletopdistance(<tabletop>, <token>, <token>)`<br>
`tabletopnear(<tabletop>, <token>, <squares>)`<br>
`tabletopsees(<tabletop>, <token>, <token>)`

`tabletopdistance()` is how many squares apart two tokens are, whatever is between them. Corner steps count as the rules have them. `tabletopnear()` lists the other tokens within that many squares, the nearest first. `tabletopsees()` is 1 when the first token sees the second, past walls and shut doors.

```sharp
> think tabletopdistance(5,Anna,Ghoul) [tabletopsees(5,Anna,Ghoul)]
> think tabletopnear(5,Ghoul,3)
```

Output:
```
5 0
3
```

## tabletopdraw()

`tabletopdraw(<tabletop>[, <token or place>[, <radius>]])`

Draws the map round a token, or round a place given as `<x>,<y>`, as you see it. The radius is 0 to 12 squares, 8 when left out. A number is a token, `|` and `--` are walls, `+` is a shut door, `'` an open one, and `S` a secret one, for the storyteller. Squares you don't see are blank.

```sharp
> think tabletopdraw(5,4%,2,2)
```

Output:
```
.  .| .  .  3
.  R| R  .  .
.  .+ .  2  .
.  .| .  .  .
.  .| .  .  .

. floor   R rubble
```
