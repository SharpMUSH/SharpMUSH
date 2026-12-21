<!-- help-article
{
  "corpus": "help",
  "id": "form-function",
  "lookup": "form()",
  "since": "unreleased",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "form() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "form() examples"
    }
  ]
}
-->
# form()

`form(<command>, <button>, <options>, <field1>[, ... <field10>])`

A form a player fills in and sends: an application, a board post, a shop order. Sending it runs *<command>* as if the player typed it, with `%0` to `%9` replaced by their answers in field order. Each field comes from [FIELD()]; a form takes 1 to 10.

*<command>* is kept as written, not evaluated, so write `%0` in it as it is. Braces round the whole of it are removed. Sending a form runs a command the player could have typed themselves, with their own permissions, so it needs no permission of its own. Use [FORMTRIGGER()] to run code of yours instead.

- The web portal draws the form, with a box for each field and a button labelled *<button>*.
- A Pueblo client draws the form itself and sends it back.
- Every other client, and a screen reader, gets each field in words and a link that starts [@FORM], which asks for each answer in turn. A client without links is told to type it.

The game checks every answer when the form comes back, whatever the client checked: a required field left empty, a number out of range or a choice the form did not offer is refused with a message saying which field, and nothing runs.

A form is kept in the world under an id made from what it holds, so the same form() always gives the same id and an old copy still works. [@FORM] with an id no form holds says `There is no form <id>.`

- [form() options]: card, title, background, width and theme
- [form() examples]: an application form, a form without a card

::: seealso
- [FIELD()]
- [FORMTRIGGER()]
- [@FORM]
- [PUEBLOFORM]
- [CARD()]
- [LAYOUT FUNCTIONS]
:::

## Options

Options (the third argument, which may be empty). A form sits on a [CARD()] unless they say otherwise:
- `"card":false` - draw the form on its own, with no card round it.
- `"title":"<text>"` - the card's title.
- `"background":"<tone>"` - tint the card in a [TONE()] colour, as card() does.
- `"width":<n>` - the width to draw it at; the reader's by default.
- `"theme":"<theme>"` - colours for the layout; see [LAYOUT THEMES].

## Examples

```sharp
> think form(+apply %0=%1,Apply,{{"title":"Apply"}},field(text,Character name,{{"required":true}}),field(choice,Faction,Crown|Guild|Free))
+==================================< Apply >=================================+
| * Character name (required)                                                |
| * Faction: Crown, Guild or Free                                            |
| Type @form e13fff11 to fill it in.                                         |
+============================================================================+
> think form(+apply %0,Apply,{{"card":false}},field(text,Character name))
* Character name
Type @form 2f960558 to fill it in.
> think form(+apply %0,Apply,,Just words)
#-1 FORM FIELDS COME FROM FIELD()
```

Output: what a telnet client without links sees. Sent from the portal with `Wren` and `Guild`, the first form runs `+apply Wren=Guild` as the player.

Errors: `#-1 A FORM NEEDS A COMMAND`, `#-1 A FORM NEEDS A BUTTON`, `#-1 A FORM TAKES 1 TO 10 FIELDS`, `#-1 FORM FIELDS COME FROM FIELD()`.
