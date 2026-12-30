<!-- help-article
{
  "corpus": "help",
  "id": "datatable-function",
  "lookup": "datatable()",
  "since": "0.9.0",
  "aliases": [],
  "sections": [
    {
      "id": "narrow-screens",
      "heading": "Narrow screens",
      "lookup": "datatable() narrow screens"
    },
    {
      "id": "options",
      "heading": "Options",
      "lookup": "datatable() options"
    },
    {
      "id": "delimiters",
      "heading": "Delimiters",
      "lookup": "datatable() delimiters"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "datatable() examples"
    }
  ]
}
-->
# datatable()

`datatable(<options>, <headings>[, <row1>, ... , <rowN>])`

Rows under headings. The headings and each row's cells are split by `|`, or by the text the `delim` option names. The table takes the whole width: each column gets the width of its widest cell and a share of what is left. Begin a heading with `<`, `-` or `>`, as in [ALIGN()], to place its column's text left, centred or right.

- [datatable() narrow screens]: how a table too wide gives way
- [datatable() options]: priority, widths, wrapping, growth, separators and stripes
- [datatable() delimiters]: splitting cells on something other than `|`
- [datatable() examples]: one table at three widths

::: seealso
- [DATACOLUMNS()]
- [LDATATABLE()]
- [GRID()]
- [FIELDS()]
- [LAYOUT FUNCTIONS]
- [GAUGE()]
- [SCHEMARENDER()]
:::

## Narrow screens

When the table is too wide, the columns that wrap give way first, widest first, down to their least widths. If it is still too wide, the least important column is left out, then the next. A column that does not wrap is shown whole or not at all. When not even one column fits, each row is shown as labelled values instead. In the web portal it is a table; on a narrow screen it hides the columns of priority 2 or more, the least important first.

## Options

Options (the first argument, which may be empty). The lists are split by `delim`, like the cells, and a list may stop short or leave a column's place empty:
- `"border":"<style>"` and the border pieces - see [LAYOUT BORDERS]. For every box and rule inside.
- `"theme":"<theme>"` - colours for the layout and everything inside it; see [LAYOUT THEMES].
- `"width":<n>` - see [LAYOUT FUNCTIONS].
- `"priority":"<list>"` - how important each column is, 1 the most (the default); among equals the rightmost goes first.
- `"min":"<list>"` and `"max":"<list>"` - each column's least and greatest width; a wider cell wraps.
- `"nowrap":"<list>"` - the numbers of the columns that never wrap.
- `"grow":"<list>"` - each column's share of the width left once all fit, up to its greatest. Equal by default.
- `"fill":false` - columns no wider than their widest cells.
- `"gap":<n>` - spaces between the columns. Two by default.
- `"sep":"<text>"` - drawn between the columns instead of spaces; it splits nothing.
- `"rule":"<text>"` - the line under the headings. `-` by default; `"rule":""` for none.
- `"stripe":true` - every second row on the theme's `surface` colour (else dark grey); `"stripe":"<codes>"` in [ANSI()] codes, as `/#203040`. Labelled values are not striped.
- `"delim":"<text>"` - what splits headings, cells and lists; `|` by default. See [datatable() delimiters].
- `"sort":true`, `"filter":true` - portal sort buttons, filter box; `"sort":"2-"`: by column 2, down.
- `"sets":<n>` - up to *<n>* sets of rows side by side, as many as fit; 4 at most.
- `"class":"<names>"` and `"id":"<name>"` - see [LAYOUT NAMES].

## Delimiters

The `delim` option names what splits the headings, the cells and the lists in the other options. Change it when a cell can hold a `|`:

```sharp
> think datatable({{"width":30,"delim":";"}},Name;Motto,Raya;a|b)
Name            Motto
------------------------------
Raya            a|b
```

- A space, for lists other functions made: `{{"delim":" "}}`. A run of spaces splits once, so no cell can be empty.
- A newline: `{{"delim":"%r"}}`. The lists in the other options are then split by `%r` too: `"grow":"%r1"`.
- Text a player typed: a marked delimiter, written inline as `{{"delim":"%*<^>"}}`, splits only at a marked `^`. `json()` drops the mark. See [LIST SEPARATORS].

## Examples

```sharp
> think datatable({{"width":30,"nowrap":"2","min":"6||8"}},Name|>Idle|Doing,Mannaz|0s|Hooooo?,Raya|5m|Writing a scene in the garden)
Name    Idle  Doing
------------------------------
Mannaz    0s  Hooooo?
Raya      5m  Writing a scene
              in the garden
> think datatable({{"width":18,"nowrap":"2","min":"6||8"}},Name|>Idle|Doing,Mannaz|0s|Hooooo?,Raya|5m|Writing a scene in the garden)
Name          Idle
------------------
Mannaz          0s
Raya            5m
> think datatable({{"width":18,"priority":"1|3|2","nowrap":"2","min":"6||8"}},Name|>Idle|Doing,Mannaz|0s|Hooooo?,Raya|5m|Writing a scene in the garden)
Name    Doing
------------------
Mannaz  Hooooo?
Raya    Writing a
        scene in
        the garden
```
