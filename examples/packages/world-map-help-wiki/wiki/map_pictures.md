A `graph` map can be drawn on a picture. ``MAP`BACKDROP`` holds the picture's address: a path on the game's own site, such as the link of an image in the wiki's image library, or an `https` address. Any other address is not shown. ``MAP`SIZE`W`` and ``MAP`SIZE`H`` are the picture's size in pixels.

Each room's ``MAP`POS`X`` and ``MAP`POS`Y`` are then a point on the picture, in pixels from its top left corner. A room is drawn as a pin with its name under it, unless it has a ``MAP`SIZE`` of its own: then it is an area of that many pixels around its point.

Holding the Isle map:

```
&MAP`BACKDROP Isle=/api/wiki-assets/fd8b00b0889f4bee97f0eb7f7a8849f7/isle.png
&MAP`SIZE`W Isle=900
&MAP`SIZE`H Isle=640
```

Output:
```
Isle/MAP`BACKDROP - Set.
Isle/MAP`SIZE`W - Set.
Isle/MAP`SIZE`H - Set.
```

In the Ford:

```
&MAP`POS`X here=470
&MAP`POS`Y here=390
```

Output:
```
Ford/MAP`POS`X - Set.
Ford/MAP`POS`Y - Set.
```
