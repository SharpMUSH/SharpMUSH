`+edit <object>/<attribute>` opens an attribute in **Mudlet**'s own editor, a window with line numbers where you change the text and press Save. What you save is stored as you wrote it: nothing in it is run or evaluated.

```
> +edit me/notes
Edit: Wren/NOTES is open in Mudlet's editor. Save there to keep it.
```

Output, after Save: `Wren/NOTES - Set.`

+edit reads and writes as you, so it opens only what you could read with `get()` and saves only what you could set with `&`. A save you may not make is refused with the reason. Saving an empty text leaves the attribute empty. Closing the editor without saving changes nothing.

One attribute is open at a time on a connection. While one is, `+edit` there says which: save it or close it first. Closing Mudlet's editor from its title bar tells the game nothing, so the attribute stays open; `+edit/cancel` lets it go.

```
> +edit/cancel
Edit: Wren/NOTES is no longer open. A save from that editor now changes nothing.
```

It works from a Mudlet connection; Mudlet tells the game it has the editor when it connects.

**See also:** [[gui|help:gmcp-mudlet.gui]]
