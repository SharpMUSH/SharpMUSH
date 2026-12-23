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
      "id": "fields",
      "heading": "Fields",
      "lookup": "mapdraw() fields",
      "aliases": ["mapdraw() json"]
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

`mapdraw([<room>[, <width>[, <height>[, <mark>[, <fields>[, <osep>[, [<obj>/]<room-attr>[, [<obj>/]<exit-attr>[, <arg>...]]]]]]]]])`

mapdraw() draws the map `<room>` is on as text, north up, with the rooms and exits you may see. A command that shows it to players uses `objeval(%#,mapdraw(...))`. A room's map is its zone, when that has a ``MAP`KIND``. Rooms stand where the portal's World map has them.

- `<room>`: the room to draw around. The room you are in by default. The drawing shows its level; name a room on another level to draw that one.
- `<width>` and `<height>`: the most characters across and lines down, from 3 to 500 each. 79 and 21 by default. A map that fits is drawn whole; a larger one is cut around `<room>`.
- `<mark>`: the character drawn in `<room>`. Without one it has its own.
- `<fields>`: what to return: `text`, the drawing, by default. See [mapdraw() fields].
- `<osep>`: what goes between fields, `|` by default. For one field that is a list, it goes between the items, a space by default.
- `<room-attr>` and `<exit-attr>`: attributes that draw the rooms and the exits. Each `<arg>`, up to 25, is passed on to them. See [mapdraw() rooms] and [mapdraw() exits].

::: seealso
- [mapdraw() drawing]
- [mapdraw() layouts]
- [graph_reach()]
- [ZONE()]
:::

## Reading the drawing

A room is `[ ]` with the character of its kind inside, or `{ }` when more than one room is stored on its cell. The kinds and their characters are the map's legend. An exit is a line of `-`, `|`, `/` and `\`, as long as the way between its rooms. Lines that cross are `+`, or `X` when one of them slants.

```sharp
> think mapdraw(here,40,7,@)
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
- `#-1 NO PLACE ON THE MAP`: the map is a grid and the room has no coordinates.
- `#-1 BAD WIDTH`, `#-1 BAD HEIGHT`: not a number from 3 to 500.
- `#-1 BAD FIELD`: a word that is not a field.

## Fields

`<fields>` is one or more of these words, with spaces between:

- `text`: the drawing.
- `level`: the level drawn.
- `rooms`: the dbrefs of the rooms drawn.
- `hidden`: the rooms left out because another is stored on their cell.
- `exits`: the exits not drawn, each the two rooms it joins, as `#12/#15`. Such an exit leads another way than its name says, or a room stands in its path.
- `kinds`: the kinds of room drawn, as the map's legend names them.

```sharp
> think mapdraw(here,40,7,,level kinds)
> think iter(mapdraw(here,24,5,,rooms),name(%i0),,%b/%b)
```

Output of the first:
```
0|home shop street water
```

With the word `json` among them, the fields come as a JSON object; `json` alone gives them all. In it `text` has no colours, each room is an object with its `id`, `char`, `x`, `y` and `type`, each exit is a list of two dbrefs, and each kind is an object with its `type`, `char`, `label` and `tone`.

```sharp
> think json_query(mapdraw(here,16,3,,json),get,kinds)
```

Output:
```
[{"type":"shop","char":"$","label":"Shop","tone":"yellow"},{"type":"water","char":"~","label":"Waterside","tone":"blue"}]
```

## Drawing rooms yourself

`<room-attr>` is called once for each room drawn, and what it returns is drawn in place of the room, brackets included. It gets:

- `%0`: the room.
- `%1`: its character: `<mark>` for the room drawn around.
- `%2` and `%3`: its kind, and the tone the legend gives that kind.
- `%4` and `%5`: the characters across and lines down it fills.
- `%6` and on: each `<arg>`.

The result is centred and cut to the room's size, and keeps its colours and links. A room of one cell is 3 characters and 1 line. How many people are in each room:

```sharp
> &FUN`ROOM me=if(setr(n,words(lcon(%0))),\(%qn\),\[%1\])
> think mapdraw(here,28,5,,,,me/FUN`ROOM)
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
- `%1`: the character.
- `%2`: the exit that leads back, or nothing for a one-way exit.
- `%3` and on: each `<arg>`.

A result that is not one column wide is left out and the character stays. So do the places where two lines cross.

Rooms in the tones of the legend, each a link that goes there, with muted lines between them:

```sharp
> &FUN`ROOM me=cmdlink(tone(if(%3,%3,muted),\[%1\]),@tel %0,name(%0))
> &FUN`EXIT me=tone(muted,%1)
> think mapdraw(here,40,7,@,,,me/FUN`ROOM,me/FUN`EXIT)
```

## In a layout

The drawing is text of several lines, so it goes into [card()], [areas()], [flex()], [figure()] and [align()] as it is. Give it a width that fits the space inside, or its lines wrap. A card with a key under it (see also [mapdraw() beside text]):

```sharp
> &FUN`KEY me=[get(%1/MAP`LEGEND`%0`CHAR)] [get(%1/MAP`LEGEND`%0`LABEL)]
> think card(mapdraw(here,36,5,@),name(zone(here)),iter(mapdraw(here,36,5,,kinds),u(me/FUN`KEY,%i0,zone(here)),,%b%b))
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
> think areas({{"joined":true}},map text,map,card(mapdraw(here,34,5,@),Map),text,card(A quiet square behind the chapel.,Here))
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
