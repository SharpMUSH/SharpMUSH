![Name colours logo](logo.webp)

# Name colours

`+color` lets each player choose how names and quoted words look on their own screen in poses, says and emits.
Colours are names such as `green`, drawn in the shades of the reader's own theme. Nobody else sees them.

![Four people's names and the quoted words in the colours one player chose](shots/names.webp)

## Commands

- `+color` shows your colours; `+color/list` shows every colour there is.
- `+color <person>=<colour>` colours one person's name.
- `+color/me <colour>`, `/speaker <colour>`, `/others <colour>`, `/quotes <colour>` and `/ooc <colour>` colour your own
  name, whoever is speaking, everybody else in the room, words in double quotes, and the `<OOC>` before an
  out-of-character line. The portal's Game preferences page has these too.
  `+color/set quotes=<colour>` does the same as `+color/quotes <colour>`, and likewise for the others.
- `+color/aliases <name>|<name>` lists other names people call your character, which are coloured with it.
- `none` in place of a colour takes it away, and `default` goes back to the game's; `+color/clear yes` takes away
  every colour you chose.

![Every colour on a line of your own, with `+color/list <text>`](shots/colours.webp)

A person's own colour comes first, then `/me`, `/speaker` and `/others`.

## Staff: the game's own colours

A player who has chosen no colour sees the game's. Staff set those with `+config colors/me=red`, and `speaker`, `others`,
`quotes` and `ooc` the same way. They start at `none`.

Out-of-character lines have two more settings. `+config colors/ooc-number=green` gives the scene's number in `<OOC · 12>` a
colour of its own, for everybody who sees OOC in a colour, and `+config colors/ooc-names=no` leaves the names and quoted words after it plain.

The marks may be the game's own, as in `-<OOC: 12>-`, set with `+config scene/ooc-mark` and `+config scene/ooc-scene-mark`.

## How it works

The package sets `@hearformat` on the Ancestor Player. A player who sets an `@hearformat` of their own sees that
instead. To keep the colours, it calls `namecolors(%<default>,%<speaker>)`, a global function the package adds: the
line as whoever calls it sees it.

To colour the names in a room's contents list, call `namecolors()` in the room's `@conformat`, with the list as its
argument. Each player who looks sees their own colours.

## What it stores

On the player's account, or on the character when it is on no account: ``PREF`COLORS`NAMES`<GROUP>`` for `ME`,
`SPEAKER`, `OTHERS`, `QUOTES` and `OOC`, and ``COLORS`PERSON`<key>`` for one person, where the key is their objid written
`12_1790888816538`. Each holds a colour's name. A character's other names are in ``COLORS`NAMES`` on the character,
separated by `|`.

## Add-ons

- `colors-help`
- `colors-config`
