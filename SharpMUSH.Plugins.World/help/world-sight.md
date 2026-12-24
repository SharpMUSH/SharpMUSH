<!-- help-article
{
  "corpus": "help",
  "id": "world-sight",
  "lookup": "world sight",
  "since": "unreleased",
  "aliases": ["map sight", "line of sight", "map`sight"],
  "listedIn": ["@world"],
  "sections": [
    {"id": "terrain", "heading": "Terrain and sight", "lookup": "world sight terrain"},
    {"id": "heights", "heading": "High ground", "lookup": "world sight heights", "aliases": ["world heights"]},
    {"id": "sides", "heading": "Walls and sight", "lookup": "world sight walls"},
    {"id": "side", "heading": "Sight at one side", "lookup": "@world sight", "aliases": ["@world/sight"]},
    {"id": "realities", "heading": "Sight in each reality", "lookup": "world sight realities"},
    {"id": "worldsight", "heading": "worldsight()", "lookup": "worldsight()"},
    {"id": "worldline", "heading": "worldline()", "lookup": "worldline()"}
  ]
}
-->
# World Sight

A square or hex world map knows which places can be seen from which. Softcode asks it: who sees the signal fire, whether an archer has a clear shot, what to tell someone who climbs a hill.

Sight and walking are separate. A closed lake can be seen across, and a window lets sight through a wall that stops walkers. Until you set something, only walls and locked sides stop sight.

- [world sight terrain]: woods and buildings that hide what is behind them
- [world sight heights]: seeing over things from high ground
- [world sight walls]: whether walls and locked sides stop sight
- [@world sight]: a window, a curtain or a ward on one side
- [world sight realities]: seeing through walls in one reality
- [worldsight()]: the places seen from a place
- [worldline()]: whether one place sees another, and what is in the way

When one place sees another, it is seen from there too. Sight stays on one level of the map: a place never sees one above or below it.

In the portal, pick Edit map and choose a place. "Shade what cannot be seen from here" shows its view, with your planned changes to terrain types and sides counted. Walls draws windows and curtains on the map.

::: seealso
- [@world]
- [world functions]
- [world realities]
:::

## Terrain and sight

`` &MAP`LEGEND`<type>`SIGHT <map>=<clear, near or blocked> ``

- `clear`: seen, and seen past. This is what a type does when it has none
- `near`: seen, but nothing behind it is. Use it for woods: you see the edge, not the other side
- `blocked`: not seen from outside, and nothing behind it is. Someone inside sees only their own place

```sharp
> @world/paint Vale/0,0:8,2=grass
> @world/paint Vale/4,0:4,2=wood
> think worldline(Vale, 2 1, 6 1)
> &MAP`LEGEND`WOOD`SIGHT Vale=near
> think worldline(Vale, 2 1, 6 1)/[worldline(Vale, 2 1, 6 1, stop)]
```

Output of the lines with `think`:
```
1
0/4,1,0
```

The map's own legend counts, not that of a map it lies in.

## High ground

`` &MAP`LEGEND`<type>`HEIGHT <map>=<number> ``

How high a type's ground is, from -1000 to 1000. It is 0 when left out. People see from one above the ground they stand on, so:

- ground one higher than yours hides nothing behind it, and ground two higher does
- from high ground you see over lower woods and hills. A type that is `near` or `blocked` stops sight up to one above its ground
- walls stop sight at any height

```sharp
> @world/paint Vale/2,2=tower
> &MAP`LEGEND`TOWER`HEIGHT Vale=3
> think worldline(Vale, 2 1, 6 1)/[worldline(Vale, 2 2, 6 2)]
```

Output of the last line: 0/1

## Walls and sight

- `` &MAP`SIGHT`WALL <map>=<clear or blocked> ``: whether sight passes walls
- `` &MAP`SIGHT`LOCK <map>=<clear or blocked> ``: whether sight passes locked sides

Both are `blocked` when left out. Sight always passes open sides, and one-way sides from either end. Use `clear` for a map whose walls are cliffs or fences:

```sharp
> @world/wall Vale/1,1/e=wall,A garden wall.
> think worldline(Vale, 0 1, 2 1)
> &MAP`SIGHT`WALL Vale=clear
> think worldline(Vale, 0 1, 2 1)
```

Output of the lines with `think`:
```
0
1
```

## Sight at one side

`@world/sight <map>[/<reality>]/<x>,<y>[,<z>][:<x2>,<y2>]/<side>=[<clear or blocked>]`

Sets what sight does at one side, whatever stands there: a window in a wall, or a curtain across an open side. The place on the other side shares it. It stays when the wall is changed. With nothing after `=`, the map's rules decide again (see [world sight walls]). The sides are those [@world wall] takes, except up and down, and so is the box of places.

```sharp
> @world/sight Vale/1,1/e=clear
> think worldline(Vale, 0 1, 2 1)/[worldcell(Vale, 1, 1, 0, panes)]
> @world/sight Vale/1,1/e=
```

Output:
```
Sight now passes the east side of 1,1,0.
1/e:clear
The map's rules now decide sight at the east side of 1,1,0.
```

## Sight in each reality

Every setting here can differ in one reality, as in [world realities]. To let the umbra see through walls, and to put up a ward it cannot see through:

```sharp
> &MAP`REALITY`UMBRA`SIGHT`WALL Vale=clear
> @world/sight Vale/umbra/3,1/n=blocked
> think worldline(Vale, 0 1, 2 1)/[worldline(Vale/umbra, 0 1, 2 1)]
```

Output:
```
Vale/MAP`REALITY`UMBRA`SIGHT`WALL - Set.
Sight no longer passes the north side of 3,1,0 in umbra.
0/1
```

A side's own setting comes first: that of the reality, then the ordinary one. The rule for walls or locks is next, in the same order.

Give [worldsight()] and [worldline()] a `<viewer>` to use every reality the viewer sees the map in. A place is in sight when it is in any of them.

## worldsight()

`worldsight(<map>, <place>[, <radius>[, <fields>[, <osep>[, <fsep>[, <viewer>]]]]])`

Returns the painted places that can be seen from a place, itself among them, in rows from the north. `<place>` is `<x> <y>` or `<x> <y> <z>`, or a place as [worldplace()] gives it. `<radius>` is how far to look, 3 when left out and at most 20: steps on a hex map, a circle on a square one.

`<fields>` are any [world fields], `coords` when left out. `<osep>` goes between places and `<fsep>` between the fields of one, as in [world output]. `json` gives an array: see [world json].

```sharp
> think worldsight(Vale, 2 1, 1, x y type, %b, /)
```

Output:
```
2/2/tower 3/2/grass 2/1/grass 3/1/grass 1/0/grass 2/0/grass 3/0/grass
```

What a place sees also sees it, so this gives the players who can see a place, such as a signal fire:

```sharp
> &FUN`WATCHERS me=squish(iter(worldsight(%0, %1, 10, room, %b), lvplayers(%i0)))
> think u(me/FUN`WATCHERS, Vale, 2 1)
```

To name another `<viewer>`, you must be able to examine the map. A map that is not square or hex gives only the place itself.

## worldline()

`worldline(<map>, <from>, <to>[, <fields>[, <osep>[, <viewer>]]])`

Returns what `<fields>` names of the line between two places, each given as in [worldsight()]:

- `clear`: 1 when they see each other, else 0 (the default)
- `places`: the places the line crosses, after the first and up to the last, with spaces between
- `stop`: the first of them it does not get past or into. Empty when it is clear
- `distance`: how many steps apart they are

Name several fields as in [world output], or `json` as in [world json]. Use `places` for what a line runs through: a wall of fire, a beam. More than 100 steps give `#-1 TOO FAR`.

```sharp
> think worldline(Vale, 2 1, 6 1, clear stop distance)
> think worldline(Vale, 2 1, 6 1, places)
```

Output:
```
0|4,1,0|4
3,1,0 4,1,0 5,1,0 6,1,0
```
