<!-- help-article
{
  "corpus": "help",
  "id": "tabletop-functions",
  "lookup": "tabletop functions",
  "since": "unreleased",
  "aliases": [],
  "listedIn": ["function list objects"],
  "sections": [
    {"id": "tabletops", "heading": "tabletops() and tabletopfind()", "lookup": "tabletops()", "aliases": ["tabletopfind()"]},
    {"id": "tabletop-function", "heading": "tabletop()", "lookup": "tabletop()", "aliases": []},
    {"id": "tabletop-token-keys", "heading": "The keys of a token", "lookup": "tabletop token keys", "aliases": []},
    {"id": "tabletopmembers", "heading": "tabletopmembers()", "lookup": "tabletopmembers()", "aliases": []},
    {"id": "tabletopstages", "heading": "tabletopstages() and tabletoptokens()", "lookup": "tabletopstages()", "aliases": ["tabletoptokens()"]},
    {"id": "tabletopdistance", "heading": "tabletopdistance(), tabletopnear() and tabletopsees()", "lookup": "tabletopdistance()", "aliases": ["tabletopnear()", "tabletopsees()"]},
    {"id": "tabletopdraw", "heading": "tabletopdraw()", "lookup": "tabletopdraw()", "aliases": []},
    {"id": "tabletopcreate", "heading": "tabletopcreate(), tabletopaddstage() and tabletopaddtoken()", "lookup": "tabletopcreate()", "aliases": ["tabletopaddstage()", "tabletopaddtoken()"]}
  ]
}
-->
# Tabletop Functions

These functions read a tabletop. They take addresses in numbers, `5` for a tabletop, `5/2` for a stage and `5/2/7` for a token, and return addresses in that form, so what one returns can go into the next.

- [tabletops()]: the tabletops, and `tabletopfind()`, the address of a name
- [tabletop()]: one value of a tabletop, a stage or a token
- [tabletopmembers()]: the people of a tabletop, or of a stage
- [tabletopstages()]: its stages, and `tabletoptokens()`, the tokens on one
- [tabletopdistance()]: how far apart tokens are, which are near, and who sees whom
- [tabletopdraw()]: a stage drawn with letters
- [tabletopcreate()]: make a tabletop, a stage or a token

**What you get** is what a reader may see: a hidden token is `#-1 NO SUCH TOKEN` to a player. The reader is the object whose code asks. Code of a wizard asks for `%#`, or for the person in the last argument, `<reader>`, which only wizards may give.

Without the `tabletop` package `tabletops()` returns nothing, and the others `#-1 NO SUCH TABLETOP`.

See Also: [@tabletop], [tabletop rules], [world functions]

## tabletops() and tabletopfind()

`tabletops([<person>[, <reader>]])`<br>
`tabletopfind(<within>, <name>[, <reader>])`

`tabletops()` lists the tabletops the reader may look at, the newest first, or those of them that `<person>` belongs to.

`tabletopfind()` turns what a player typed into an address. `<within>` is a stage, to find a token; a tabletop, to find a stage; or nothing, to find a tabletop. The name may be a number, or the beginning of a name when only one begins with it. On a stage, `me` is the reader's own token.

```sharp
> think tabletops(Mira) [tabletopfind(5,The Old Crypt)] [tabletopfind(5/1,gho)]
```

Output:
```
5 5/1 5/1/3
```

## tabletop()

`tabletop(<address>[, <key>[, <reader>]])`

One value. Without a key, the name. For the keys of a token see [tabletop token keys].

A tabletop has `name`, `address`, `storytellers`, `system` (the package whose rules it uses), `rules` (the object with its house rules), `open` and `runs`, 1 when the reader is a storyteller of it.

A stage has:

- `name`, `address`, `tabletop`, `map`, `level`, `reality`
- `storyteller`, and `people`, those who are on it
- `round`: 0 while nobody takes turns
- `turn`: the token whose turn it is
- `order`: the tokens in turn order
- `sight`, `range`, `open`, `scene`: its settings
- `bars` and `conditions`: the names of those on offer there, with `|` between them
- `undo`: 1 when the reader has something to take back (see [@tabletop undo])
- `runs`: 1 when the reader is a storyteller of it

```sharp
> think tabletop(5/1,round) [tabletop(tabletop(5/1,turn))]
```

Output:
```
1 Anna
```

## The keys of a token

`tabletop(<token>[, <key>[, <reader>]])`

- `name`, `address`, `stage`, `hidden`, `size`, `tone`, `picture`, `cutout`, `scale`
- `character`: whose it is; nothing for the storyteller's
- `yours`: 1 when the reader plays it
- `place`: `<x>,<y>`, and `land`, the type of land there
- `speed`: how far it goes in a turn, `moved` what it has spent, `left` what remains
- `range`: how many squares far it sees
- `order`: its place in the turn order
- `targets`: the addresses of its targets
- `bars`: the names of its bars, with `|` between them
- `bar/<name>`: how a bar stands, such as `7/12`
- `conditions`: with `|` between them
- `json`: all of it as a JSON object

```sharp
> think tabletop(5/1/3,place) [tabletop(5/1/3,bar/HP)]
```

Output:
```
3,1 7/12
```

## tabletopmembers()

`tabletopmembers(<tabletop or stage>[, <part>[, <reader>]])`

Lists the people of a tabletop, or the members of a stage, who may open it without a token there. `<part>` keeps those who are `storyteller`, `player` or `watcher`.

Who is on a stage at the moment is `tabletop(<stage>,people)`.

```sharp
> think iter(tabletopmembers(5,player),name(##),,%r)
```

Output:
```
Anna
Bob
```

## tabletopstages() and tabletoptokens()

`tabletopstages(<tabletop>[, <reader>])`<br>
`tabletoptokens(<stage>[, <character>[, <reader>]])`

The stages the reader may open, and the tokens they see on one, or those of one character.

```sharp
> think iter(tabletoptokens(5/1),tabletop(##),,|)
```

Output:
```
Anna|Bob|Ghoul
```

## tabletopdistance(), tabletopnear() and tabletopsees()

`tabletopdistance(<token or square>, <token or square>[, <reader>])`<br>
`tabletopnear(<token>, <squares>[, <reader>])`<br>
`tabletopsees(<token>, <token>[, <reader>])`

`tabletopdistance()` is how many squares apart two tokens of one stage are, whatever is between them. Corner steps count as the rules have them. A square is written `5/1/3%,1`. `tabletopnear()` lists the other tokens within that many squares, the nearest first. `tabletopsees()` is 1 when the first token sees the second, past walls and shut doors.

```sharp
> think tabletopdistance(5/1/1,5/1/3) [tabletopsees(5/1/1,5/1/3)]
> think tabletopnear(5/1/3,3)
```

Output:
```
3 0
5/1/2 5/1/1
```

## tabletopdraw()

`tabletopdraw(<stage>[, <token>[, <radius>[, <reader>]]])`

Draws the stage round a token, as the reader sees it. Without a token it is their own, or the first they see. The radius is 0 to 12 squares, 8 when left out. A number is a token, `|` and `--` are walls, `+` is a shut door, `'` an open one, and `S` a secret one, for the storyteller. Squares the reader doesn't see are blank.

```sharp
> think tabletopdraw(5/1,5/1/1,2)
```

Output:
```
.  .| .  .  3
.  R| R  .  .
.  1+ .  2  .
.  .| .  .  .
.  .| .  .  .

. floor   R rubble
```

## tabletopcreate(), tabletopaddstage() and tabletopaddtoken()

`tabletopcreate(<storyteller>, <name>)`<br>
`tabletopaddstage(<tabletop>, <storyteller>, <map>, <level>[/<reality>], <name>)`<br>
`tabletopaddtoken(<stage>, <who>, <character>, <x>, <y>[, <name>])`

For wizards. Each makes what the [@tabletop] command of that name makes, and returns its address, or `#-1` and the reason there is none. A token without a character needs a name.

```sharp
> think setr(crypt,tabletopaddstage(tabletopcreate(Mira,Friday),Mira,#50,0,Crypt))
> think tabletopaddtoken(%q<crypt>,Mira,,3,1,Ghoul)
```

Output:
```
6/1
6/1/1
```
