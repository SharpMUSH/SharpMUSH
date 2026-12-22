<!-- help-article
{
  "corpus": "help",
  "id": "gallery-function",
  "lookup": "gallery()",
  "since": "unreleased",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "gallery() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "gallery() examples"
    }
  ]
}
-->
# gallery()

`gallery(<options>, <item1>[, ... <itemN>])`

Pictures side by side, each with a caption under it: the cast of a scene, the rooms of a house, a character's portraits. Each item is an [IMAGE()], with any text beside it as its caption.

- The web portal draws a grid of equal tiles. A tile opens its picture full size in a new tab.
- A terminal that draws pictures puts as many tiles across as fit.
- MXP and Pueblo clients get each picture with its caption under it, one after another.
- A telnet client that draws no pictures gets each address and caption, or each description and caption when set to show descriptions. A screen reader hears each caption, then the description.

An item with no picture in it returns `#-1 GALLERY ITEMS MUST HOLD A PICTURE`. Since [IMAGE()] returns words for a host `image_hosts` refuses, such an item returns it too.

- [gallery() options]: width, tile size and theme
- [gallery() examples]: two portraits, an item with no picture, one list

[LGALLERY()] takes the items in one list instead.

::: seealso
- [LGALLERY()]
- [IMAGE()]
- [FIGURE()]
- [CARD()]
- [LAYOUT FUNCTIONS]
:::

## Options

Options (the first argument, which may be empty):
- `"width":<n>` - the width to draw it at; the reader's by default.
- `"tile":<n>` - how many cells wide a tile is, 4 to 200. 20 by default.
- `"theme":"<theme>"` - colours for the layout; see [LAYOUT THEMES].
- `"class":"<names>"` and `"id":"<name>"` - names the portal's stylesheet can find it by; see [LAYOUT NAMES].

## Examples

```sharp
> think gallery(,image(https://example.com/wren.png,Wren at the lamp)Wren,image(https://example.com/tam.png,Tam on the pier)Tam)
[Wren at the lamp]
Wren
[Tam on the pier]
Tam
> think gallery(,Just words)
#-1 GALLERY ITEMS MUST HOLD A PICTURE
```

Output: what a client set to show descriptions sees. A telnet client that draws no pictures sees each address instead, `https://example.com/wren.png` and `https://example.com/tam.png`.
