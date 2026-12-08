<!-- help-article
{
  "corpus": "help",
  "id": "playmem-function",
  "lookup": "playmem()",
  "since": "0.9.0",
  "aliases": [
    "playmem"
  ],
  "sections": []
}
-->
# playmem()

`playmem([<player>])`

The TinyMUX form of [playermem()]: *<player>* is optional and defaults to you. It returns how many bytes everything *<player>* owns holds, counted as [objmem()] counts. A player you cannot examine gives `#-1 PERMISSION DENIED`.

This function comes from TinyMUX.

::: seealso
- [PLAYERMEM()]
- [OBJMEM()]
:::
