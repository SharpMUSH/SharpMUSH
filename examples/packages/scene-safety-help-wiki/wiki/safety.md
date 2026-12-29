`+safety` keeps your **lines** and **veils**, and lets you ask a scene's owner to pause or skip without saying who you are.

- A **line** is something you do not want in a scene at all.
- A **veil** is something that may happen, but off screen: fade to black.

Nobody else sees them. They belong to your account, so every character on it shares them.

- `+safety` shows yours.
- `+safety/line <topic>` adds a line, and `+safety/veil <topic>` a veil. Name several split by `|`: `+safety/line Spiders|Gore`.
- `+safety/remove <topic>` takes one off. `+safety/clear` takes them all off.
- `+safety/topics` suggests topics. Any other words work too.

For example:

`+safety/veil Sexual content`

Output: `[SAFETY] Done: Your veils: Sexual content. Nobody else sees them.`

## In a scene

When a scene's content warnings touch one of your lines or veils, you are told as you join it, and its owner sees how many players have one: never who, and never the words you used.

- `+safety/pause [<note>]` asks your focused scene's owner to pause.
- `+safety/skip [<note>]` asks them to skip what is happening now.

Only the owner is told, and not by whom. In a scene of two, they can tell it was you; `+safety` says so when you send it. A short note is optional: `+safety/skip Can we move past this?`

Output, to the owner: `[SAFETY] Warning: Someone in scene 4 asks to skip what is happening now. They add: Can we move past this? Nobody else was told.`

## Running a scene

- `+safety/scene [<id>]` shows the owner of a scene, for each content warning, how many of the other players have a line or veil touching it. The same count appears on the scene's `+scene` card, for its owner only.

A line or veil touches a warning when either contains the other as whole words: a line of `Spiders` touches the warning `Spiders and snakes`. The warnings are the scene's `warning` detail (`+help scene warning`).

**See also:** [[scene|help:scene.scene]] · [[scene join|help:scene.scene_join]]
