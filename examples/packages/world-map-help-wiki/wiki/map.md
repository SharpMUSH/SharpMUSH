A map shows the rooms of a place and the ways between them. See one in the portal's **World map**, or in the game with `+map`. Everyone can look at a map; the room you are in is marked.

`+map` draws the map your room is on, north up, with `@` where you stand. Each room is a cell, `[ ]`, holding the first letter or character of its kind. The exits are lines: `-`, `|`, `/` and `\`. A key under the map names each kind, and the first line names the map and, below or above ground, the level.

In the Quay:

```
+map
```

Output:
```
Bay
    [L] [ ]
     | /
[ ]-[@]-[M]
     |
    [~]
Key: @ you · L Lighthouse · M Market · ~ Open water
```

Rooms stand where the World map has them, so an exit is as long as the way it leads. Exits that cross are `+`, or `X` when one slants. In Mason Yard, in a town of 40 rooms:

```
+map
```

Output:
```
Harbour Town
[H]-[$]-[H]
         |
        [~]-[H]-----[~]-[~]
         |   |       |   |
        [H]-[~]-[+]  |  [~]             [+]
             |   |   |   |               |
             |   |  [+]-[+]     [+]-[~]-[H]
             |   |       |       |   |
    [$]-[H]-[$]-[~]-----[H]-[H]-[$]-[~]-[~]
     |   |   |   |           |
    [~]-[@]-[$]-[~]         [~]
     |       |   |
    [$]------+--[+]-----[~]
             |   |       |
            [$]-[+]      |
             |   |       |
            [H]-[H]-[~]-[H]
Key: @ you · H House · $ Shop · + Street · ~ Waterside
```

The map takes up to 80 characters across and 25 lines, or as many characters as your window is wide. A larger map is cut around you.

When a builder stored two rooms on one cell, `+map` draws one of them in braces, `{ }`, and names the others under `Not drawn`. On a map placed by its exits, an exit that contradicts the others is named under `Exits not drawn`.

On a map of places, such as the wilds, `+map` draws a character for each place instead.

On the World map, the arrows beside a level's name step up and down; you start on your own level. Choosing a room shows the way there from where you stand. See [[+help map routes|help:world-map.map_routes]].

The World map also shows who is where and what rooms offer. See [[+help map people|help:world-map.map_people]].

**Subtopics:** [[light|help:world-map.map_light]] · [[people|help:world-map.map_people]] · [[routes|help:world-map.map_routes]]

**See also:** [[gmcp room|help:gmcp.gmcp_room]]
