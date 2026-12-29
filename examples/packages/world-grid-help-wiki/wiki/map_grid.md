A world map keeps its places itself (see `help @world`). With this package, people walk it.

The map must be a room that nobody enters. `+map/exits <map>` opens an exit on it for each way its places have (name a map you are not near by its dbref): ten, `North;n` to `Down;d`. On a hex map east and west, and on a pointy hex map north and south, face a corner and lead round it to the place two over. On a graph map it opens one for each way name its places have, going by every name the ways by that name were linked with (see `help @world link`); run it again after linking more. A name ways out of different places share, such as `old` on both `Old Road;old` and `Ford;old`, gets an exit of its own, which `look` does not list: it takes whichever way by that name leaves the mover's place. A map is a zone master room, so its exits work in every room zoned to it. Going north from a place leads to the room standing on the place north of it, lent there if it has none. A wall, a one-way side, a closed terrain or a lock the mover does not pass refuses, with its reason. Rooms placed on the map keep their own exits, and those come first. `look` in a lent room lists the ways that lead somewhere, and so do the Play page and a GMCP client, through the map's ``ZONE`EXITS``.

A lent room is named after its place and described by the map's legend: ``MAP`LEGEND`<type>`DESC``, else the type's label. Set ``MAP`CELLPARENT`` on the map to describe them your own way; copy World Cell Parent's ``EXITFORMAT`` to it to keep the ways listed, and its ``NAMEFORMAT`` to keep the name a place has in one reality.

```
@dig Wilds
@world/create Wilds
@world/paint Wilds/0,0:9,9=forest
+map/exits #40
```

Output:
```
Wilds created with room number 40.
Wilds is now a world map.
Painted 100 places as forest.
Opened 10 direction exits on Wilds.
```

`+map` draws the places around you (see [[+help map|help:world-map.map]]): each type's ``MAP`LEGEND`<type>`CHAR``, else its icon when that is a character or two, else its label's first letter. `+map/keep` keeps the lent room you stand in on its place, so it is never taken back; you need to control the map.

**See also:** [[map|help:world-map.map]]
