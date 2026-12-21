<!-- help-article
{
  "corpus": "help",
  "id": "puebloform",
  "lookup": "PUEBLOFORM",
  "since": "unreleased",
  "aliases": [],
  "sections": []
}
-->
# PUEBLOFORM

`PUEBLOFORM ?id=<id>&f1=<answer>[&f2=<answer>...]`

A Pueblo client sends this line when a player presses a [FORM()]'s button, and the web portal sends the same. The answers are URL-encoded, one per field, `f1` for the first. The game checks them as [@FILLFORM] does, then sends the form.

```sharp
> PUEBLOFORM ?id=e13fff11&f1=Wren&f2=Guild
```

::: seealso
- [FORM()]
- [@FILLFORM]
- [PUEBLOCLIENT]
:::
