Wizards look after statuses, and so does anyone else with the `softcode.status.moderate` permission, which the `status-moderator` role allows:

- `+status/off <name>` clears someone's status, and tells them.

## Statuses

Staff who can change the game's configuration (the `config.admin` permission) choose the statuses on offer with `+config`:

- `+config status/statuses` lists them, and `+config status/statuses/<name>` shows one.
- `+config status/statuses/<name>/lasts=<time>` sets how long it lasts from when it is set, such as `4h`. `0` lasts until it is changed.
- `+config status/statuses/<name>/logoff=yes` ends it at logoff, and `=no` keeps it.
- `+config status/statuses/<name>/tag=<text>` sets what `+who` shows, such as `LFRP`.
- `+config status/statuses/<name>/means=<text>` sets what `+status` says it means.
- `+config/add status/statuses/<name>=<what it means>` adds one, lasting until it is changed. `+config/remove status/statuses/<name>` takes one away, and from everyone who has it.

`+status` shows each status and how long it lasts. A new length applies to statuses set after the change.

They are kept on the Status Store, inside the Status object in the master room, as `` STATUS`<NAME> `` with `TAG`, `LASTS` (seconds) and `LOGOFF` beneath.

## Settings

`+config status` lists them and `+config status/<setting>=<value>` changes one (`config.admin`):

- `line-length`, `note-length` and `place-length`: the longest line, note and place. 100, 400 and 60.
- `list-footer`: a line shown under `+status/list`, such as where longer requests are posted. Empty by default.
