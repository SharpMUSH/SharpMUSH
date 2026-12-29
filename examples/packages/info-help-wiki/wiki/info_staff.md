Staff with the `softcode.info.staff` permission look after other characters' files. A game hands it out: `@role/allow wizard=softcode.info.staff` gives it to every wizard, and `@permission/allow <player>=softcode.info.staff` to one player.

- `+pinfo <player>` and `+pinfo <player>/<file>` read anyone's private files.
- `+info <player>/<file>=<text>`, `/write`, `/rename` and `/delete` change anyone's files. The player is told.
- `+info/lock <player>/<file>` locks a file so only staff change it, and `+info/unlock <player>/<file>` frees it. Both take `<file>|<file>`.
- `+info/lset <player>/<file>=<text>` saves a file and locks it in one step.

- `+info/lockall <player>` locks all of a player's files, and `+info/unlockall <player>` frees them.
- `/value <player>/<file>=<number>` sets the number of a file, for a kind of file that has one, such as the rank of a spell. `<file>|<file>` sets several, and nothing after the `=` takes the number away.

A locked file shows `locked` in the list. When the `approval-lock` setting is on, an approved character's `+info` and `+pinfo` files are all left to staff. The player still chooses their order. A kind of file staff or another package added may say otherwise for itself.

The same permission reads every journal entry: `+journal <player>` lists all of a player's entries, shared or not.

A character's files are attributes on the character: `` INFOFILE`<n>`NAME `` and `` INFOFILE`<n>`TEXT `` for `+info`, `` PINFOFILE`<n>` `` for `+pinfo`, and `` JOURNAL`<n>` `` for the journal. The package flags each tree `wizard` and `no_command` the first time it writes it, so a player cannot change them with `&`.
