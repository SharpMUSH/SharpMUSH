<!-- help-article
{
  "corpus": "help",
  "id": "timeline-function",
  "lookup": "timeline()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "timeline() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "timeline() examples"
    }
  ]
}
-->
# timeline()

`timeline(<options>, <when1>, <entry1>[, ... <whenN>, <entryN>])`

Dated entries in order along a line: a character's history, a job's log, an in-character calendar. Each *<when>* is a date or time on one line; each *<entry>* is what happened, and may hold line breaks and other layouts. The arguments after *<options>* come in pairs; an odd one out returns `#-1 FUNCTION (TIMELINE) EXPECTS AN EVEN NUMBER OF ARGUMENTS`. [LTIMELINE()] takes the pairs as one list.

A terminal gets one line to an entry, `Dec 1  o Raya joins House Venn`, with the dates in a column of their own. An entry's further lines sit in its text column with the line (`|`) beside them down to the next dot. A UTF-8 terminal draws a round dot and a solid line. A screen reader hears `Dec 1: Raya joins House Venn`, then any further lines. The web portal draws a line with a dot for each entry.

- [timeline() options]: rows, spaced, across, and dates above
- [timeline() examples]: a short history, spaced and across

::: seealso
- [LTIMELINE()]
- [STEPS()]
- [LAYOUT FUNCTIONS]
:::

## Options

Options (the first argument, which may be empty):
- `"layout":"rows"` - `rows`, one line to an entry (the default); `spaced`, a line of the timeline between entries; or `across`, the dates along one line with each entry under its date, which falls back to rows when the entries do not fit the reader's width
- `"dates":"beside"` - `beside`, in a column left of the line (the default), or `above`, each on a line of its own over its entry, which leaves the text the whole width
- `"width":<n>` and `"theme":"<theme>"` - as [BOX()] takes them.
- `"class":"<names>"` and `"id":"<name>"` - names the portal's stylesheet can find it by; see [LAYOUT NAMES].

### Example
```sharp
> think timeline({{"dates":"above"}},Dec 1,Raya joins House Venn,Dec 12,The duel)
Dec 1
o Raya joins House Venn
Dec 12
o The duel
```

## Examples

```sharp
> think timeline({{}},Dec 1,Raya joins House Venn,Dec 12,The duel%rat dawn,Jan 3,Exiled)
Dec 1  o Raya joins House Venn
Dec 12 o The duel
       | at dawn
Jan 3  o Exiled
> think timeline({{"layout":"spaced"}},Dec 1,Joins Venn,Dec 12,The duel)
Dec 1  o Joins Venn
       |
Dec 12 o The duel
> think timeline({{"layout":"across","width":40}},Dec 1,Joins Venn,Dec 12,The duel)
Dec 1                Dec 12
o--------------------o
Joins Venn           The duel
> think timeline({{}},Dec 1,Joined,Dec 4)
#-1 FUNCTION (TIMELINE) EXPECTS AN EVEN NUMBER OF ARGUMENTS
```
