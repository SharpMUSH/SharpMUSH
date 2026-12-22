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
    {"id": "place-fields", "heading": "Fields of a place", "lookup": "world fields", "since": "unreleased", "aliases": []},
    {"id": "worldrow", "heading": "worldrow()", "lookup": "worldrow()", "since": "unreleased", "aliases": []},
    {"id": "worldway", "heading": "worldway()", "lookup": "worldway()", "since": "0.9.0", "aliases": []},
    {"id": "worlddraw", "heading": "worlddraw()", "lookup": "worlddraw()", "since": "0.9.0", "aliases": []},
    {"id": "worlddraw-fields", "heading": "worlddraw() with a field", "lookup": "worlddraw fields", "since": "unreleased", "aliases": []},
    {"id": "drawing-maps", "heading": "Drawing maps in depth", "lookup": "drawing maps", "since": "unreleased", "aliases": ["3d maps"]},
    {"id": "drawing-heights", "heading": "Drawing heights", "lookup": "drawing heights", "since": "unreleased", "aliases": []},
    {"id": "drawing-blocks", "heading": "Drawing a map as blocks", "lookup": "drawing blocks", "since": "unreleased", "aliases": []},
    {"id": "drawing-tiles", "heading": "Drawing a map in pictures", "lookup": "drawing tiles", "since": "unreleased", "aliases": []},
    {"id": "worldroom", "heading": "worldroom()", "lookup": "worldroom()", "since": "0.9.0", "aliases": []},
    {"id": "worldplace", "heading": "worldplace()", "lookup": "worldplace()", "since": "0.9.0", "aliases": []}
  ]
}
-->
# World Functions

These functions read the places of a world map kept by [@world]. A place is given as x, y and z, and an empty z is 0. A map that is not a world map gives `#-1 NOT A WORLD MAP`, and a place outside the map gives `#-1 BAD PLACE`.

A place whose data hides it reads as bare terrain to anyone who may not examine the map. They see no name, data or room, and only the `render` and `info` keys of its data.

- [worldmap()]: a map's space, sides, ways, levels and painted box
- [worldcell()]: a place's terrain, name, data or id
- [world fields]: what can be read of a place
- [worldrow()]: a field of each place in a row, in one read
- [worldway()]: whether a mover can go one way out of a place
- [worlddraw()]: the places around one, drawn as text, or a field of each
- [drawing maps]: seen from above, from the side, as blocks and in first person
- [worldroom()]: the room on a place, lending one if it has none
- [worldplace()]: the place a room stands on

## worldmap()

`worldmap(<map>[, <field>])`

Returns one field describing a world map:

- `space`: `square`, `hex`, `pointy-hex` or `graph` (the default)
- `sides`: the sides of its places, by letter, separated by spaces. Empty on a graph map
- `ways`: the directions [worldway()] takes on this map: the sides, then the corner steps. On a graph map, the name of every way out of any place
- `names`: on a graph map, every name each of those ways goes by, with `|` between ways
- `levels`: the levels painted, lowest first
- `box`: the painted area as `<left> <bottom> <right> <top>`. Empty before anything is painted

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

`worldcell(<map>, <x>, <y>[, <z>[, <field>]])`

Returns one field of a place: any of the [world fields], `type` when left out, or one of these:

- `data`: the JSON [@world data] keeps there
- `permanent`: 1 when the room on it was placed there to stay, else 0
- `ways`: the ways out of it that [worldway()] takes. On a graph map, its own ways, by name

Any other field is `#-1 BAD FIELD`.

```sharp
> think worldcell(Wilds, 4, 4)/[worldcell(Wilds, 4, 4, , name)]
```

Output: forest/Old Oak

## Fields of a place

[worldcell()], [worldrow()] and [worlddraw()] take these:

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
- `walls`: its sides that are not open, as `<side>:<state>` with spaces between. The state is `wall`, `oneway` or `lock`, as [worldway()] gives it. Terrain is not counted
- `level`: its level

## worldrow()

`worldrow(<map>, <x>, <y>, <z>, <width>[, <field>[, <osep>]])`

Returns one field of each of `<width>` places, from a place eastward (x + 1 each time). `<width>` is at most 100. `<field>` is one of the [world fields], `type` when left out. `<osep>` goes between the places: `|` when left out, nothing when empty.

A place with nothing painted is an empty element, so the first element is always `<x>`, the second `<x>` + 1, and so on. For `char` it is a space, so a drawing keeps its columns with an empty `<osep>`.

`<z>` can be a range of levels, `<low>:<high>`, at most 100 of them. Each place is then the highest one painted in the range, as seen from above, and `level` gives its height. An empty `<z>` is level 0. A range that is wider or not one gives `#-1 BAD LEVELS`.

The row is read at once, so it is much faster than a `worldcell()` for each place. For a square of places, `worlddraw()` with a field is faster still.

```sharp
> think worldrow(Wilds, 8, 4, 0, 4)
> think worldrow(Wilds, 3, 4, 0, 3, walls)
> think worldrow(Wilds, 7, 4, 0, 3, char, )
```

Output:
```
forest|forest||
|n:wall|
OOO
```

## worldway()

`worldway(<map>, <x>, <y>, <z>, <direction>[, <field>[, <mover>]])`

Returns one field of the way out of a place in `<direction>`: a side or corner step [worldmap()] lists, or on a graph map a way's name (see [@world link]). Any other gives `#-1 BAD DIRECTION`. The fields:

- `state`: how a mover fares (the default)
- `reason`: why, when the way is not open
- `to`: the place it leads to, as `x,y,z`. Empty when there is no such way

The state is `open`, `oneway` (open this way but not back), `lock` (a locked side or a terrain lock; see [@world lock]), `closed` (into a closed terrain type), `wall` (a wall, or a one-way side the wrong way round) or `none` (nothing painted there, or no such way). A corner step (a square map's diagonals, a hex map's `e` and `w`) is as good as the better of its two routes round the corner.

With a `<mover>`, each lock on the way is tested against them, with the map as the locked object. A lock they pass gives `open`, and one they fail gives `lock` with its reason. To name someone else, you must be able to examine the map.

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

`worlddraw(<map>, <x>, <y>[, <z>[, <radius>[, <mark>[, <field>[, <osep>]]]]])`

Draws the places within `<radius>` steps of a place as text, one character each, with north at the top and one row per line. `<radius>` is 3 by default and at most 20. A place shows its type's ``MAP`LEGEND`<type>`CHAR``; without one, its icon if that is one or two characters; otherwise the first letter of its label. A place with nothing painted is a space. `<mark>`, if given, is drawn at the centre. With a `<field>`, it gives lists instead: see [worlddraw fields].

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

## worlddraw() with a field

`worlddraw(<map>, <x>, <y>, <z>, <radius>, <mark>, <field>[, <osep>])`

Returns one of the [world fields] of every place [worlddraw()] would draw, read at once. Each line is a row of places as [worldrow()] gives one, north first, with `<osep>` between them: `|` when left out. With `%r` for `<osep>`, the result is one list with a place on each line.

Lines and elements match the map on a hex map too. A hex place more than `<radius>` steps away is an empty element.

`<z>` can be a range of levels, seen from above, as for [worldrow()]. This holds without a `<field>` as well.

```sharp
> think worlddraw(Wilds, 9, 9, 0, 1, , type)
```

Output:
```
||
forest|forest|
forest|forest|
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

In first person: `walls` says which sides of a place are shut. One `worlddraw()` of `walls` and one of `type` hold all a view down a corridor needs: the places ahead, and for each whether there is a wall to the left, to the right and in front.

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

From the side: one row on each level, highest first.

```sharp
> think iter(2 1 0, worldrow(Hill, 0, 2, %i0, 7, char, ), , %r)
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

`worldplace(<room>[, <field>])`

Returns where a room is on a world map, or nothing when it is on none:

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
