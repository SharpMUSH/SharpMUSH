Every line in a scene has a **type**: in character (`ic`), out of character (`ooc`), narration,
and whatever else the game adds, such as `radio`. The type decides how the line looks, here and in
the portal, and you can hide the ones you do not want to read.

You choose what to hide in two places, each on its own:

- **reading** a scene: `+scene/log`, `+scene/highlights` and a scene's page in the portal
- **playing** in one: `+scene/recall`, Play, and a scene you joined in the portal

Out-of-character lines start hidden while reading and shown while playing.

- `+scene/hide <type>` — leave that type out in both places; a note under the recall or log
  says how many lines it left out. `+scene/hide` on its own lists the types and what you hide
- `+scene/hide <type>=reading` or `=playing` — only there
- `+scene/show <type>` — put it back in both places; `=reading` or `=playing` for only one

Your choices are kept on your character, and the portal's Display menus read the same ones.

For example:

`+scene/show ooc=reading`

Output: `[SCENE] Done: Out of character lines show while reading.`

## Text size in the portal

The portal's Display menu also has **Scene text size**: how large the poses are written in Play's
story, watching a scene live and reading one, from 80% to 150% of the theme's size. The smaller
and larger A step through the sizes, and the size between them puts it back to 100%. It is kept on
your account, so it follows you to every character and browser, and Game preferences has it too.
It changes only the poses: the terminal and the rest of the page keep their size.

## Changing types

Staff holding the `layout.admin` permission can list, add and change types:

- `+scene/types` — every type, what it looks like, and where you hide it
- `+scene/type <type>` — one type in full
- `+scene/type/add <type>=<name>` — a new type, named for people. The type is 1 to 32 letters,
  digits, `-` and `_`
- `+scene/type/set <type>/<field>=<value>` — one field:
  - `label` — its name
  - `presentation` — how the portal lays it out: `prose` (portrait, name and text), `band` (a
    tinted strip), `message` (a bubble with a header, for radios and texts), `aside` (centred
    and italic, for narration) or `notice` (one dim line)
  - `tone` — a theme colour: `foreground`, `primary`, `secondary`, `tertiary`, `muted`,
    `success`, `warning`, `error` or `info`. Each reader sees it in their own theme
  - `icon` — `radio`, `phone`, `chat`, `dice`, `book`, `scroll`, `megaphone`, `eye`, `mask`,
    `music`, `star` or `bolt`
  - `hidden` — where it starts hidden for anyone who has not chosen: `yes` for both places,
    `reading`, `playing`, or `no`
  - `order` — its place in lists, lowest first
- `+scene/type/remove <type>` — remove it; its lines then read as in character

How a type reads in a terminal is softcode, `` TYPE`<TYPE>`FORMAT `` on the Scene Logger, which
only someone controlling the logger can set. It is given the pose id as `%0`, the reader as
`%1`, the line as `%2` and the scene id as `%3`, and returns the line that reader sees, or
nothing to hide it from them. Use `tone()` for colour, so readers get their own theme's:

`` &TYPE`OOC`FORMAT <logger>=tone(muted,<OOC %3> %2) ``

A `prose` or `aside` type is shown under a line naming who posed, the pose and the scene. A
`band`, `message` or `notice` type has no line: it is one line of its own, so its format
should say the scene, as the shipped `ooc` one does: `<OOC` followed by a middle dot and the
scene id, then `>`. In `+scene/last`, `/recall` and `/log` the heading names the scene, so `%4` is
1 there and the shipped `ooc` format leaves the scene out. A type with no format is shown that way too, with its name.
