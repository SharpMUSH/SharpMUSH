<!-- help-article
{
  "corpus": "help",
  "id": "stat-function",
  "lookup": "stat()",
  "since": "1.1.6",
  "aliases": [],
  "sections": [
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "stat() examples"
    }
  ]
}
-->
# stat()

`stat(<value>, <label>[, <note>[, <tone>[, <options>]]])`

One figure worth showing on its own: *<value>* in bold, *<label>* under it saying what it counts, and *<note>* under that, such as a change since yesterday, in the colour *<tone>* names (any name [TONE()] takes). The web portal draws a tile with the value large. A telnet client gets the lines centred, and a screen reader hears one line: `Players online: 42, up 3`. An unknown tone returns `#-1 UNKNOWN TONE`.

A row of figures is a [FLEX()] of them. *<options>* takes `"width"`, `"theme"`, `"class"` and `"id"`, as the other layout functions do; see [LAYOUT NAMES].

- [stat() examples]: a figure with a note, a row of them, an unknown tone

::: seealso
- [CARD()]
- [GAUGE()]
- [LAYOUT FUNCTIONS]
:::

## Examples

```sharp
> think stat(42,Players online,up 3,success)
                                      42
                                Players online
                                     up 3
> think flex({{"width":40}},stat(42,Online),stat(7,Scenes))
        42                    7
      Online               Scenes
> think stat(42,Players online,up 3,sparkly)
#-1 UNKNOWN TONE
```
