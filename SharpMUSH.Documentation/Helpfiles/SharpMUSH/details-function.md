<!-- help-article
{
  "corpus": "help",
  "id": "details-function",
  "lookup": "details()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "options",
      "heading": "Options",
      "lookup": "details() options"
    },
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "details() examples"
    }
  ]
}
-->
# details()

`details(<summary>, <content>[, <otherwise>[, <options>]])`

*<summary>* as a line the web portal opens to show *<content>*, for spoilers, long rules or a sheet section a reader may skip. A client that cannot open it in place, such as a telnet client or a screen reader on one, is sent *<otherwise>* instead, or the summary line alone when there is none. It is never sent *<content>*.

Write *<otherwise>* for the readers who cannot open it: a command that shows the content, a short version, or the content itself. *<content>* and *<otherwise>* may hold line breaks and other layouts.

- [details() options]: open from the start
- [details() examples]: a summary alone, and a command for telnet readers

::: seealso
- [CALLOUT()]
- [IFPICTURE()]
- [LAYOUT FUNCTIONS]
- [TABS()]
:::

## Options

Options (the last argument, which may be empty):
- `"open":true` - the portal shows it open until the reader closes it.
- `"class":"<names>"` and `"id":"<name>"` - names the portal's stylesheet can find it by; see [LAYOUT NAMES].

### Example
```sharp
> think details(House rules,No godmoding.,,{{"open":true}})
House rules
```

## Examples

```sharp
> think details(House rules,No godmoding.)
House rules
> think details(House rules,No godmoding.,Type +rules to read them.)
Type +rules to read them.
```

The portal shows `House rules` as a line with an arrow, and `No godmoding.` under it once opened.
