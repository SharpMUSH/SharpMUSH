`+color` chooses how names and quoted words look on your own screen when somebody poses, speaks or emits. Nobody else sees your colours, and you do not see theirs.

- `+color` shows your colours.
- `+color <person>=<colour>` colours one person's name: `+color Wren=green`.
- `+color/me <colour>` colours your own name.
- `+color/speaker <colour>` colours the name of whoever is speaking.
- `+color/others <colour>` colours the name of everybody else in the room.
- `+color/quotes <colour>` colours words in double quotes.
- `+color/ooc <colour>` colours the `<OOC>` before an out-of-character line.
- `+color/set <what>=<colour>` does the same as those five: `+color/set quotes=cyan`. `<what>` is `me`, `speaker`, `others`, `quotes`, `ooc` or a person's name.
- `+color/list` shows every colour. `+color/list <text>` shows them on your own text.

`none` in place of a colour takes it away: `+color Wren=none`. The game may have colours of its own, which you see until you choose. `default` goes back to them: `+color/me default`. `+color/clear yes` takes away every colour you chose.

A person's own colour comes first. After that come `/me`, `/speaker` and `/others`, in that order.

## Colours

A colour is a name, such as `red`, `green` or `primary`. The shade comes from your theme: `@theme` on telnet, or the portal's theme in the browser. If you change your theme, the colours change with it.

Your colours are kept on your account, so all your characters share them. The general ones are also on the portal's Game preferences page. A character that is on no account keeps its own.

## What is coloured

The names of the people in the room with you and of whoever is speaking: the full name, its first word, and their `@alias`. A name that staff gave colours of its own keeps them. Channels, pages and `@pemit` are left as they are.

If you set your own `@hearformat`, it takes the place of these colours. To keep them, call `namecolors()` in it: `@hearformat me=[timefmt($H:$M)] [namecolors(%<default>,%<speaker>)]`, which also puts the time in front of each line.

**See also:** [[finger|help:finger.finger]]
