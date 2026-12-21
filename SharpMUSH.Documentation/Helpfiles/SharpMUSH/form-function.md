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
    },
    {
      "id": "edit-forms",
      "heading": "Edit forms",
      "lookup": "form() edit forms"
    }
  ]
}
-->
# form()

`form(<command>, <button>, <options>, <fill command>, <field1>[, ... <field10>])`

A form a player fills in and sends: an application, a board post, a shop order. Sending it runs *<command>* as if the player typed it, with `%0` to `%9` replaced by their answers in field order. Each field comes from [FIELD()]; a form takes 1 to 10.

*<command>* is kept as written, not evaluated; braces round the whole of it are removed. It runs with the player's own permissions, so a form needs none of its own. Use [FORMTRIGGER()] to run code of yours instead.

- The web portal draws the form, with a box for each field and a button labelled *<button>*.
- Every other client, Pueblo included, and a screen reader, gets each field in words and a link to *<fill command>* and the form's id, or is told to type them. Empty means [@FILL], which asks for each answer in turn; name your own, such as `+join/fill`, to take over.

The game checks every answer when the form comes back, whatever the client checked: a required field left empty, a number out of range or a choice the form did not offer is refused with a message saying which field, and nothing runs.

A form is kept in the world under an id made from what it holds, so the same form() gives the same id.

- [form() options]: card, title, colours, layout, lock, status and theme
- [form() examples]: an application form, a form without a card
- [form() edit forms]: start with what is stored and save it back

::: seealso
- [FIELD()]
- [FORMTRIGGER()]
- [@FILL]
- [CARD()]
- [LAYOUT FUNCTIONS]
:::

## Options

Options (the third argument, which may be empty). A form sits on a [CARD()] unless they say otherwise:
- `"card":false` - draw the form on its own, with no card round it.
- `"title":"<text>"` - the card's title.
- `"background":"<tone>"` - tint the card in a [TONE()] colour, as card() does.
- `"button":"<tone>"` - colour the send button in the portal with a [TONE()] colour, such as `error` for a form that deletes something.
- `"labels":"beside"` - put each label to the left of its box in the portal; `"above"`, the default, puts it over the box.
- `"lock":"<key>"` - a lock key, as [@LOCK] takes, that whoever sends the form must pass, such as `FLAG^WIZARD`. It is read as the form's author reads it, so `me` is the author. Anyone else is told `Permission denied. You may not send this form.`
- `"status":"<word>"` - mark the form in the portal with the class `ms-form-status-<word>`, such as `completed`, for CSS to style; the game keeps no status. Sending marks it `sending`, then `sent` or `refused`.
- `"width":<n>` - the width to draw it at; the reader's by default.
- `"theme":"<theme>"` - colours for the layout; see [LAYOUT THEMES].

## Examples

```sharp
> think form(+apply %0=%1,Apply,{{"title":"Apply"}},,field(text,Character name,{{"required":true}}),field(choice,Faction,Crown|Guild|Free))
+==================================< Apply >=================================+
| * Character name (required)                                                |
| * Faction: Crown, Guild or Free                                            |
| Type @fill e13fff11 to fill it in.                                         |
+============================================================================+
> think form(+apply %0,Apply,{{"card":false}},+apply/fill,field(text,Character name))
* Character name
Type +apply/fill 2f960558 to fill it in.
> think form(+apply %0,Apply,,,Just words)
#-1 FORM FIELDS COME FROM FIELD()
```

Output: what a telnet client without links sees. Sent from the portal with `Wren` and `Guild`, the first form runs `+apply Wren=Guild` as the player.

Errors: `#-1 A FORM NEEDS A COMMAND`, `#-1 A FORM NEEDS A BUTTON`, `#-1 A FORM TAKES 1 TO 10 FIELDS`, `#-1 FORM FIELDS COME FROM FIELD()`, `#-1 INVALID FILL COMMAND`, `#-1 INVALID LOCK`.

## Edit forms

A field's `value` is evaluated, so a form can start with what is stored and save the answer back. Build the field's options with [JSON()], so quotes in the stored text do not break them:

```sharp
> think [attrib_set(me/SHORT-DESC,A tall figure in a grey coat.)][form(&SHORT-DESC me=%0,Save,{{"title":"Your short description"}},,field(text,Short description,json(object,value,json(string,get(me/SHORT-DESC)))))]
+=========================< Your short description >=========================+
| * Short description                                                        |
| Type @fill 99412744 to fill it in.                                         |
+============================================================================+
```

Output: what a telnet client without links sees, after attrib_set()'s own `Set.` line. The portal shows the box holding `A tall figure in a grey coat.`, and sending it runs `&SHORT-DESC me=<the new text>` as the player. An object that builds the form for other players, in a `$`-command, can only start the box with what it may read: give the attribute the `visual` flag, or read it with an object that may. To save somewhere the player cannot set, use [FORMTRIGGER()] on an object of yours that checks `%#` and sets it.
