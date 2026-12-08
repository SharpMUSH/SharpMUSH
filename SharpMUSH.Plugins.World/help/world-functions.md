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
    {"id": "worldway", "heading": "worldway()", "lookup": "worldway()", "since": "0.9.0", "aliases": []},
    {"id": "worlddraw", "heading": "worlddraw()", "lookup": "worlddraw()", "since": "0.9.0", "aliases": []},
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
- [worldway()]: whether a mover can go one way out of a place
- [worlddraw()]: the places around one, drawn as text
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

Returns one field of a place:

- `type`: its terrain type (the default). Empty when nothing is painted there
- `label`: its type's label, from the map's legend
- `name`: the name [@world place] gave it
- `data`: the JSON [@world data] keeps there
- `closed`: 1 when its type is closed, else 0
- `reason`: why its type is closed
- `id`: an id that stays the same for that place, for a client's mapper
- `room`: the room on the place, lent or placed. Empty when there is none; reading this field does not lend one
- `permanent`: 1 when that room was placed there to stay, else 0
- `ways`: the ways out of it that [worldway()] takes. On a graph map, its own ways, by name

Any other field is `#-1 BAD FIELD`.

```sharp
> think worldcell(Wilds, 4, 4)/[worldcell(Wilds, 4, 4, , name)]
```

Output: forest/Old Oak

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

`worlddraw(<map>, <x>, <y>[, <z>[, <radius>[, <mark>]]])`

Draws the places within `<radius>` steps of a place as text, one character each, with north at the top and one row per line. `<radius>` is 3 by default and at most 20. A place shows its type's ``MAP`LEGEND`<type>`CHAR``; without one, its icon if that is one or two characters; otherwise the first letter of its label. A place with nothing painted is a space. `<mark>`, if given, is drawn at the centre.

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
