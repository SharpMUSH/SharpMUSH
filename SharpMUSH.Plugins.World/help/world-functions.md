<!-- help-article
{
  "corpus": "help",
  "id": "world-functions",
  "lookup": "world functions",
  "aliases": [],
  "listedIn": ["function list objects"],
  "sections": [
    {"id": "worldmap", "heading": "worldmap()", "lookup": "worldmap()", "since": "0.9.0", "aliases": []},
    {"id": "worldcell", "heading": "worldcell()", "lookup": "worldcell()", "since": "0.9.0", "aliases": []},
    {"id": "place-fields", "heading": "Fields of a place", "lookup": "world fields", "since": "1.3.0", "aliases": []},
    {"id": "world-output", "heading": "Several fields and delimiters", "lookup": "world output", "since": "1.3.0", "aliases": []},
    {"id": "world-json", "heading": "World maps as JSON", "lookup": "world json", "since": "1.3.0", "aliases": []},
    {"id": "worldrow", "heading": "worldrow()", "lookup": "worldrow()", "since": "1.3.0", "aliases": []},
    {"id": "worldrows", "heading": "worldrows()", "lookup": "worldrows()", "since": "1.3.0", "aliases": []},
    {"id": "world-layers", "heading": "Levels as layers", "lookup": "world layers", "since": "1.3.0", "aliases": ["map layers"]},
    {"id": "worldway", "heading": "worldway()", "lookup": "worldway()", "since": "0.9.0", "aliases": []},
    {"id": "worlddraw", "heading": "worlddraw()", "lookup": "worlddraw()", "since": "0.9.0", "aliases": []},
    {"id": "worlddraw-fields", "heading": "worlddraw() with fields", "lookup": "worlddraw fields", "since": "1.3.0", "aliases": []},
    {"id": "drawing-maps", "heading": "Drawing maps in depth", "lookup": "drawing maps", "since": "1.3.0", "aliases": ["3d maps"]},
    {"id": "drawing-heights", "heading": "Drawing heights", "lookup": "drawing heights", "since": "1.3.0", "aliases": []},
    {"id": "drawing-blocks", "heading": "Drawing a map as blocks", "lookup": "drawing blocks", "since": "1.3.0", "aliases": []},
    {"id": "drawing-tiles", "heading": "Drawing a map in pictures", "lookup": "drawing tiles", "since": "1.3.0", "aliases": []},
    {"id": "worldroom", "heading": "worldroom()", "lookup": "worldroom()", "since": "0.9.0", "aliases": []},
    {"id": "worldplace", "heading": "worldplace()", "lookup": "worldplace()", "since": "0.9.0", "aliases": []}
  ]
}
-->
# World Functions

These functions read the places of a world map kept by [@world]. A place is given as x, y and z, and an empty z is 0. A map that is not a world map gives `#-1 NOT A WORLD MAP`, and a place outside the map gives `#-1 BAD PLACE`. A map that differs between realities is named with one as `<map>/<reality>` (see [world realities]).

A place whose data hides it reads as bare terrain to anyone who may not examine the map. They see no name, data or room, and only the `render` and `info` keys of its data.

- [worldmap()]: a map's space, sides, ways, levels and painted box
- [worldcell()]: a place's terrain, name, data or id
- [world fields]: what can be read of a place
- [world output]: several fields in one call, and delimiters
- [world json]: the same fields as JSON
- [worldrow()]: the fields of each place in a row, in one read
- [worldrows()]: a rectangle of places, to copy or save it
- [world layers]: every level on its own, and the separator between them
- [worldway()]: whether a mover can go one way out of a place
- [worlddraw()]: the places around one, drawn as text, or the fields of each
- [drawing maps]: seen from above, from the side, as blocks and in first person
- [worldroom()]: the room on a place, lending one if it has none
- [worldplace()]: the place a room stands on
- [worldsight()] and [worldline()]: what can be seen from a place
- [worldexplored()]: which places a character has seen

## worldmap()

`worldmap(<map>[, <fields>[, <osep>[, <viewer>]]])`

Returns what `<fields>` names of a world map. Name several as in [world output], or `json` as in [world json]:

- `space`: `square`, `hex`, `pointy-hex` or `graph` (the default)
- `sides`: the sides of its places, by letter, separated by spaces. Empty on a graph map
- `ways`: the directions [worldway()] takes on this map: the sides, then the corner steps. On a graph map, the name of every way out of any place
- `names`: on a graph map, every name each of those ways goes by, with `|` between ways. Asked for with other fields, it needs another `<osep>`, or `json`
- `levels`: the levels painted, lowest first
- `box`: the painted area as `<left> <bottom> <right> <top>`. Empty before anything is painted
- `realities`: the realities `<viewer>` sees the map in, you by default (see [world realities]). Empty while reality is disabled
- `reality`: the one of them the map is drawn in for `<viewer>`

To name another `<viewer>`, you must be able to examine the map.

```sharp
> think worldmap(Steppe)/[worldmap(Steppe, sides)]
> think worldmap(Wilds, ways)
> think worldmap(Wilds, box)
```

Output:
```
hex/n ne se s sw nw u d
n e s w ne nw se sw u d
0 0 9 9
```

## worldcell()

`worldcell(<map>, <x>, <y>[, <z>[, <fields>[, <osep>]]])`

Returns the [world fields] of a place that `<fields>` names, `type` when left out. Name several as in [world output], or `json` as in [world json].

```sharp
> think worldcell(Wilds, 4, 4)/[worldcell(Wilds, 4, 4, , name)]
```

Output: forest/Old Oak

## Fields of a place

[worldcell()], [worldrow()] and [worlddraw()] take these. Any other is `#-1 BAD FIELD`, as is naming more fields than there are.

- `type`: its terrain type (the default). Empty when nothing is painted
- `label`: its type's label, from the map's legend
- `char`: the character [worlddraw()] draws it with. A space when nothing is painted
- `icon`: its own icon from its data's `render`, else its type's
- `tone`: its own tone, else its type's
- `image`: its own picture, from its data's `render`
- `name`: the name [@world place] gave it
- `closed`: 1 when its type is closed, else 0
- `reason`: why its type is closed
- `id`: an id that stays the same for that place, for a client's mapper
- `room`: the room on the place, lent or placed; reading it lends none
- `walls`: its sides that are not open, as `<side>:<state>` with spaces between. The state is `wall`, `door`, `oneway` or `lock` (see [@world wall]), or `secret` if you may examine the map. Terrain is not counted
- `level`: its level
- `x` and `y`: where it is, and `coords`: the same as `x,y,z`
- `sight`: how its type affects the view (see [world sight])
- `height`: how high its ground is, its own or its type's
- `tile`, `ground` and `decor`: see [@world paint details]
- `screens`: its sides that block the view. `panes`: its sides set with [@world sight], as `<side>:<clear or blocked>`
- `data`: the JSON [@world data] keeps there
- `permanent`: 1 when the room on it was placed there to stay, else 0
- `ways`: the ways out of it that [worldway()] takes. On a graph map, its own ways, by name

## Several fields and delimiters

[worldmap()], [worldcell()], [worldrow()], [worldway()], [worlddraw()] and [worldplace()] take one field or several, with spaces between. The word `json` among them gives [world json]; otherwise these go between the parts:

- `<osep>` (`|` when left out) goes between the fields, or in [worldrow()] and [worlddraw()] between the places. In the others, given for one field that is a list, such as `ways`, it goes between its items
- `<fsep>` (`^` when left out) goes between the fields of each place in [worldrow()] and [worlddraw()]
- `<rsep>` (a new line when left out) goes between the rows of [worlddraw()]
- `<lsep>` goes between the levels of [world layers]

```sharp
> think worldcell(Wilds, 4, 4, , name type level)
> think worldrow(Wilds, 3, 4, 0, 3, type name)
> think worldmap(Wilds, ways, /)
```

Output:
```
Old Oak|forest|0
forest^|forest^Old Oak|forest^
n/e/s/w/ne/nw/se/sw/u/d
```

## World maps as JSON

With the word `json` among its fields, a function of [world output] gives JSON: an object for one thing, an array of places for a row, and an array of rows for a window. `json` alone gives every field, for a place those that describe it (not `ways`, `coords`, `sight`, `height`, `screens` or `panes`). A field with nothing to say has no key, a place with nothing painted in a row is `null`, and separators are not used. `closed` and `permanent` are true or false, `walls` is an object of side to state, and `box` one of `left`, `bottom`, `right` and `top`.

```sharp
> think worldcell(Wilds, 4, 4, 0, json name type walls)
> think worldrow(Wilds, 8, 4, 0, 3, json type x y)
> think json_query(worldcell(Wilds, 4, 4, 0, json), extract, $.walls.n)
```

Output:
```
{"name":"Old Oak","type":"forest","walls":{"n":"wall"}}
[{"type":"forest","x":8,"y":4},{"type":"forest","x":9,"y":4},null]
wall
```

## worldrow()

`worldrow(<map>, <x>, <y>, <z>, <width>[, <fields>[, <osep>[, <fsep>[, <lsep>]]]])`

Returns the [world fields] that `<fields>` names, `type` when left out, of each of `<width>` places, from a place eastward (x + 1 each time). `<width>` is at most 100. `<osep>` goes between the places: `|` when left out, nothing when empty. `<fsep>` goes between the fields of a place, as in [world output]. With `json` among the fields the result is an array: see [world json].

A place with nothing painted is an empty element, so the first element is always `<x>`, the second `<x>` + 1, and so on. For `char` it is a space, so a drawing keeps its columns with an empty `<osep>`.

`<z>` can be a range of levels, `<low>:<high>`, at most 100 of them. Each place is then the highest one painted in the range, as seen from above, and `level` gives its height. An empty `<z>` is level 0. A range that is wider or not one gives `#-1 BAD LEVELS`. With `<first>..<last>` each level is a row of its own: see [world layers].

The row is read at once, much faster than a `worldcell()` for each place. For a square, use [worlddraw fields].

```sharp
> think worldrow(Wilds, 8, 4, 0, 4)
> think worldrow(Wilds, 7, 4, 0, 3, char, )
```

Output:
```
forest|forest||
OOO
```

## worldrows()

`worldrows(<map>, <x>, <y>, <z>, <width>, <height>[, <what>])`

Returns the terrain of a rectangle of places, in the form that [@world paint rows] takes. Use it to copy land to another map, or to save land before you change it.

`<x>`, `<y>` is the northwest corner. The rectangle goes `<width>` places east and `<height>` places south, with at most 262144 places. An empty place is `-`, and so is a place you have not seen (see [world explored]).

`<what>` is `type` (the default), `height`, `tile`, `ground` or `decor`. The last four return that detail of each place, in the form that [@world paint details rows] takes, and `-` where none is set.

The result has no names, walls or data. With `<map>/<reality>`, it has only what is painted for that reality, and `-` for all other places.

A width or height that is below 1 or too large returns `#-1 BAD WIDTH`.

```sharp
> think worldrows(Wilds, 0, 4, 0, 5, 2)
> @world/paint/rows Steppe/20,4=[worldrows(Wilds, 0, 4, 0, 5, 2)]
```

Output:
```
g:grass w:water|3g2w/4gw
```

## Levels as layers

With `<first>..<last>` for `<z>`, [worldrow()] and [worlddraw()] read every level from `<first>` to `<last>` on its own, where `<low>:<high>` looks down through them and keeps the highest place. `0..5` gives level 0 first, and `5..0` level 5.

Each direction of the map then has its own separator:

- West to east: `<osep>`, `|` when left out
- North to south: `<rsep>` of [worlddraw()], a new line when left out
- Level to level: `<lsep>`, a new line in [worldrow()] and a blank line in [worlddraw()] when left out
- Within a place: `<fsep>`, `^` when left out

A level with nothing painted is still given, so a layer's position names its level. With `json` the layers are an array: `worlddraw()` gives layers of rows of places. At most 20000 places are read at once, all layers together. More give `#-1 BAD LEVELS`.

This is the map Hill of [drawing maps]:

```sharp
> think worldrow(Hill, 0, 2, 2..0, 7, char, )
> think worlddraw(Hill, 3, 2, 0..2, 1, , level, |, /, , ~)
> think worlddraw(Hill, 1, 2, 0..1, 0, , json type level)
```

Output:
```
   RR
  RRRR
GGGGGGG
0|0|0/0|0|0/0|0|0~1|1|1/1|1|1/1|1|1~||/|2|2/||
[[[{"type":"grass","level":0}]],[[null]]]
```

## worldway()

`worldway(<map>, <x>, <y>, <z>, <direction>[, <fields>[, <mover>[, <osep>]]])`

Returns what `<fields>` names of the way out of a place in `<direction>`: a side or corner step [worldmap()] lists, or on a graph map a way's name (see [@world link]). Any other gives `#-1 BAD DIRECTION`. Name several fields as in [world output], or `json` as in [world json]:

- `state`: how a mover fares (the default)
- `reason`: why, when the way is not open
- `to`: the place it leads to, as `x,y,z`. Empty when there is no such way

The state is `open`, `oneway` (open this way but not back), `lock` (a locked side or a terrain lock; see [@world lock]), `closed` (into a closed terrain type), `wall` (a wall, or a one-way side the wrong way round) or `none` (nothing painted there, or no such way). A corner step (a square map's diagonals, a hex map's `e` and `w`) is as good as the better of its two routes round the corner.

With a `<mover>`, each lock on the way is tested against them, with the map as the locked object. A lock they pass gives `open`, and one they fail gives `lock` with its reason. The way is the one in the realities they walk in (see [world reality walking]). To name someone else, you must be able to examine the map.

```sharp
> think worldway(Wilds, 4, 4, 0, n)/[worldway(Wilds, 4, 4, 0, n, reason)]
> &RANGER me=yes
> think worldway(Wilds, 2, 1, 0, n)/[worldway(Wilds, 2, 1, 0, n, state, me)]
```

Output:
```
wall/A fallen oak blocks the path.
lock/open
```

## worlddraw()

`worlddraw(<map>, <x>, <y>[, <z>[, <radius>[, <mark>[, <fields>[, <osep>[, <rsep>[, <fsep>[, <lsep>]]]]]]]])`

Draws the places within `<radius>` steps of a place as text, one character each, with north at the top and one row per line. `<radius>` is 3 by default and at most 20. A place shows its type's ``MAP`LEGEND`<type>`CHAR``; without one, its icon if that is one or two characters; otherwise the first letter of its label. A place with nothing painted is a space. `<mark>`, if given, is drawn at the centre. With `<fields>`, it gives lists or JSON instead: see [worlddraw fields].

A hex map draws its columns two characters apart, each half a row above the one to its left, so a row of places takes two lines. A pointy hex map draws one row per line, each row one character to the right of the row below it.

```sharp
> think worlddraw(Wilds, 1, 1, 0, 1, @)
> @world/paint Steppe/-2,-2:2,2=grass
> think worlddraw(Steppe, 0, 0, 0, 1, @)
```

Output:
```
OOO
O@O
OOO
Painted 25 places as grass.
  G
G   G
  @
G   G
  G
```

## worlddraw() with fields

`worlddraw(<map>, <x>, <y>, <z>, <radius>, <mark>, <fields>[, <osep>[, <rsep>[, <fsep>[, <lsep>]]]])`

Returns the [world fields] that `<fields>` names of every place [worlddraw()] would draw, read at once. Each row is as [worldrow()] gives one, north first, and [world output] says where the separators go. With `%r` for `<osep>`, the result is one list with a place on each line.

`<mark>` takes the place of the centre. In [world json] the centre keeps its fields and has the mark under `mark`.

On a hex map, a place more than `<radius>` steps away is an empty element.

`<z>` can be a range of levels, seen from above, as for [worldrow()], or `<first>..<last>` for [world layers]. Both hold without `<fields>` as well.

```sharp
> think worlddraw(Wilds, 9, 9, 0, 1, , type)
> think worlddraw(Wilds, 8, 8, 0, 1, , type level, %b, /, :)
> think worlddraw(Wilds, 9, 9, 0, 1, @, json type)
```

Output:
```
||
forest|forest|
forest|forest|
forest:0 forest:0 forest:0/forest:0 forest:0 forest:0/forest:0 forest:0 forest:0
[[null,null,null],[{"type":"forest"},{"type":"forest","mark":"@"},null],[{"type":"forest"},{"type":"forest"},null]]
```

## Drawing maps in depth

A map's levels give it height. On the map Hill, level 0 is grass, and rock is painted over part of it on levels 1 and 2:

```sharp
> @create Hill
> @world/create Hill
> @world/paint Hill/0,0:6,4=grass
> @world/paint Hill/2,1,1:5,3=rock
> @world/paint Hill/3,2,2:4,2=rock
```

Output:
```
Hill is now a world map.
Painted 35 places as grass.
Painted 12 places as rock.
Painted 2 places as rock.
```

- From above and from the side: [drawing heights]
- As blocks, seen from the south: [drawing blocks]
- As picture tiles, with text for clients that show none: [drawing tiles]

In first person: `walls` says which sides of a place are shut. One `worlddraw()` of `type walls` holds all a view down a corridor needs: the places ahead, and for each whether there is a wall to the left, to the right and in front.

## Drawing heights

These draw the map Hill of [drawing maps].

From above: a range of levels gives the highest place of each column, and `level` its height. The same read of `type` lines up with it, so a drawing can take each place's tile from one list and its height from the other.

```sharp
> think iter(4 3 2 1 0, worldrow(Hill, 0, %i0, 0:2, 7, level, ), , %r)
```

Output:
```
0000000
0011110
0012210
0011110
0000000
```

From the side: each level is a row of its own, highest first. See [world layers].

```sharp
> think worldrow(Hill, 0, 2, 2..0, 7, char, )
```

Output:
```
   RR
  RRRR
GGGGGGG
```

## Drawing a map as blocks

This draws the map Hill of [drawing maps] from the south and above. Each place is its character, raised a line for each level, with `:` for the side of the block under it.

It works a column at a time, from the back row to the front. A nearer block covers all that is behind it from its own top down, so each step keeps the top of the column and writes the block below it.

```sharp
> &READ Hill=iter(4 3 2 1 0, worldrow(me, 0, %i0, 0:2, 7, %0, %r), , %r)
> &BLOCK Hill=[setq(level, elements(%q<levels>, %1, %r))][setq(column, [left(%q<column>, sub(add(%0, 2), %q<level>))][elements(%q<chars>, %1, %r)][repeat(:, %q<level>)])]
> &COLUMN Hill=[setq(column, space(2))][null(iter(lnum(5), u(BLOCK, %i0, add(mul(%i0, 7), %0))))]%q<column>
> &BLOCKS Hill=[setq(levels, u(READ, level))][setq(chars, u(READ, char))][setq(columns, iter(lnum(1, 7), u(COLUMN, %i0), , |))][iter(lnum(2, 6), iter(%q<columns>, mid(%i0, %i1, 1), |, [null()]), , %r)]
> think u(Hill/BLOCKS)
```

Output:
```
Hill/READ - Set.
Hill/BLOCK - Set.
Hill/COLUMN - Set.
Hill/BLOCKS - Set.
GGRRRRG
GGR::RG
GGRRRRG
GG::::G
GGGGGGG
```

## Drawing a map in pictures

This draws the map Hill of [drawing maps] as a picture for each place, named for its terrain type (`grass.png`, `rock.png`). A client that shows no pictures gets the text map instead.

```sharp
> &TILE Hill=if(%0, image(%0.png, %0 %1, 32, 32), %b)
> &TILES Hill=iter(worlddraw(me, 3, 2, 0:2, 2, , type), iter(%i0, u(TILE, %i0, inum(0)), |, [null()]), %r, %r)
> think ifpicture(u(Hill/TILES), worlddraw(Hill, 3, 2, 0:2, 2))
```

Output:
```
Hill/TILE - Set.
Hill/TILES - Set.
GGGGG
GRRRR
GRRRR
GRRRR
GGGGG
```

In the web portal the tiles meet on every side when they are at least as tall as a line of text, about 26 pixels. Tiles keep their size on a phone, where text is drawn smaller, so give the map lines of its own there rather than a column beside text. The object that draws them must be allowed to use `image()`. Drawing a picture takes far longer than reading its place, so a map shown often is best kept small: 9 by 9 (a radius of 4) is a good minimap.

## worldroom()

- `worldroom(<map>, <x>, <y>[, <z>])`
- `worldroom(<map>, <x>,<y>,<z>)`

Returns the room on a place: the one placed there with [@world room], or else the one lent to it. If it has neither, a room is lent to it now (see [@world sweep]). The second form takes the place as one argument, as [worldway()] gives it with `to`. A place with nothing painted gives `#-1 NOTHING THERE`. You must control the map.

Because it can change the game, it gives `#-1 FUNCTION DISABLED` where side-effect functions are turned off, and needs the SIDEFX flag where they need it.

```sharp
> think name(worldroom(Wilds, 4, 4))
```

Output: Old Oak

## worldplace()

`worldplace(<room>[, <fields>[, <osep>]])`

Returns where a room is on a world map, or nothing when it is on none (`null` as JSON). Name several fields as in [world output], or `json` as in [world json]:

- `coords`: the place, as `x,y,z` (the default)
- `x`, `y` or `z`: one of them
- `map`: the map
- `id`: the place's id, as `` MAP`PLACE `` holds it
- `permanent`: 1 when the room was placed there to stay, else 0

You must be able to examine the room, unless you are in it. Anything but a room gives `#-1 NOT A ROOM`.

```sharp
> think worldplace(here)
```

Output: 4,4,0
