The fields are a `+config` table, `finger/fields`. Each has a key, a label and two fields:

- `view`: `IC` for `+finger` or `OOC` for `+oocfinger`.
- `order`: sorts the fields of a view, lowest first. The shipped fields count in tens, so a new one fits between two.

The key names the player's attribute, `` PROFILE`<KEY> ``, and is what `+finger/set` takes, with the label.

- `+config finger/fields` lists them, and `+config finger/fields/<key>` shows one.
- `+config/add finger/fields/height=Height` adds a Height field, to `+finger` by default.
- `+config finger/fields/height/order=35` puts it after Age.
- `+config finger/fields/height/view=OOC` moves it to `+oocfinger`.
- `+config/remove finger/fields/species` takes Species away. Players' values stay on them.

The fields are kept on the Finger object in the master room, as `` FIELD`<KEY> `` with `` `VIEW `` and `` `ORDER `` under it.

## Worked-out fields

A field with a `` SHOW`<KEY> `` attribute beside it is worked out instead of set. It is evaluated with `%<target>` the player and `%<viewer>` the reader, and an empty result hides it from everyone but the player and staff. For example, the month the character was made:

`` +config/add finger/fields/since=Playing since ``

`` +config finger/fields/since/view=OOC ``

`` &SHOW`SINCE <Finger>=timefmt($B $Y,csecs(%<target>)) ``

## Settings

`+config finger` lists them, and `+config finger/<setting>=<value>` changes one.

- `sections`: field keys shown under the rest, each below a line with its label, for text longer than a line. `QUOTE RPPREFS` by default.
- `locked`: field keys only staff set. None by default; `+config/add finger/locked=occupation` adds one.
- `columns`: how many columns the other fields are dealt into, 1 to 4. 2 by default.
- `length`: the longest value, in characters. 1000 by default.
- `notify`: whether players may be told who reads their profile. Off by default. `+config finger/notify=yes` allows it, and each player then turns it on with `+finger/notify on`.
- `fields`: the fields, a table, above.
