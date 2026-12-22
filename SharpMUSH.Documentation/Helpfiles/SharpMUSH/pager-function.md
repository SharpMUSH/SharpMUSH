<!-- help-article
{
  "corpus": "help",
  "id": "pager-function",
  "lookup": "pager()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "pager() examples"
    }
  ]
}
-->
# pager()

`pager(<page>, <pages>[, <previous>[, <next>[, <output delimiter>[, <options>]]]])`

The line under a long listing: `Page 3 of 7` between *<previous>* and *<next>*, which are whatever the code writes for the pages either side, usually a [CMDLINK()] or the command to type. An empty one is left out, as on the first and last pages. *<page>* and *<pages>* are whole numbers from 1, *<page>* no more than *<pages>*, or it returns `#-1 ARGUMENT OUT OF RANGE`.

Given *<output delimiter>*, even an empty one, it returns the three parts as a list split by it instead of a line, for the code to place with [ELEMENTS()] or [EXTRACT()]. Left empty with *<options>* after it, it draws the line. *<options>* takes `"width"`, `"theme"`, `"class"` and `"id"`, as the other layout functions do; see [LAYOUT NAMES].

A screen reader hears the count first, then each of the others on its own line. The web portal draws them as buttons either side of the count.

- [pager() examples]: with commands, with a link, as a list, out of range

::: seealso
- [CRUMBS()]
- [CMDLINK()]
- [LAYOUT FUNCTIONS]
:::

## Examples

```sharp
> think pager(3,7,< +bb/page 2,+bb/page 4 >)
< +bb/page 2  Page 3 of 7  +bb/page 4 >
> think pager(1,7,,cmdlink(Next,+bb/page 2))
Page 1 of 7  Next
> think pager(3,7,Prev,Next,|)
Prev|Page 3 of 7|Next
> think pager(8,7)
#-1 ARGUMENT OUT OF RANGE
```
