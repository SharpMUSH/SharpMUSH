<!-- help-article
{
  "corpus": "help",
  "id": "ifpicture-function",
  "lookup": "ifpicture()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "who-sees",
      "heading": "Who sees it",
      "lookup": "ifpicture() who sees it"
    },
    {
      "id": "in-a-box",
      "heading": "In a box",
      "lookup": "ifpicture() in a box"
    },
    {
      "id": "example",
      "heading": "Example",
      "lookup": "ifpicture() example"
    }
  ]
}
-->
# ifpicture()

`ifpicture(<content>[, <otherwise>])`

Shows *<content>* only to a reader whose client can draw its pictures where they are, such as inside a box. Everyone else sees *<otherwise>*, or nothing.

- [ifpicture() who sees it]: which clients get the content
- [ifpicture() in a box]: a picture section of a box
- [ifpicture() example]: a card with a picture section

::: seealso
- [FIGURE()]
- [IMAGE()]
- [BOX()]
- [LAYOUT FUNCTIONS]
- [DETAILS()]
- [GRAPHICS]
:::

## Who sees it

Each reader's client is checked when the text is sent to them:

- The web portal sees *<content>*.
- A terminal sent pictures (Kitty, iTerm2, Sixel or half blocks; see [GRAPHICS] for how its method is chosen) and an MXP client that draws `IMAGE` see *<content>*, once the game has fetched each picture.
- A Pueblo client, a terminal with graphics off and an MXP client without `IMAGE` see *<otherwise>*.
- A screen reader hears *<otherwise>*.

Every [FIGURE()] in *<content>* has to be drawn as its picture. If one cannot be (the caller may not show pictures, `image_hosts` refuses its host, or the picture cannot be fetched), the reader sees *<otherwise>*.

On its own line with nothing for the reader, ifpicture() leaves no empty line.

```sharp
> think ifpicture(figure(/assets/logo.png,The game's logo,=^.^=),The logo is on the portal.)
The logo is on the portal.
```

Output: what a telnet client without pictures sees. The portal shows the picture.

## In a box

On a line of its own in a [BOX()] body, ifpicture() is a section of the box. A [RULE()] at its start divides the box. A reader who does not see it gets the box without it, with no empty line and no broken sides.

Put a picture in a box this way, not as a bare figure() or image(). A Pueblo client puts a picture on a line of its own, which breaks the box around it.

## Example

```sharp
> think box(Name: Ada%r[ifpicture([rule(Picture)]%r[figure(/assets/logo.png,The game's logo,=^.^=)])]%rAge: 30,,20,{{"border":"ascii"}})
+------------------+
| Name: Ada        |
| Age: 30          |
+------------------+
```

Output: a client that draws pictures sees a `Picture` divider and the picture between the two lines. A client that does not sees the box above.
