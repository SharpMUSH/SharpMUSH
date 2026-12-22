# when()
<!-- since: unreleased -->

`when(<time>[, <zone>[, <style>[, <format>[, <ahead>[, <past>]]]]])`

A moment, which each reader sees in their own time zone: the portal in the browser's, a telnet client in the one their `TZ` attribute names (else their account's), and anyone who set none in *<zone>*. *<time>* is Unix seconds, or milliseconds when it has 12 digits or more (as JavaScript and Discord write them), or a date and time such as `2026-12-24 20:00`, read in *<zone>* unless it names an offset. *<zone>* is a zone name (`America/Chicago`), an offset (`+02:00`, `UTC-6`), or anything else [TIMEFMT()] takes: `local`, hours east of UTC (`5.5`), or an object whose `TZ` attribute names one (`me`, `*Wren`); empty, the game's. One that names none is `#-1 INVALID TIME ZONE`.

Every argument after *<time>* may be left empty for its default:
- *<style>* - `both` (the default), `date`, `time`, `relative` (*in 3 days*) or `countdown` (*in 3 days 1 hour*, ticking in the portal; *started 5 minutes ago* once past). Any other is `#-1 INVALID TIME STYLE`.
- *<format>* - a [TIMEFMT()] pattern, or `iso`, `rfc`, `short` or `long`, for `date`, `time` and `both`. `$e` is the day without its 0, `$z` the offset as `-0600`, `$N` as `UTC-6`. A comma in a pattern needs a `\`.
- *<ahead>*, *<past>* - what a relative time says instead of *in* and *ago*: `due in`, `overdue by`.

### Examples
```sharp
> think when(1798164000,America/Chicago)
Thu 24 Dec 2026 20:00 UTC-6
> think when(2026-12-24 20:00,America/Chicago,,long)
Thursday 24 December 2026, 20:00 UTC-6
> think when(1798164000000,UTC,time)
02:00 UTC
```

::: seealso
- [TIMEFMT()]
- [TIMEZONE()]
- [LAYOUT FUNCTIONS]
:::

# tip()
<!-- since: unreleased -->

`tip(<text>, <explanation>)`

*<text>* with *<explanation>* beside it. The portal shows the explanation in a card when the reader points at or focuses the text; every other client gets `text (explanation)`. The explanation keeps its colour, links and moments.

### Example
```sharp
> think tip(AC 15,Armour Class: 10 + Dex + armour)
AC 15 (Armour Class: 10 + Dex + armour)
```

::: seealso
- [COPY()]
- [CMDLINK()]
:::

# copy()
<!-- since: unreleased -->

`copy(<text>)`

*<text>* with a copy button after it in the portal, which puts the text on the reader's clipboard. Every other client gets the text alone, so it copies cleanly by hand.

### Example
```sharp
> think Join with [copy(+join 7f3a)].
Join with +join 7f3a.
```

::: seealso
- [TIP()]
:::

# chart()
<!-- since: unreleased -->

`chart(<kind>, <values>[, <labels>[, <delimiter>[, <options>]]])`

Numbers as a picture: a `spark` (one line, no axes), `bar`s (one row each) or a `line`. The portal draws it in the theme's colours; a telnet client gets block characters (`#` without UTF-8), and a screen reader each label and value. A bar or line chart under 20 cells wide is drawn as a spark. *<values>* is a list of numbers and *<labels>* a label for each, both split on *<delimiter>* (a space when empty), as a list function's are.

Options (the last argument, which may be left out):
- `"caption":"<text>"` - what the chart shows.
- `"max":<n>`, `"min":<n>` - the scale's ends; the values' own by default, from 0.
- `"width":<n>` and `"theme":"<theme>"` - see [LAYOUT FUNCTIONS].
- `"class":"<names>"` and `"id":"<name>"` - see [LAYOUT NAMES].

An unknown kind is `#-1 UNKNOWN CHART KIND`, and a value that is not a number `#-1 ARGUMENTS MUST BE NUMBERS`.

### Examples
```sharp
> think chart(spark,3 5 9 4 7 12 6)
,-+,=#=
> think chart(bar,15 14 13,Str Dex Con,,{{"width":40,"max":20}})
Str ######################### 15
Dex ####################### 14
Con ##################### 13
> think chart(bar,15|14|13,Str|Dex|Con,|,{{"width":40,"max":20}})
Str ######################### 15
Dex ####################### 14
Con ##################### 13
```

# graph()
<!-- since: unreleased -->

`graph(<options>, <graph>)`

A directed graph in layers, each node below the nodes that link to it. *<graph>* is the JSON [GRAPH_JSON()] writes, or a Mermaid flowchart with `"syntax":"mermaid"` (see [MERMAID_JSON()]). The portal draws boxes joined by curves; a telnet client boxes and lines when the graph fits (12 nodes at most), else one line a node (`A -> B, C`); a screen reader always the lines. A loop is told under the drawing, never drawn.

Options (the first argument, which may be empty):
- `"direction":"<way>"` - `down` (the default), `right`, `up` or `left`.
- `"start":"<nodes>"` - the nodes placed first, in the order a reader hears them.
- `"labels":{...}` - text for nodes, by name; it may carry colour and links.
- `"edges":{...}` - labels for links, keyed `"A>B"`.
- `"shapes":{...}` - `box`, `round` or `diamond`, by name.
- `"highlight":"<nodes>"` - nodes drawn in the accent, such as a [GRAPH_PATH()].
- `"syntax":"mermaid"` - read *<graph>* as a Mermaid flowchart.
- `"width":<n>` and `"theme":"<theme>"` - see [LAYOUT FUNCTIONS].
- `"class":"<names>"` and `"id":"<name>"` - see [LAYOUT NAMES].

See [GRAPH DRAWINGS].

# Graph Drawings
<!-- since: unreleased -->

```sharp
> think graph({{"width":40}},json(object,W,json(array,json(string,D),json(string,R))))
    +---+
    | W |
    +-+-+
      |
  +---+--+
  v      v
+---+  +---+
| D |  | R |
+---+  +---+
```

Mermaid text is best kept in an attribute, or read from a web API, so its brackets are not run as functions; [LIT()] keeps them here:

```sharp
> think graph({{"syntax":"mermaid","width":40}},lit(graph LR; W[Whirl]-->D[Dual]; W-->|needs|R[Riposte]))
              +------+
          +-->| Dual |
+-------+ |   +------+
| Whirl +-+
+-------+ |   +---------+
          +-->| Riposte |
              +---------+
Whirl -> Riposte: needs
```

# mermaid_json()
<!-- since: unreleased -->

`mermaid_json(<text>[, <part>])`

A Mermaid flowchart as JSON. *<part>* is `graph` (the default: the JSON graph the graph functions take, an edge's label and line as its fields), `labels` (each node's label), `shapes`, or `direction`. So [JSON_GRAPH_REACH()] and the rest work on a flowchart too.

It reads the `flowchart` or `graph` header and its direction (`TD`, `TB`, `LR`, `RL`, `BT`); nodes with labels in `[ ]`, `( )` or `{ }`; links `-->`, `---`, `-.->` and `==>`; and link labels `-->|text|`. Statements end at `;` or a line break. Anything else (`subgraph`, `style`, `classDef`, `click`, other diagrams) is `#-1 MERMAID: UNSUPPORTED AT LINE <n>`: links come only from [GRAPH()]'s `labels`, which you write.

### Examples
```sharp
> think mermaid_json(graph LR;A-->|needs|B;B-.->C)
{"A":{"B":{"label":"needs"}},"B":{"C":{"line":"dotted"}},"C":{}}
> think mermaid_json(graph TD;A-->B;click A call x)
#-1 MERMAID: UNSUPPORTED AT LINE 1
```

# video()
<!-- since: unreleased -->

`video(<address>[, <options>])`

A clip. The portal plays it with controls, never by itself; every other client gets its caption and address after a play mark (`Season trailer: https://...`), and a screen reader its caption. It needs what [IMAGE()] needs, and a host `image_hosts` refuses is written as words.

Options (the last argument, which may be empty):
- `"caption":"<text>"` - what the clip is.
- `"poster":"<address>"` - a picture shown before it plays.
- `"width":<n>` - see [LAYOUT FUNCTIONS].
- `"class":"<names>"` and `"id":"<name>"` - see [LAYOUT NAMES].


# areas()
<!-- since: unreleased -->

`areas(<options>, <template>, <name1>, <block1>[, ... <nameN>, <blockN>])`

Blocks in the named regions of *<template>*, as a page lays out a sheet: `|` splits the rows and spaces the regions; a repeated name spans those cells. Each block may be any layout, a [CARD()] included. The portal draws a grid; a telnet client rows and columns, or the regions in template order when too narrow, as a screen reader hears them. [GRID()] with `"template"` does the same for a list.

Options (the first argument, which may be empty):
- `"gap":<n>` - spaces between the columns; two by default.
- `"joined":true` - the regions in one box with shared edges, each region's title in the line above it, in the portal and a telnet client alike; regions too narrow to sit side by side stack inside it.
- `"border":"<style>"` and the border pieces - see [LAYOUT BORDERS]. They set the border of every box and rule inside that names none.
- `"theme":"<theme>"` and `"width":<n>` - see [LAYOUT FUNCTIONS].
- `"class":"<names>"` and `"id":"<name>"` - see [LAYOUT NAMES].

In the portal the region `side` is the grid area `side` with the class `ms-area-side`, so a stylesheet can rearrange regions by name (see [LAYOUT NAMES]). A name of letters, digits, `-` and `_`, starting with a letter, is kept; any other is numbered.

A region that is not a rectangle, or rows of different lengths, are `#-1 INVALID AREA TEMPLATE`; a name the template lacks is `#-1 NO SUCH AREA`.

### Example
```sharp
> think areas({{"width":40}},head head|side main,head,Raya,side,Str 15,main,Fighter 3)
Raya
Str 15               Fighter 3
```

# Layout Names
<!-- since: unreleased -->

The layout functions that draw a block from JSON options take `"class"` and `"id"` options: box(), card(), rule(), flex(), fields(), tree(), grid(), areas(), bullets(), gauge(), details(), steps(), timeline(), tabs(), gallery(), datatable(), chart(), graph(), video(), form(), callout(), stat(), pager() and figure() (and their `l` forms, lcrumbs() included). image() takes them too, on the picture. when(), tip() and copy() mark text rather than draw a block, and take none. They are names a stylesheet in the portal can find a block by: a Custom portal theme's, or a package's. `"class":"sheet wide"` gives it the classes `ms-c-sheet` and `ms-c-wide`, and `"id":"abilities"` the id `ms-id-abilities`, on the element the portal draws it as. Each name starts with a letter and holds letters, digits, `-` and `_`; a block takes eight classes at most. Telnet clients and screen readers ignore them. An areas() region is also its grid area, so `.ms-c-sheet .ms-areas { grid-template-areas: "head" "main" "side"; grid-template-columns: 1fr; }` stacks a sheet's regions.

```sharp
> think card(15,Strength,,{{"class":"ability","id":"str","width":20}})
+===< Strength >===+
| 15               |
+==================+
```

::: seealso
- [LAYOUT FUNCTIONS]
- [CARD()]
:::
