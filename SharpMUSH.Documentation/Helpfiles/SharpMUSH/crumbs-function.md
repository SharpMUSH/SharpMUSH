<!-- help-article
{
  "corpus": "help",
  "id": "crumbs-function",
  "lookup": "crumbs()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "crumbs() examples"
    }
  ]
}
-->
# crumbs()

`crumbs(<item1>[, ... <itemN>])`

Where a reader is, as the path to it: `Wiki > Rules > Combat`, the last item the page they are on. Any item may be a [CMDLINK()] that goes back to that place; a client that cannot click it shows its text, so text that names the place reads well everywhere. Empty items are left out. [LCRUMBS()] takes the items as one list.

A UTF-8 terminal and the portal separate the items with an angle quote. A trail too wide for the reader keeps its first and last items and draws the ones between as an ellipsis (`...` without UTF-8). A screen reader hears `Wiki, Rules, Combat, current page`. The web portal draws a breadcrumb bar.

To give the trail options, such as a `"class"` for the portal's stylesheet, use [LCRUMBS()]: crumbs() takes any number of items, so it has no place for them.

- [crumbs() examples]: plain items and items that are links

::: seealso
- [LCRUMBS()]
- [PAGER()]
- [CMDLINK()]
- [LAYOUT FUNCTIONS]
:::

## Examples

```sharp
> think crumbs(Wiki,Rules,Combat)
Wiki > Rules > Combat
> think crumbs(cmdlink(Wiki,+wiki),cmdlink(Rules,+wiki Rules),Combat)
Wiki > Rules > Combat
```
