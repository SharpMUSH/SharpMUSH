`+journal` is a character's own journal. Only you and staff read an entry until you share it.

- `+journal` lists your entries, newest first.
- `+journal <number>` reads one.
- `+journal <title>=<text>` writes a new one: `+journal The night market=Wren went down to the docks.`
- `+journal/write <title>` writes one a line at a time. See [[+help info write|help:info.info_write]].

## Changing an entry

- `+journal/edit <number>=<text>` replaces its text.
- `+journal/get <number>` shows the `/edit` command with the text escaped the same way, to copy, change and paste back.
- `+journal/title <number>=<title>` renames it.
- `+journal/delete <number>` deletes it. The other entries keep their numbers.

## Sharing

- `+journal/share <number>=<names>` lets those players read it, and tells them: `+journal/share 3=Bo, Sal` or `+journal/share 3=Bo Sal`. Names with spaces need the commas.
- `+journal/share <number>=all` lets everyone read it.
- `+journal/unshare <number>=<names>` takes them off again, and `+journal/unshare <number>` keeps it to you and staff.

- `+journal <player>` lists what someone has shared with you, and `+journal <player>/<number>` reads one.

The list's Read by column says who reads each entry. Someone you shared an entry with sees only `you` or `everyone` there, never the other names.

A list longer than your screen comes in pages: `+journal/2`, or `+journal/2 Wren` for someone else's.

Output: a table of entries with the day each was written, its title and who reads it, or an entry as a box with its title, its text, and when it was written and edited.

**See also:** [[info|help:info.info]] · [[info write|help:info.info_write]]
