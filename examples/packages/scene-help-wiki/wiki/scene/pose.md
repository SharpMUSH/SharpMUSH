With a scene focused, ordinary `pose`, `say`, `semipose` and `@emit` in its room are captured
as you write them — nothing extra to type.

The explicit forms name the scene instead of inferring it from the room, which is what the
portal's compose box sends. The room sees them as it sees a captured pose:

- `+scene/pose <id>=<text>` · `+scene/say <id>=<text>` · `+scene/semipose <id>=<text>`
- `+scene/emit <id>=<text>` · `+scene/ooc <id>=<text>` (out of character)
- `+scene/narrate <id>=<text>` — the world speaking rather than a character: weather, a crowd, a
  storyteller's line
- `+scene/as <name>` — pose under a different name from here on; `+scene/as` on its own goes back
  to your own name

## Fixing a pose

These work on your own poses. A wizard, or anyone holding the `scene.manage` permission, can use them
on anyone's:

- `+scene/edit <pose>=<old>^^^<new>` — fix a typo, for example `+scene/edit 12=teh^^^the`
- `+scene/rewrite <pose>=<text>` — replace the whole text (the portal's Edit)
- `+scene/undo <pose>` · `+scene/redo <pose>` — step back and forward through its edits
- `+scene/delete <pose>` — take it out of the log

The scene's owner can also put a pose somewhere else in the log with `+scene/move <pose>=<after>`.

`+scene/mark <pose>=<word>` marks one pose, such as a `flashback` or a `dream`, and
`+scene/unmark <pose>=<word>` takes the mark off. Marks show on the pose's line in recall, and the
portal's scene page can show only the poses with one. The pose's author or the scene's owner can mark it.

## Reading the log

- `+scene/recall <n>` — the last `<n>` poses of your focused scene; bare `+scene/recall`
  gives you two rounds of the room (twice the size of the cast)
- `+scene/recall <id>=<n>` — the same for any scene you can see
- `+scene/log [<id>]` — the whole log
- `+scene/last` — everyone's last pose in your scene, or in the one running in the room, oldest first.
  `+scene/last <name>` shows only that character's

The list starts with the scene and its title. Over each pose is a line naming who posed it, the name they posed under if they chose another, and its number,
which is the `<pose>` the commands above take, with the pose's marks and its time on the right. Each line is drawn as its type draws it, so an out-of-character line starts with
`<OOC>`. Out-of-character lines are left out of the log until you show them, and kept in the recall.
`+scene/hide <type>` and `+scene/show <type>` change that; see [[+help scene/types|help:scene.scene/types]].

The names of the scene's members are underlined in its poses, every time one is written: a name, an
alias, or the first word of a name with a space in it. Staff choose bold or no marks with
`+config scene/name-marks=bold` or `+config scene/name-marks=off`.
