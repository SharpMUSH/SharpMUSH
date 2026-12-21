<!-- help-article
{
  "corpus": "help",
  "id": "formtrigger-function",
  "lookup": "formtrigger()",
  "since": "unreleased",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "formtrigger() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "formtrigger() examples"
    }
  ]
}
-->
# formtrigger()

`formtrigger(<object>/<attribute>, <button>, <options>, <fill command>, <field1>[, ... <field10>])`

A form, as [FORM()] draws it, that runs *<attribute>* on *<object>* when it is sent, as [@TRIGGER] does: `%0` to `%9` are the answers in field order, as the player gave them and not evaluated, and `%#` is the player who sent it. The code runs as *<object>*. *<fill command>* is as for form(): empty for [@FILL].

You must control *<object>*, and still control it when the form is sent; otherwise the player is told `That form can no longer be sent.` The same happens if the attribute has gone.

- [formtrigger() options]: card, title, colours, layout, lock, status and theme
- [formtrigger() examples]: a board post

::: seealso
- [FORM()]
- [FIELD()]
- [@FILL]
- [@TRIGGER]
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
> think [attrib_set(me/POST,lit(@pemit %#=Posted: %0))][formtrigger(me/POST,Post,,,field(text,Subject),field(long,Body))]
+============================================================================+
| * Subject                                                                  |
| * Body (several lines)                                                     |
| Type @fill 68a050dc to fill it in.                                         |
+============================================================================+
> think formtrigger(me/NOTHERE,Post,,,field(text,Subject))
#-1 NO SUCH ATTRIBUTE
```

Output: what a telnet client without links sees, after [ATTRIB_SET()]'s own `Set.` line. Sending the form with the subject `Lamps` tells the player `Posted: Lamps`.

Errors: those of [FORM()], `#-1 PERMISSION DENIED` when you do not control the object, and `#-1 NO SUCH ATTRIBUTE`.
