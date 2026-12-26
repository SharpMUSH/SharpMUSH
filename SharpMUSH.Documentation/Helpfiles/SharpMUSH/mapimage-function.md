<!-- help-article
{
  "corpus": "help",
  "id": "mapimage-function",
  "lookup": "mapimage()",
  "since": "unreleased",
  "aliases": [
    "mapimage"
  ],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "mapimage() options"
    },
    {
      "id": "places",
      "heading": "Changing what places are drawn as",
      "lookup": "mapimage() places"
    },
    {
      "id": "rooms",
      "heading": "Changing what rooms are drawn as",
      "lookup": "mapimage() rooms"
    },
    {
      "id": "layouts",
      "heading": "Showing the picture",
      "lookup": "mapimage() layouts"
    },
    {
      "id": "errors",
      "heading": "Errors",
      "lookup": "mapimage() errors"
    }
  ]
}
-->
# mapimage()

`mapimage([<target>[, <where>[, <width>[, <height>[, <options>[, [<obj>/]<place-attr>[, <arg>...]]]]]]])`

mapimage() draws part of a World map with the map's tile set and returns the address of the picture. A map of rooms is drawn as a town or a building. Give the address to [image()] or [figure()] to show it. The picture has only what `<target>` may see. [mapdraw()] draws a map as text.

- `<target>`: who the picture is for, you by default. For anyone else, you must control them or have See_All.
- `<where>`: the middle of the picture. A room, or `<map>/<x> <y> <z>` for a position on a map. The default is the room `<target>` is in. `<map>/<reality>/<x> <y> <z>` draws the map in that reality.
- `<width>` and `<height>`: the size in pixels, from 32 to 1024 each. The default is 480 by 320. A map that is smaller than this gets a smaller picture.
- `<options>`: JSON. See [mapimage() options].
- `<place-attr>`: an attribute that can change what each place or room is drawn as. See [mapimage() places] and [mapimage() rooms].

The map needs a tile set: see `help world tiles`.

```sharp
> think mapimage(%#, Vale/14 3)
```

Output:
```
/api/map-pictures/5694091098c398ac67b29b443c07f7e3534daa7e603b6b7d3eb14(...)
```

::: seealso
- [mapimage() layouts]
- [mapimage() errors]
- [mapdraw()]
- [image()]
- [figure()]
:::

## Options

`<options>` is a JSON object. Every key can be left out.

- `palette`: the id of the palette to use, such as `winter`. The default is the one the map has for `<target>`.
- `mark`: the name of a picture to draw at `<where>`, such as `tiles-fantasy/overworld/houses`, or `own/<name>` for one of the map's own pictures.
- `moving`: `true` for an animated picture, in which water and other moving tiles move. The default is `false`.
- `tile`: the smallest size of a place, from 8 to 128 pixels. Smooth tile sets are drawn at different sizes. Pixel art is always drawn at its own size.

```sharp
> &VIEW`OPTIONS me={"palette": "winter", "moving": true}
> think mapimage(%#, Vale/14 3, 640, 400, v(VIEW`OPTIONS))
```

The picture has the light of its palette, such as lit windows at night. The map's `night` effects darken it, unless you name a palette. It has no weather, birds or other map effects.

## Changing what places are drawn as

`<place-attr>` runs once for each place in the picture, as you. It is given:

- `%0`: the place, as the map's dbref and the position, such as `#120:1761800000000/14,3,0`
- `%1`: its terrain type
- `%2`: the name of the item on it, if there is one
- `%3` and up: each `<arg>`, up to 25

What it returns decides how the place is drawn:

- nothing: the place is drawn as it is
- a terrain type: the place is drawn as that terrain
- a picture's name: that picture stands on the place. `*2` after the name makes it twice as large.
- `none`: the place is left empty

This draws every forest as mountains:

```sharp
> &FN`ROCKY me=if(strmatch(%1, forest), mountain)
> think mapimage(%#, Vale/14 3, , , , me/FN`ROCKY)
```

The map itself does not change. A map of rooms is different: see [mapimage() rooms].

## Changing what rooms are drawn as

On a map of rooms, `<place-attr>` runs once for each room in or near the picture, as you. It is given:

- `%0`: the room's dbref, such as `#1234`
- `%1`: the terrain in its `` ENVIRONMENT `` attribute. Its landmark is `` get(%0/MAP`LANDMARK) ``
- `%2`: its `` MAP`TILE ``, if it has one
- `%3` and up: each `<arg>`, up to 25

What it returns decides how the room is drawn:

- nothing: the room is drawn as it is
- a terrain: the room is drawn as that terrain, without its landmark
- a standard landmark, such as `inn`: the room keeps its terrain and gets that landmark
- a picture's name: that picture stands beside the room
- `none`: the room and its streets are left out

This puts a statue at the room where a player starts a quest:

```sharp
> &FN`QUEST me=if(strmatch(%0, %3), tiles-fantasy/overworld/statue)
> think mapimage(%#, here, , , , me/FN`QUEST, #1234)
```

The map itself does not change.

## Showing the picture

[image()] shows the picture in clients that show pictures, and its description in the others.

```sharp
> think image(mapimage(%#), The land around you)
```

[ifpicture()] can give a map drawn as text to clients without pictures:

```sharp
> think ifpicture(image(mapimage(%#), The land around you), mapdraw(%#))
```

Call mapimage() each time you show a picture, and do not store the address. The server deletes the pictures that nobody has looked at for the longest time when their folder is full. The same picture always has the same address, so calling mapimage() again does not draw it again.

## Errors

- `#-1 NO TILE SET`: the map has no tile set, or its tile set is not installed.
- `#-1 NOT A WORLD MAP`: the map is of the kind `graph`, whose rooms are not in a grid.
- `#-1 NOTHING TO DRAW`: nothing in the picture can be drawn, because nothing is painted there or `<target>` may see none of it.
- `#-1 NO SUCH PALETTE`: neither the tile set nor the map has that palette.
- `#-1 BAD MARK`: `mark` is not written as `<package>/<set>/<picture>` or `own/<name>`.
- `#-1 NO SUCH PICTURE`: no installed tile set has the picture named by `mark`.
- `#-1 BAD WIDTH`, `#-1 BAD HEIGHT`: not a number from 32 to 1024.
- `#-1 NOT ON A MAP`, `#-1 NO PLACE ON THE MAP`, `#-1 BAD PLACE`, `#-1 NO SUCH REALITY`, `#-1 PERMISSION DENIED`: as for [mapdraw()].
