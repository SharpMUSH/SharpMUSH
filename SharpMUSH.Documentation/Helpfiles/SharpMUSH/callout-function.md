<!-- help-article
{
  "corpus": "help",
  "id": "callout-function",
  "lookup": "callout()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "readers",
      "heading": "What each client sees",
      "lookup": "callout() readers"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "callout() examples"
    }
  ]
}
-->
# callout()

`callout(<kind>, <body>[, <title>[, <options>]])`

*<body>* under a title, beside a bar in the kind's colour, for a note a reader should not miss. The title starts with the kind's icon and word, then *<title>* when there is one, so a reader without colour still knows what kind of note it is. *<kind>* is one of:

- `note` (or `info`) - something worth knowing, in the info colour
- `tip` - a suggestion, in the success colour
- `important` - something not to miss, in purple
- `warning` (or `caution`) - a risk, in the warning colour
- `danger` - harm or loss, in the error colour
- `secret` - something for those who can read it, in pink

These are the kinds a wiki page's `:::note[Title]` boxes take. *<body>* may hold line breaks and other layouts. An unknown kind returns `#-1 UNKNOWN CALLOUT KIND`.

Keep commands and code a reader should copy outside a callout: the bar is part of each line a terminal is sent.

*<options>* takes `"width"`, `"theme"`, `"class"` and `"id"`, as the other layout functions do; see [LAYOUT NAMES]. The kind comes first because a callout always needs one; [BADGE()] takes its kind last because it may be left out.

- [callout() readers]: the bar, the icon and the colours on each client
- [callout() examples]: a warning, a note without a title

::: seealso
- [NOTICE()]
- [DETAILS()]
- [LAYOUT FUNCTIONS]
:::

## What each client sees

A UTF-8 terminal draws the bar as a heavy vertical line and the icon as a symbol for its kind. A client without UTF-8 gets `|` for the bar and a letter for the icon: `i` note, `*` tip, `!` important and warning, `X` danger, `#` secret. The web portal draws a coloured strip beside the body. A screen reader hears the title and the body, without the bar.

The colours are theme colours, as [TONE()]'s are, so each reader sees them in their own theme.

### Example
```sharp
> think callout(tip,Use +help first.,Stuck?)
| * Tip: Stuck?
| Use +help first.
```

## Examples

```sharp
> think callout(warning,Poses here are logged.,Combat zone)
| ! Warning: Combat zone
| Poses here are logged.
> think callout(note,Scenes start at 8pm.)
| i Note
| Scenes start at 8pm.
> think callout(hint,x)
#-1 UNKNOWN CALLOUT KIND
```
