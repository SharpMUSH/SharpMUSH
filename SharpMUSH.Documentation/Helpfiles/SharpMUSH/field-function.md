<!-- help-article
{
  "corpus": "help",
  "id": "field-function",
  "lookup": "field()",
  "since": "unreleased",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "field() options"
    },
    {
      "id": "checks",
      "heading": "Checks",
      "lookup": "field() checks"
    }
  ]
}
-->
# field()

`field(<kind>, <label>[, <choices>][, <options>])`

One field of a [FORM()] or [FORMTRIGGER()], labelled *<label>*. *<kind>* is one of:

- `text` - one line of text.
- `number` - a whole number.
- `choice` - one of *<choices>*, given next and split on `|`.
- `check` - a box ticked or not. Its answer is `1` when ticked and `0` when not.
- `long` - several lines. Typed at an [@FILL] prompt, `%r` starts a new line.

It returns the field as JSON, for form() to read.

```sharp
> think field(choice,Faction,Crown|Guild|Free,{{"required":true}})
{"kind":"choice","label":"Faction","choices":["Crown","Guild","Free"],"required":true}
> think field(number,Age,{{"min":16,"max":99}})
{"kind":"number","label":"Age","min":16,"max":99}
> think field(colour,Eyes)
#-1 UNKNOWN FIELD KIND
```

Errors: `#-1 UNKNOWN FIELD KIND`, `#-1 A FIELD NEEDS A LABEL`, `#-1 A CHOICE FIELD NEEDS CHOICES`, `#-1 CHOICES MUST DIFFER` (two choices the same but for case), `#-1 ONLY A CHOICE FIELD TAKES CHOICES`.

- [field() options]: required, limits, placeholder, starting value, hint and width
- [field() checks]: what choices send, and an answer checked by your own code

::: seealso
- [FORM()]
- [FORMTRIGGER()]
:::

## Options

Options (the last argument, which may be empty):
- `"required":true` - the form is not sent without it. A required `check` must be ticked.
- `"min":<n>` - a number's least value, or the fewest characters of text.
- `"max":<n>` - a number's greatest value, or the most characters of text.
- `"placeholder":"<text>"` - a grey example in the empty box, in the portal.
- `"value":"<text>"` - the answer it starts with: text, a choice, or `1` for a ticked box.
- `"hint":"<text>"` - a line of help under the box in the portal, and after the question at an [@FILL] prompt.
- `"width":<n>` - how many characters wide the box is drawn in the portal, from 1 to 200. Full width by default.
- `"values":"<value>|<value>..."` - what a `choice`'s choices send; see [field() checks].
- `"check":"<object>/<attribute>"` - your own code that checks the answer; see [field() checks].

Choices are evaluated, so they can come from the game: `iter(lcon(here,player),name(##),,|)` offers everyone in the room.

## Checks

`"values"` gives what each choice sends, split by `|` in the same order as the choices, so a player picks `Harbour Watch` and the command gets `watch`. There must be one per choice.

`"check"` runs *<attribute>* on *<object>* as [U()] does when the form comes back: `%0` is the answer (a choice's value, when it has one) and `%1` the player sending it. An empty result lets the answer through; anything else is what the player is told, and nothing runs. The form's author must control *<object>*, when the form is made and when it is sent.

```sharp
> &CHECK.NAME Desk=[if(pmatch(%0),That name is taken.)]
> think field(text,Name,{{"required":true,"check":"Desk/CHECK.NAME"}})
{"kind":"text","label":"Name","required":true,"check":"Desk/CHECK.NAME"}
> think field(choice,Post,Harbour Watch|Guild Hall,{{"values":"watch|guild"}})
{"kind":"choice","label":"Post","choices":["Harbour Watch","Guild Hall"],"values":["watch","guild"]}
> think field(choice,Post,Harbour Watch|Guild Hall,{{"values":"watch"}})
#-1 VALUES MUST MATCH CHOICES
```

Output: the JSON form() reads. A check that fails or runs out of time refuses the answer with `That answer could not be checked.`

Errors: `#-1 VALUES MUST MATCH CHOICES`, `#-1 ONLY A CHOICE FIELD TAKES VALUES`, `#-1 A CHECK IS AN OBJECT/ATTRIBUTE`. form() gives `#-1 PERMISSION DENIED` when its author does not control the check's object, and `#-1 NO SUCH ATTRIBUTE` when the attribute is not there.
