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

On a square or hex world map, the server works out which places can be seen from any place. Softcode can use this, for example to find who can see a signal fire, or to check whether an archer has a clear shot.

Whether people can see across something is set apart from whether they can walk through it. By default, walls and locked sides block the view and nothing else does, so people can see across a lake they cannot walk over.

- [world sight terrain]: make woods and buildings block the view
- [world sight heights]: ground height, and seeing over lower land
- [world sight walls]: whether people can see through walls and locked sides
- [@world sight]: make a window or a curtain on one side
- [world sight realities]: different settings for one reality
- [worldsight()]: list the places that can be seen from a place
- [worldline()]: check whether one place can be seen from another, and what blocks the view

If one place can be seen from another, the reverse is true too. People only see places on their own level of the map.

In the portal, pick Edit map and choose a place. Tick "Shade what cannot be seen from here" to see the view from it, including changes you have planned to terrain types and sides. The icons over the map draw walls, windows and curtains.

::: seealso
- [@world]
- [world functions]
- [world realities]
:::

## Terrain and sight

`` &MAP`LEGEND`<type>`SIGHT <map>=<clear, near or blocked> ``

Sets how a terrain type affects the view:

- `clear`: it does not block the view. This is the default
- `near`: people can see it, but not what is behind it. Use it for woods, where people see the edge but not the other side
- `blocked`: people cannot see it or what is behind it. Someone standing in it sees only their own place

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

Set this on the map itself. The setting of a map around it does not apply.

## High ground

`` &MAP`LEGEND`<type>`HEIGHT <map>=<number> ``

Sets how high a type's ground is, from -1000 to 1000. The default is 0. A place can have a height of its own, under `render` in its data. A map with a tile set shows the heights: see [world tile heights].

People's eyes are 1 above the ground they stand on, so:

- ground 1 higher than yours does not block your view, and ground 2 higher does
- from high ground you can see over lower woods and hills. A type set to `near` or `blocked` blocks the view up to 1 above its ground
- walls block the view however high you stand

```sharp
> @world/paint Vale/2,2=tower
> &MAP`LEGEND`TOWER`HEIGHT Vale=3
> think worldline(Vale, 2 1, 6 1)/[worldline(Vale, 2 2, 6 2)]
```

Output of the last line: 0/1

The same view from a single high place, with its own height:

```sharp
> @world/data/merge Vale/2,1={"render":{"height":3}}
> think worldline(Vale, 2 1, 6 1)/[worldcell(Vale, 2, 1, 0, height)]
```

Output of the last line: 1/3

## Walls and sight

- `` &MAP`SIGHT`WALL <map>=<clear or blocked> ``: whether people can see through walls
- `` &MAP`SIGHT`LOCK <map>=<clear or blocked> ``: whether people can see through locked sides

The default for both is `blocked`. People can always see through open sides, and through one-way sides in both directions. If the walls of a map are fences, use `clear`:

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

Sets whether people can see through one side of a place. `clear` on a wall makes a window. `blocked` on an open side makes a curtain. The setting works in both directions, and stays if you change the wall later.

With nothing after `=`, removes the setting, so the map's own setting applies (see [world sight walls]). The sides and the box of places are written as for [@world wall], but up and down cannot be set.

```sharp
> @world/sight Vale/1,1/e=clear
> think worldline(Vale, 0 1, 2 1)/[worldcell(Vale, 1, 1, 0, panes)]
> @world/sight Vale/1,1/e=
```

Output:
```
People can now see through the east side of 1,1,0.
1/e:clear
The map's own setting now decides whether people can see through the east side of 1,1,0.
```

## Sight in each reality

Every setting here can be different in one reality, as in [world realities]. This example lets people in the umbra see through walls, except on one side:

```sharp
> &MAP`REALITY`UMBRA`SIGHT`WALL Vale=clear
> @world/sight Vale/umbra/3,1/n=blocked
> think worldline(Vale, 0 1, 2 1)/[worldline(Vale/umbra, 0 1, 2 1)]
```

Output:
```
Vale/MAP`REALITY`UMBRA`SIGHT`WALL - Set.
People can no longer see through the north side of 3,1,0 in umbra.
0/1
```

The first of these that is set decides:

1. the side's setting for the reality
2. the side's setting for every reality
3. the wall or lock setting for the reality
4. the wall or lock setting for every reality

With a `<viewer>`, [worldsight()] and [worldline()] check every reality in which the viewer sees the map. A place counts as seen if it can be seen in at least one of them.

## worldsight()

`worldsight(<map>, <place>[, <radius>[, <fields>[, <osep>[, <fsep>[, <viewer>]]]]])`

Returns the painted places that can be seen from a place, including the place itself. They are listed row by row, starting in the north. `<place>` is `<x> <y>` or `<x> <y> <z>`, or a place as [worldplace()] gives it. `<radius>` is how far to look: 3 by default, at most 20.

`<fields>` are any [world fields], `coords` by default. `<osep>` separates the places and `<fsep>` separates the fields of one place, as in [world output]. With `json`, returns an array: see [world json].

```sharp
> think worldsight(Vale, 2 1, 1, x y type, %b, /)
```

Output:
```
2/2/tower 3/2/grass 2/1/grass 3/1/grass 1/0/grass 2/0/grass 3/0/grass
```

This lists the players who can see a place, such as a signal fire:

```sharp
> &FUN`WATCHERS me=squish(iter(worldsight(%0, %1, 10, room, %b), lvplayers(%i0)))
> think u(me/FUN`WATCHERS, Vale, 2 1)
```

To name another `<viewer>`, you must be able to examine the map. On a graph map, returns only the place itself.

## worldline()

`worldline(<map>, <from>, <to>[, <fields>[, <osep>[, <viewer>]]])`

Checks the straight line between two places, each written as in [worldsight()]. `<fields>` are:

- `clear`: 1 if the two places can see each other, 0 if not. This is the default
- `places`: the places the line crosses, not counting `<from>`, with spaces between
- `stop`: the first place on the line that blocks the view. Empty if nothing does
- `distance`: how many steps apart they are

For several fields see [world output], and for `json` see [world json]. Use `places` to find what a beam or a wall of fire hits. If the places are more than 100 steps apart, returns `#-1 TOO FAR`.

```sharp
> think worldline(Vale, 2 1, 6 1, clear stop distance)
> think worldline(Vale, 2 1, 6 1, places)
```

Output:
```
0|4,1,0|4
3,1,0 4,1,0 5,1,0 6,1,0
```
