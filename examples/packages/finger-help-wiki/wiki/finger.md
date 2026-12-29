`+finger` shows a character's in-character profile, and `+oocfinger` the player's out-of-character one.

- `+finger` and `+oocfinger` show your own.
- `+finger <name>` and `+oocfinger <name>` show someone else's. `me`, a `#dbref` and `*name` work too.
- `+finger/fields` lists every field, which command shows it, and whether you have set it.
- The start of a switch is enough while only one begins that way: `+finger/f` is `+finger/fields`.

A field nobody has filled in is left out, except on your own, where it shows as `-`.

## Filling it in

- `+finger/set <field>=<text>` sets a field: `+finger/set age=32`. A field is named by its key or its label: `+finger/set full name=Wren Ash`.
- `+finger/set <field>=` with nothing after the `=` clears it.

What you type is evaluated as you, as `say` is, less the spaces around the =. Alias is your `@alias`, and setting it here sets that; if the game refuses it, you are told why. Some fields, such as Last on, are worked out by the game, and some a game keeps for staff to set.

## Hiding a field

- `+finger/hide <field>` keeps a field you set to you and staff. On your own profile it is marked `(hidden)`.
- `+finger/unhide <field>` shows it to everyone again.

A field you hide stays hidden when you change it. It is the attribute's `visual` flag, so `` @set me/PROFILE`AGE=!visual `` hides it too.

[[+help finger notify|help:finger.finger_notify]] is about being told who reads yours.

**Subtopics:** [[notify|help:finger.finger_notify]]
