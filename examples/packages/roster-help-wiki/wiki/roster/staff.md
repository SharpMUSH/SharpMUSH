Wizards manage the roster, and so does anyone else with the `softcode.roster.manage` permission, which the `roster-admin` role allows.

- `+roster/add <name>[=<group>]` puts a character on the roster. One on nobody's account is available, and its password is changed, so only an account it is given to can play it. One already on an account is held, by that account. God, wizards and royalty are refused.
- `+roster/set <name>/<field>=<text>` writes a field: `group`, `summary`, `notes` (shown to staff only) or any other a game wants, such as `faction` or `played_by`. Leave the text out to clear it.
- `+roster/assign <name>=<character or account>` links it to an account: the account a character you name is on, or the account with that name. An account holds at most one roster character unless the game changed that.
- `+roster/return <name>[=<reason>]` takes it off its account and back to available. Its password is changed and its connections closed, and the account's connected characters are told.
- `+roster/close <name>` keeps it listed but not offered, and `+roster/open <name>` offers it again.
- `+roster/remove <name>` takes it off the roster. The character and its account stay as they are.
- `+roster/idle [<days>]` lists held characters nobody has played for that many days, 60 unless the game changed it.
- `+roster/history <name>` shows who held it and who changed it, newest first.

`/idle` and `/history` come in pages too: `+roster/idle/2`, `+roster/history/2 <name>`.

A character linked or unlinked some other way, by `@account/link`, a claim or the web portal, is held or available on the roster at once, and its history says so.
