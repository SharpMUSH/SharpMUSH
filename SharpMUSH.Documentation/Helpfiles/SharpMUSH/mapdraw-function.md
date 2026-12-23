<!-- help-article
{
  "corpus": "help",
  "id": "mapdraw-function",
  "lookup": "mapdraw()",
  "since": "unreleased",
  "aliases": [
    "mapdraw"
  ],
  "sections": [
    {
      "id": "json",
      "heading": "JSON",
      "lookup": "mapdraw() json"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "mapdraw() examples"
    }
  ]
}
-->
# mapdraw()

`mapdraw([<room>[, <width>[, <height>[, <mark>[, <output>]]]]])`

mapdraw() draws the map `<room>` is on as text, north up, with the rooms and exits you may see. A room's map is its zone, when that has a ``MAP`KIND``. Rooms stand where the portal's World map has them.

- `<room>`: the room to draw around. The room you are in by default.
- `<width>` and `<height>`: the most characters across and lines down, from 3 to 500 each. 79 and 21 by default. A map that fits is drawn whole; a larger one is cut around `<room>`.
- `<mark>`: the character drawn in `<room>`. `@` by default.
- `<output>`: `text`, the default, or `json`. See [mapdraw() json].

A room is `[ ]` with the character of its kind inside, or `{ }` when more than one room is stored on its cell. An exit is a line of `-`, `|`, `/` and `\`, as long as the way between its rooms. Lines that cross are `+`, or `X` when one of them slants.

Errors:

- `#-1 NOT ON A MAP`: the room's zone is not a map.
- `#-1 NO PLACE ON THE MAP`: the map is a grid and the room has no coordinates.
- `#-1 SIZE MUST BE 3 TO 500`
- `#-1 OUTPUT MUST BE TEXT OR JSON`

::: seealso
- [mapdraw() json]
- [mapdraw() examples]
- [ZONE()]
- [json_query()]
:::

## JSON

With `json` as `<output>`, mapdraw() returns an object:

- `text`: the drawing.
- `level`: the level drawn, the one `<room>` is on.
- `rooms`: the dbrefs of the rooms drawn.
- `hidden`: the rooms left out because another is stored on their cell.
- `exits`: the two rooms of each exit that is not drawn, as a list of two dbrefs. Such an exit leads another way than its name says, or a room stands in its path.
- `kinds`: the kinds of room drawn, each with its `char` and `label`, for a key.

## Examples

A town whose legend draws houses as `H`, shops as `$`, streets as `+` and the waterside as `~`:

```sharp
> think mapdraw(here,40,7)
[$]-[H]-[$]-[~]-----[H]-[H]-[$]-[~]
 |   |   |   |           |
[~]-[@]-[$]-[~]         [~]
 |       |   |
[$]------+--[+]-----[~]
         |   |       |
        [$]-[+]      |
```

A key for the same drawing, one kind to a line:

```sharp
> &FUN`KIND me=[json_query(%1,extract,$.char)] [json_query(%1,extract,$.label)]
> think json_map(me/FUN`KIND,json_query(mapdraw(here,40,7,,json),get,kinds),%r)
H House
$ Shop
+ Street
~ Waterside
```
