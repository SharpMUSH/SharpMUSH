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
- `long` - several lines. Typed at an [@FILLFORM] prompt, `%r` starts a new line.

It returns the field as JSON, for form() to read.

```sharp
> think field(choice,Faction,Crown|Guild|Free,{{"required":true}})
{"kind":"choice","label":"Faction","choices":["Crown","Guild","Free"],"required":true}
> think field(number,Age,{{"min":16,"max":99}})
{"kind":"number","label":"Age","min":16,"max":99}
> think field(colour,Eyes)
#-1 UNKNOWN FIELD KIND
```

Errors: `#-1 UNKNOWN FIELD KIND`, `#-1 A FIELD NEEDS A LABEL`, `#-1 A CHOICE FIELD NEEDS CHOICES`, `#-1 ONLY A CHOICE FIELD TAKES CHOICES`.

- [field() options]: required, limits, placeholder and starting value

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
