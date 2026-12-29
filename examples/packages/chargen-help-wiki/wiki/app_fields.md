Each field has options, set with `+apps/field/<option> <key>=<value>`. An empty value puts one back to
its default, and `+apps/field <key>` marks the options left at it.

| Option | Value |
|---|---|
| `label` | what the form calls it |
| `section` | the section it is in |
| `type` | `text` (a line), `long` (paragraphs) or `choice` |
| `choices` | for a choice field: the choices, split by vertical bars |
| `required` | `yes` when it must be filled in before submitting |
| `max` | the most characters: 500 for text and as many as an attribute holds for long by default, in each chapter for a field in chapters |
| `order` | where it comes in its section |
| `help` | a line shown under an empty field |
| `attribute` | the attribute on the character that holds the answer: the key by default. One with a `*` is a pattern, and the field comes in chapters ([[+help app chapters|help:chargen.app_chapters]]) |
| `chapters` | for a field in chapters, how many it may have: 20 by default, up to 100 |

Example:

```
+apps/field/choices archetype=Fighter|Scholar|Rogue|Mystic
```

Output: `[APP] Done: Archetype choices: Fighter|Scholar|Rogue|Mystic`

**See also:** [[app form|help:chargen.app_form]] · [[app chapters|help:chargen.app_chapters]]
