<!-- help-article
{
  "corpus": "help",
  "id": "ooc-command",
  "lookup": "ooc",
  "since": "0.9.0",
  "aliases": ["ooc/noeval"],
  "listedIn": ["Commands"],
  "sections": [
    {
      "id": "format",
      "heading": "A line of your game's own",
      "lookup": "ooc format"
    }
  ]
}
-->
# ooc

`ooc[/noeval] <message>`<br>
`ooc[/noeval] :<action>`<br>
`ooc[/noeval] ;<action>`

Speaks out of character to the room you are in. The room hears `<OOC> Name: message`. A message that starts with `:` poses instead (`<OOC> Name waves`), and one that starts with `;` semiposes, with no space after the name. The `/noeval` switch stops the message from being evaluated.

It is spoken the way [say] and [pose] are: the room's Speech lock applies, your [@speechmod] changes the words once (with `"`, `:` or `;` as `%1`), the name is the one you speak under, and a gagged player cannot use it.

When you are focused on the active scene of the room you are standing in, the line is also written into that scene as a pose of type `ooc`, and live scene views show it. The room then hears the scene's number in the mark: `<OOC` followed by a middle dot and the number, then `>`. The pose is the line the room heard without the `<OOC>` mark, under your own name rather than your scene persona. You must also hold the `scene.pose` permission when you speak; the scene package's ``FUN`MAY`` decides. Anywhere else nothing is written into a scene.

Staff can change how the line looks: see [ooc format].

```sharp
> ooc :has to leave in five minutes.
```

Output: the room sees `<OOC> Alice has to leave in five minutes.`

- [ooc format]: how staff change the line

::: seealso
- [scene system]
- [say]
- [pose]
:::

## A line of your game's own

One attribute writes the line: ``OOC`LINE`` on the Scene Logger, the object of the `scene` package. Without it, the line is the one `help ooc` shows. It is used for `ooc`, for an out-of-character line sent from a scene's page on the portal, and for the line in `+scene/recall` and `+scene/log`. Setting it takes control of the Scene Logger.

It is given these arguments and returns the whole line:

- `%<mark>` - 1 when the line needs its mark. 0 for the text the scene keeps, which has none.
- `%<scene>` - the scene's number. Empty outside a scene, and in a list whose heading names the scene.
- `%<tone>` - the colour the reader has for the mark, for [tone()]. Empty when they have none. With the `colors` package it is what they chose with `+color/ooc`, or the game's `+config colors/ooc`.
- `%<name>` - who speaks.
- `%<words>` - what they said, without the `:` or `;` in front.
- `%<how>` - `say`, `pose` or `semipose`. `recorded` for a line that a scene kept: `%<words>` is then the whole line and `%<name>` is empty.

Readers with the same `%<tone>` are all sent the same result, so the attribute should not ask who is reading. If it returns nothing or an error, the line is written as it is without the attribute.

```sharp
> &OOC`LINE #15=[if(%<mark>,\[OOC\]%b)][switch(%<how>,say,%<name> says\, "%<words>",pose,%<name> %<words>,%<name>%<words>)]
> ooc Back in five.
```

Output: the room sees `[OOC] Alice says, "Back in five."`

Here #15 is the Scene Logger. ``&OOC`LINE #15`` with nothing after it goes back to the line the game comes with.

::: seealso
- [ooc]
- [tone()]
- [uargs()]
:::
