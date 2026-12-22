<!-- help-article
{
  "corpus": "help",
  "id": "steps-function",
  "lookup": "steps()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "steps() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "steps() examples"
    }
  ]
}
-->
# steps()

`steps(<current>, <list>[, <delimiter>[, <options>]])`

Where a reader is in a run of stages, such as character generation or an application: the stages in *<list>* before *<current>* are done, *<current>* is under way, and the rest are to come. *<current>* is a stage's number, from 1, or its name. `0` means none has started and one past the last means all are done; anything else returns `#-1 NO SUCH STEP`. *<delimiter>* splits the list; a space by default.

A terminal gets the stages on one line, each marked done, current or to come: a tick, a filled dot and an empty dot on a UTF-8 terminal, `[x]`, `[>]` and `[ ]` without UTF-8. When that line does not fit, it is `Step 2 of 3: Concept`. A screen reader hears `Step 2 of 3: Concept. Done: Name.` The web portal draws circles along a line, the current one filled.

- [steps() options]: down the page, width and theme
- [steps() examples]: on one line, by name, and too narrow

::: seealso
- [TIMELINE()]
- [BULLETS()]
- [LAYOUT FUNCTIONS]
:::

## Options

Options (the last argument, which may be empty):
- `"vertical":true` - one stage on each line.
- `"width":<n>` and `"theme":"<theme>"` - as [BOX()] takes them.
- `"class":"<names>"` and `"id":"<name>"` - names the portal's stylesheet can find it by; see [LAYOUT NAMES].

### Example
```sharp
> think steps(Concept,Name|Concept|Stats,|,{{"vertical":true}})
[x] Name
[>] Concept
[ ] Stats
```

## Examples

```sharp
> think steps(2,Name Concept Stats Submit)
[x] Name - [>] Concept - [ ] Stats - [ ] Submit
> think steps(Concept,Name|Concept|Stats,|)
[x] Name - [>] Concept - [ ] Stats
> think steps(2,Name Concept Stats Submit,,{{"width":20}})
Step 2 of 4: Concept
> think steps(Gear,Name Concept Stats)
#-1 NO SUCH STEP
```
