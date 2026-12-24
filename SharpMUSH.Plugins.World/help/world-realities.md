<!-- help-article
{
  "corpus": "help",
  "id": "world-realities",
  "lookup": "world realities",
  "since": "unreleased",
  "aliases": ["map realities", "map`reality"],
  "listedIn": ["@world"],
  "sections": [
    {"id": "painting", "heading": "Painting one reality", "lookup": "world reality painting"},
    {"id": "items", "heading": "Items in one reality", "lookup": "world reality items"},
    {"id": "settings", "heading": "Settings of one reality", "lookup": "world reality settings"},
    {"id": "walking", "heading": "Walking", "lookup": "world reality walking"},
    {"id": "viewing", "heading": "What each player sees", "lookup": "world reality viewing"},
    {"id": "softcode", "heading": "Realities in functions", "lookup": "world reality functions"}
  ]
}
-->
# World Realities

A world map can differ from one [@reality] layer to another: an umbral version of a forest, a bridge that only the dead can cross. It stays one map, with one set of rooms and attributes. Places are painted, and settings set, for one reality alone; everything else is the same in all of them.

- [world reality painting]: places, sides, names and data of one reality
- [world reality items]: a ruin or a castle that stands in one reality alone
- [world reality settings]: pictures, colours, effects and legend of one reality
- [world reality walking]: which reality's walls stop a player
- [world reality viewing]: the switch on the World map, and who is told of a reality
- [world reality functions]: naming a reality in softcode

The map must transmit each reality it is in. A forest in the ordinary world and in the umbra:

```sharp
> @reality/add umbra
> @reality/enable
> @reality/tx [num(Wilds)]=normal umbra
> @world/paint Wilds/umbra/3,4=mire
```

Output of the last line: Painted 1 place as mire in umbra.

`@reality/tx` takes a dbref, so type the map's number there. While reality is disabled, only the ordinary map is drawn and walked. In the portal, pick Edit map: "Changes go to" says whether you change every reality or one.

::: seealso
- [@reality]
- [@world]
- [world tiles]
:::

## Painting one reality

Put the reality between the map and the place in any of these switches of [@world]:

- `@world/paint <map>/<reality>/<x>,<y>[,<z>][:<x2>,<y2>]=[<type>]`
- `@world/wall <map>/<reality>/<x>,<y>[,<z>]/<side>=[<state>[,<reason>]]`, and `/lock` and `/sight` the same way
- `@world/link <map>/<reality>/<x>,<y>[,<z>]=<way>`, on a graph map
- `@world/place <map>/<reality>/<x>,<y>[,<z>]=[<name>]`
- `@world/data/merge` and `@world/data/clear`

Only what you give differs there: a place painted for the umbra keeps its ordinary name, sides and data. With nothing after `=`, the place, side or way is as it ordinarily is again. The name `none` leaves a place without one there. A side you lock for one reality keeps the ordinary key until you give another. A side that is a wall in every reality is opened in one with `open`:

```sharp
> @world/wall Wilds/4,4/n=wall,A fallen oak blocks the path.
> @world/wall Wilds/umbra/4,4/n=open
> think worldway(Wilds, 4, 4, 0, n)/[worldway(Wilds/umbra, 4, 4, 0, n)]
> @world/wall Wilds/umbra/4,4/n=
```

Output:
```
The north side of 4,4,0 is now a wall.
The north side of 4,4,0 in umbra is now open.
wall/open
The north side of 4,4,0 in umbra is as it ordinarily is.
```

Rooms are not painted: `@world/room` puts a room on a place in every reality. Give a room another description for a reality with `@reality/describe`.

## Items in one reality

An item, such as a ruin, stands in one reality alone when its data is given for that one. In a place's data `null` puts the ordinary value back, so an empty picture takes an ordinary item away there (see [world tile items]):

```sharp
> @world/data/merge Wilds/umbra/2,3={"render":{"tile":"tiles-horror/gothic/crypt"}}
> @world/data/merge Wilds/umbra/4,1={"render":{"tile":""}}
```

Output:
```
Set the data of 2,3,0 in umbra.
Set the data of 4,1,0 in umbra.
```

## Settings of one reality

A map's settings for one reality are under ``MAP`REALITY`<REALITY>``, named as the map's own are after ``MAP` ``. The value of that attribute itself is what players see the reality called.

```sharp
> &MAP`REALITY`UMBRA Wilds=The Umbra
> &MAP`REALITY`UMBRA`TILES Wilds=tiles-horror/gothic
> &MAP`REALITY`UMBRA`LEGEND`FOREST`LABEL Wilds=Spirit wood
> &MAP`REALITY`UMBRA`LEGEND`MIRE`CLOSED Wilds=The mire swallows your legs.
> think worldcell(Wilds, 0, 0, , label)/[worldcell(Wilds/umbra, 0, 0, , label)]
```

Output of the last line: `Old forest/Spirit wood`

These can differ:

- the tile set, its palette, palettes and look, the map's own pictures, and the effects over the pictures (see [world tiles])
- the legend, field by field: labels, tones, icons, characters, pictures, descriptions, closed types, terrain locks, sight and height
- whether walls and locked sides stop sight (see [world sight realities])
- the names of levels, and the level the map opens on

What a reality does not set is taken from the map's ordinary settings. `none` leaves an ordinary setting out in that reality. When a map lies inside another, the nearest map that has a setting gives it, and on one map the reality's own comes first.

The map's kind, its size and its place inside other maps are the same in every reality.

## Walking

A player walks in the realities they are present in: those they transmit, receive, and the map transmits. When they are present in several, a way is open if it is open in any of them. Seeing a reality is not enough to walk in it, and someone present in none of the map's realities cannot walk on it.

- A mortal who transmits `normal` is stopped by the wall.
- A seer who receives `normal umbra` and transmits `normal` sees the gap in the umbra and is stopped too.
- A spirit who transmits `umbra` walks through.

A place that only one reality has can be entered only by those present in it. Everyone on a place shares its room, and [@reality] decides whom they see and hear there. A room lent to a place is in the realities its map is in, or in the ones that have the place when it is not on the ordinary map. For a room you placed yourself, set them with `@reality/tx`. The map's own exits with a ``MAP`WAY``, which lead along its ways from every place, are in the realities of the map too.

The room itself keeps the place's ordinary name. With the World grid package, `look` shows each player the name and the description the place has in the reality their map is drawn in.

## What each player sees

A player is told only of realities they receive and the map transmits. With one, the map has no switch. With more, the World map shows one at a time and has a switch between them, in the order of `@reality/list`:

- A dashed outline marks a place that is different in another reality they see, and one that only exists there.
- People who are in the room in another reality only are faded, and listed apart.

The switch changes what is drawn, not where the player is. The choice is kept on the character and holds for every map. Until they choose, a player sees the first reality they are present in. ``+map`` and [mapdraw()] draw the reality chosen, and rooms lent to places are described as they are in it.

## Realities in functions

[worldcell()], [worldrow()], [worlddraw()] and [worldway()] take `<map>/<reality>` for the map. Without one, they read the ordinary map; `worldway()` with a mover reads the realities that mover walks in, and gives `none` when there are none. A reality that does not exist, or that you do not receive on that map, gives `#-1 NO SUCH REALITY`.

[mapdraw()] and [mapinfo()] take one in the position: `<map>/<reality>/<x> <y>`, or `<room>/<reality>`. Without one, they use the reality the player last chose.

[worldmap()] tells which there are:

- `realities`: the realities a viewer sees the map in
- `reality`: the one of them drawn for that viewer

```sharp
> think worldmap(Wilds, realities)/[worldmap(Wilds, reality)]
> think worldcell(Wilds, 3, 4)/[worldcell(Wilds/umbra, 3, 4)]
> think worlddraw(Wilds/[worldmap(Wilds, reality, , %#)], 3, 4, 0, 1)
```

Output:
```
normal umbra/normal
forest/mire
OOO
OOO
OOO
```

An empty reality, as in `Wilds/`, is the ordinary map.
