<!-- help-article
{
  "corpus": "help",
  "id": "card-function",
  "lookup": "card()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "card() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "card() examples"
    }
  ]
}
-->
# card()

`card(<body>[, <title>[, <footer>[, <options>]]])`

*<body>* in a panel, with *<title>* in its top edge and *<footer>* under a divider: a character, a scene, a shop item or a board post. The web portal draws a rounded panel, and a picture that starts the body (a [FIGURE()]) across its full width. A telnet client gets a box, and a screen reader hears the title, the body and the footer, one after another.

*<body>* and *<footer>* may hold line breaks and other layouts. A row of cards is a [FLEX()] of them.

Keep commands and code a reader should copy outside a card: its sides are part of each line a terminal is sent.

- [card() options]: width, border, theme, background and picture
- [card() examples]: a card with a footer, two cards side by side

::: seealso
- [BOX()]
- [GALLERY()]
- [STAT()]
- [LAYOUT FUNCTIONS]
:::

## Options

Options (the last argument, which may be empty):
- `"width":<n>` - the width to draw it at; the reader's by default.
- `"border":"<style>"` and the border pieces - see [LAYOUT BORDERS].
- `"theme":"<theme>"` - colours for its border and title; see [LAYOUT THEMES].
- `"background":"<tone>"` - any name [TONE()] takes, such as `success` or `purple`, as a soft tint behind the whole card in each reader's own theme. The portal tints the panel; a telnet client with 256 colours or more gets the tint behind every line of the card; a client with only 16 colours or none, and a screen reader, get no tint, since the nearest of 16 colours is too strong to read text over. An unknown name returns `#-1 UNKNOWN TONE`.
- `"picture":"<address>"` - a picture the portal lays behind the whole card, under a veil that keeps the text readable. It is decoration: every other client, and a screen reader, gets the card without it. It is kept only when the caller may show pictures, as for [IMAGE()], and `image_hosts` allows its host; otherwise it is left out.
- `"class":"<names>"` and `"id":"<name>"` - names the portal's stylesheet can find it by; see [LAYOUT NAMES].

### Example
```sharp
> think card(Hi,,,{{"background":"sparkly"}})
#-1 UNKNOWN TONE
```

## Examples

```sharp
> think card(A blade of House Venn.,Raya,Seen today,{{"width":40}})
+===============< Raya >===============+
| A blade of House Venn.               |
+======================================+
| Seen today                           |
+======================================+
> think flex({{"width":40}},card(12 online,Players),card(3 running,Scenes))
+===< Players >===+  +====< Scenes >===+
| 12 online       |  | 3 running       |
+=================+  +=================+
```
