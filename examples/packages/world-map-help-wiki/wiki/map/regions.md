A map zoned to another map is a region inside it. Regions nest as deep as you like: Sol System, Earth, United States, New York, Brooklyn.

The portal lists a region under its map and names the maps it is inside above it. On its map, a region is a box that opens it, placed by its own ``MAP`COORDS`` (``MAP`POS`` on a graph map) and ``MAP`SIZE``, as a room is. Without them it is drawn in the row below. While you stand anywhere inside a region, its box is marked.

Holding the Harbour map:

```
@create Fish Market
&MAP`KIND Fish Market=graph
@chzone Fish Market=Harbour
&MAP`COORDS`X Fish Market=4
&MAP`COORDS`Y Fish Market=0
&MAP`SIZE`W Fish Market=2
```

Output:
```
Created: Object #71.
Fish Market/MAP`KIND - Set.
Zone changed.
Fish Market/MAP`COORDS`X - Set.
Fish Market/MAP`COORDS`Y - Set.
Fish Market/MAP`SIZE`W - Set.
```
