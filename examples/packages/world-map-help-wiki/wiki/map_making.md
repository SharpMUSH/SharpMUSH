A map is an object, usually a thing, whose ``MAP`KIND`` attribute says how it is drawn. A room is on the map that is its zone.

- `coordinates`: a grid. Each room sits in the cell its ``MAP`COORDS`X``, ``MAP`COORDS`Y`` and ``MAP`COORDS`Z`` name, one level (z) at a time, north up.
- `compass`: placed by its exits. A room north of another is drawn above it; `up` and `down` change the level.
- `graph`: each room at the point its ``MAP`POS`X`` and ``MAP`POS`Y`` name, with no grid. `+map` draws it on a grid of 96 a cell.

A room covers one cell unless its ``MAP`SIZE`W`` and ``MAP`SIZE`H`` say otherwise. A size below 1 is for small rooms on a map drawn with an indoor tile set; see `help world tiles sizes`.

## Making a map

In a room called Boathouse:

```
@create Harbour
&MAP`KIND Harbour=coordinates
@chzone here=Harbour
&MAP`COORDS`X here=3
&MAP`COORDS`Y here=-1
```

Output:
```
Created: Object #32.
Harbour/MAP`KIND - Set.
Unlocked zone Harbour(#32Tn) - automatically zone-locking to itself
Zone changed.
Boathouse/MAP`COORDS`X - Set.
Boathouse/MAP`COORDS`Y - Set.
```

Do the same in each room of the harbour. A room without coordinates is drawn in a row below the grid, and `+map` there says it has no place on the map.

**New map**, under the portal's map list, runs the first two commands for you. The map stays in your inventory; keep it there, or anywhere you like, but destroying it takes the map away.

## Several maps

A game may have as many maps as it likes, each of its own kind. An exit from a room on one map to a room on another is drawn as a door; choosing it opens the other map.

A map zoned to another map is a region inside it. See [[+help map regions|help:world-map.map_regions]].

A grid shows one level at a time. See [[+help map levels|help:world-map.map_levels]].

Rooms can be coloured by the kind of place they are. See [[+help map legend|help:world-map.map_legend]].

A graph map can be drawn on a picture. See [[+help map pictures|help:world-map.map_pictures]].

A room can have a sign that says what it offers. See [[+help map signs|help:world-map.map_signs]].

Someone who controls a map can change it in the portal. See [[+help map building|help:world-map.map_building]].
