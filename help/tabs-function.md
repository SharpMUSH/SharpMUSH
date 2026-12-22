<!-- help-article
{
  "corpus": "help",
  "id": "tabs-function",
  "lookup": "tabs()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "tabs() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "tabs() examples"
    }
  ]
}
-->
# tabs()

`tabs(<options>, <label1>, <content1>[, ... <labelN>, <contentN>][, <otherwise>])`

Panes the web portal shows one at a time under a strip of their labels, such as a sheet's Stats, Skills and Gear. Each *<content>* may hold line breaks and other layouts.

Only the portal switches panes in place. A last argument with no pair, *<otherwise>*, is what every other reader is sent, the way [SWITCH()] takes a default: a short version, or the commands that show each pane. Without it they get every pane, one after another, under a rule bearing its label, and a screen reader hears each label before its pane. [LTABS()] takes the labels and contents as lists.

Every pane is sent with the layout, so keep out of it what the reader may not see.

- [tabs() options]: the pane that opens first, borders, width and theme
- [tabs() examples]: every pane stacked, and a line for telnet

::: seealso
- [LTABS()]
- [DETAILS()]
- [LAYOUT FUNCTIONS]
:::

## Options

Options (the first argument, which may be empty):
- `"selected":<n>` - the pane the portal opens first; 1 by default. Out of range returns `#-1 LAYOUT OPTION SELECTED: ARGUMENT OUT OF RANGE`.
- `"border":"<style>"` and the border pieces - see [LAYOUT BORDERS]. They set the rules and boxes inside.
- `"width":<n>` and `"theme":"<theme>"` - as [BOX()] takes them.
- `"class":"<names>"` and `"id":"<name>"` - names the portal's stylesheet can find it by; see [LAYOUT NAMES].

### Example
```sharp
> think tabs({{"selected":3}},Stats,Str 3,Gear,Sword)
#-1 LAYOUT OPTION SELECTED: ARGUMENT OUT OF RANGE
```

## Examples

```sharp
> think tabs({{"width":30}},Stats,Str 3%rDex 2,Gear,Sword)
===========< Stats >==========
Str 3
Dex 2
===========< Gear >===========
Sword
> think tabs({{"selected":2}},Stats,Str 3,Gear,Sword,Type +sheet/stats or +sheet/gear.)
Type +sheet/stats or +sheet/gear.
```
