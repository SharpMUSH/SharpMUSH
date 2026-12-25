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
      "id": "drawing",
      "heading": "Reading the drawing",
      "lookup": "mapdraw() drawing"
    },
    {
      "id": "clients",
      "heading": "What each client gets",
      "lookup": "mapdraw() clients"
    },
    {
      "id": "kinds",
      "heading": "Kinds of map",
      "lookup": "mapdraw() kinds",
      "aliases": ["mapdraw() places", "mapdraw() coordinates"]
    },
    {
      "id": "rooms",
      "heading": "Drawing rooms yourself",
      "lookup": "mapdraw() rooms"
    },
    {
      "id": "exits",
      "heading": "Drawing exits yourself",
      "lookup": "mapdraw() exits"
    },
    {
      "id": "layouts",
      "heading": "In a layout",
      "lookup": "mapdraw() layouts"
    },
    {
      "id": "beside-text",
      "heading": "Beside other text",
      "lookup": "mapdraw() beside text"
    }
  ]
}
-->
# mapdraw()

`mapdraw([<target>[, <where>[, <width>[, <height>[, <kind>[, <mark>[, [<obj>/]<room-attr>[, [<obj>/]<exit-attr>[, <arg>...]]]]]]]]])`

mapdraw() draws a map as text, north up, with what `<target>` may see. `mapdraw(%#)` is the map where the player is, as large as their screen. [mapinfo()] tells what is on it.

- `<target>`: who the map is drawn for, you by default. For anyone else, you must control them or have See_All.
- `<where>`: the room to draw around, the one `<target>` is in by default, or `<map>/<x> <y> <z>`: a position on a map. `<z>` is 0 by default. A room's map is its zone. On a map that differs between realities, `<room>/<reality>` or `<map>/<reality>/<x> <y> <z>` names the one to draw; without one it is the one `<target>` last chose on the World map (see `help world realities`). The drawing shows one level, that of `<where>`.
- `<width>` and `<height>`: the most characters across and lines down, from 3 to 500 each. By default the [width()] and [height()] of `<target>`. A map that fits is drawn whole; a larger one is cut around `<where>`.
- `<kind>`: how to draw the map: `compass`, `coordinates`, `graph` or `places`. By default the map says. See [mapdraw() kinds].
- `<mark>`: the character drawn at `<where>`. Without one, or with one not one column wide, it has its own.
- `<room-attr>` and `<exit-attr>`: attributes that draw the rooms and the exits, run as you. Each `<arg>`, up to 25, is passed on to them. See [mapdraw() rooms] and [mapdraw() exits].

::: seealso
- [mapinfo()]
- [mapimage()]
- [mapdraw() drawing]
- [mapdraw() clients]
- [mapdraw() layouts]
- [graph_reach()]
- [ZONE()]
:::

## Reading the drawing

A room is `[ ]` with the character of its type inside, or `{ }` when more than one room is stored on its cell. The types and their characters are the map's legend. An exit is a line of `-`, `|`, `/` and `\`, as long as the way between its rooms. Lines that cross are `+`, or `X` when one of them slants.

```sharp
> think mapdraw(%#,,40,7,,@)
```

Output:
```
[$]-[H]-[$]-[~]-----[H]-[H]-[$]-[~]
 |   |   |   |           |
[~]-[@]-[$]-[~]         [~]
 |       |   |
[$]------+--[+]-----[~]
         |   |       |
        [$]-[+]      |
```

Errors:

- `#-1 NOT ON A MAP`: the room's zone is not a map.
- `#-1 NO PLACE ON THE MAP`: the map is a grid and the room is not on it.
- `#-1 NOT A ROOM`: `<where>` is something else, with no position after it.
- `#-1 BAD PLACE`: the position is not two or three numbers.
- `#-1 NO SUCH REALITY`: `<target>` does not receive that reality on the map, or there is none of that name.
- `#-1 PERMISSION DENIED`: you may not draw a map for that target.
- `#-1 BAD WIDTH`, `#-1 BAD HEIGHT`: not a number from 3 to 500.
- `#-1 BAD KIND`: a word that is not a kind.
- `#-1 NOT A WORLD MAP`: `places` on a map without painted places.

## What each client gets

- Without UTF-8: lines of `-`, `|`, `/`, `\`, `+` and `X`, as in the examples here.
- With UTF-8: the same lines as box-drawing characters, which join up.
- With colour: each room's character in the tone the legend gives its type.
- With command links, and on the portal: a room `<target>` may go to is a link. It goes through an exit of the room they are in when one leads there and they pass its lock, and by [@teleport] otherwise.
- On the portal: a room shows its name when it is pointed at.

The characters stand in the same places for everyone. A `<room-attr>` replaces the tone, link and name of its rooms with what it returns.

## Kinds of map

A map's own kind is its ``MAP`KIND``. `<kind>` draws it another way:

- `compass`: rooms stand where their exits lead.
- `coordinates`: rooms stand at their ``MAP`COORDS``.
- `graph`: rooms stand where the portal's map editor put them.
- `places`: the painted places of a World map, one character each and no exits, 120 by 120 at most.

A World map is drawn by its places around a position, or around a room that stands on one. For the rooms zoned to it instead, name another kind. With `<kind>`, you may also draw a zone without ``MAP`KIND``, if you may examine it.

```sharp
> think mapdraw(%#,Vale/14 3,30,5,,@)
```

Output:
```
GGGFFFFFFFGGRRRRRGWWWGGGGGGGGG
GGGFFFFFFFGGGGGGGGWWWGGGGGGGGG
GGGFFFFFFFGGGG@GGGWWWGGGGGGGGG
GGGFFFFFFFGGGGGGGGWWWGGGGGGGGG
GGGGGGGGGGGGGGGGGGWWWGGGGGGGGG
```

Spaces go between the numbers because a comma ends an argument. A value that has commas, such as `14,3,0` in `%q0`, also works: `mapdraw(%#,Vale/%q0)`. The numbers are the ones [mapinfo()] gives as `x` and `y`.

## Drawing rooms yourself

`<room-attr>` is called once for each room drawn, and what it returns is drawn in place of the room, brackets included. It gets:

- `%0`: the room, or the place as `<map>/<x>,<y>,<z>`.
- `%1`: its character: `<mark>` for the room drawn around.
- `%2` and `%3`: its type, and the tone the legend gives that type.
- `%4` and `%5`: the characters across and lines down it fills.
- `%6` and on: each `<arg>`.

The result is centred and cut to the room's size, and keeps its colours and links. A room of one cell is 3 characters and 1 line; a place is 1 and 1, and keeps its own when the result is not one column wide. How many people are in each room:

```sharp
> &FUN`ROOM me=if(setr(n,words(lcon(%0))),\(%qn\),\[%1\])
> think mapdraw(%#,,28,5,,,me/FUN`ROOM)
```

Output:
```
[$]-[H]-[$]-[~]-----[H]
 |   |   |   |
[~]-(2)-[$]-[~]
 |       |   |
[$]------+--[+]-----[~]
```

For the first three letters of each name, `<room-attr>` is `#lambda/left\(name\(\%0\)\,3\)`.

## Drawing exits yourself

`<exit-attr>` is called once for each character of an exit's line, and returns the character to draw there. It gets:

- `%0`: the exit.
- `%1`: the character, a box-drawing one. A client without UTF-8 is sent `-`, `|`, `/` or `\` for it.
- `%2`: the exit that leads back, or nothing for a one-way exit.
- `%3` and on: each `<arg>`.

A result that is not one column wide is left out and the character stays. So do the places where two lines cross.

Muted lines between the rooms:

```sharp
> &FUN`EXIT me=tone(muted,%1)
> think mapdraw(%#,,40,7,,@,,me/FUN`EXIT)
```

## In a layout

The drawing is text of several lines, so it goes into [card()], [areas()], [flex()], [figure()] and [align()] as it is. Give it a width that fits the space inside, or its lines wrap. A card with a key under it (see also [mapdraw() beside text]):

```sharp
> &FUN`KEY me=[get(%1/MAP`LEGEND`%0`CHAR)] [get(%1/MAP`LEGEND`%0`LABEL)]
> think card(mapdraw(%#,,36,5,,@),name(mapinfo(%#)),iter(mapinfo(%#,,36,5,,types),u(me/FUN`KEY,%i0,mapinfo(%#)),,%b%b))
```

Output:
```
+==============================< Harbour Town >==============================+
| [$]-[H]-[$]-[~]-----[H]-[H]-[$]                                            |
|  |   |   |   |           |                                                 |
| [~]-[@]-[$]-[~]         [~]                                                |
|  |       |   |                                                             |
| [$]------+--[+]-----[~]                                                    |
+============================================================================+
| H House  $ Shop  + Street  ~ Waterside                                     |
+============================================================================+
```

## Beside other text

A map beside a description:

```sharp
> think areas({{"joined":true}},map text,map,card(mapdraw(%#,,34,5,,@),Map),text,card(A quiet square behind the chapel.,Here))
```

Output:
```
+======================================+=====================================+
| Map                                  | Here                                |
| [$]-[H]-[$]-[~]-----[H]-[H]          | A quiet square behind the chapel.   |
|  |   |   |   |           |           |                                     |
| [~]-[@]-[$]-[~]         [~]          |                                     |
|  |       |   |                       |                                     |
| [$]------+--[+]-----[~]              |                                     |
+======================================+=====================================+
```
