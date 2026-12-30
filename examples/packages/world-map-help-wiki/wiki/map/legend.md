A room's ``ENVIRONMENT`` is its terrain: `street`, `water`, `ooc`. Its ``MAP`LANDMARK`` is what stands there: `inn`, `temple`. The map's legend says how each kind is drawn, a landmark before its terrain, with one attribute for each part:

- ``MAP`LEGEND`<kind>`LABEL``: the name the legend shows. Without one, the kind itself.
- ``MAP`LEGEND`<kind>`TONE``: the room's colour, one of the colours `tone()` takes (`muted`, `info`, `green`). Each reader sees it in their own theme.
- ``MAP`LEGEND`<kind>`ICON``: a picture beside the name, so the kind reads without its colour. A map icon's name, such as `forest`, `mountain`, `castle`, `village`, `lighthouse` or `ringed-planet`, or a character or two of your own. The legend editor on the World map lists every icon with its picture.
- ``MAP`LEGEND`<kind>`CHAR``: the character `+map` draws the kind's rooms with. Without one, its icon when that is a character or two, else the first letter of its label.

```
&MAP`LEGEND`WATER`LABEL Harbour=Open water
&MAP`LEGEND`WATER`TONE Harbour=blue
&MAP`LEGEND`WATER`ICON Harbour=water
&ENVIRONMENT here=water
```

Output:
```
Harbour/MAP`LEGEND`WATER`LABEL - Set.
Harbour/MAP`LEGEND`WATER`TONE - Set.
Harbour/MAP`LEGEND`WATER`ICON - Set.
Boathouse/ENVIRONMENT - Set.
```

A region uses the legend of the map it is inside for any kind it does not name itself, so one legend on the outermost map covers them all.

``ENVIRONMENT`` is the attribute the gmcp package sends a MUD client's mapper, so Mudlet colours the same rooms.
