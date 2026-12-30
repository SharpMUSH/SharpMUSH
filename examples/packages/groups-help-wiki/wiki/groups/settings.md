`+group/settings [<group>]` shows a group's settings, and `+group/set [<group>/]<setting>=<value>` changes one.

With the `manage` permission:

- `name`: the group's name, 2 to 64 letters, digits, spaces and any of `' - , . &`.
- `description`: what the group is. `%r` starts a new line. It is kept on a wiki page named after the group, which is made the first time, and `+group <group>` shows what the page says. Making the page needs `wiki.create`; for anyone without it the description is kept on the group instead. Staff choose where descriptions are kept with `+config groups/descriptions`.
- `logo`: the address of a picture, shown at the top right of `+group <group>`, beside the description. It is an `https:` address, or a path on the game's own site such as `/assets/navy.png`. The web portal shows it, and so do terminals and MXP clients that draw pictures. Everyone else sees the screen without it. It shows only from sites the game allows. Write `\%` for each `%` in the address.
- `wiki`: the title of a wiki page about the group, or `<page>#<heading>` for one section of it. `+group <group>` shows what it says as the description, with a link to it. Only those who can read the page on the wiki see it here.
- `open`: `yes` lets players apply to join.
- `titles`: `yes` lets members set their own title.
- `start`: the rank new members get, by its number or name. It can't be rank 1.

For staff:

- `abbreviation`: up to 6 letters that stand for the group's name in commands and lists. Their colours and capitals are kept, as in `[ansi(green,ASCAP)]`.
- `category`: the heading the group is listed under in `+group`. Its subgroups are listed with it. If `+config groups/categories` names the categories, it must be one of them.
- `hidden`: `yes` shows the group and its subgroups only to their members, the players they invite, and staff.
- `private`: `yes` shows who is in the group only to its members and staff.
- `leave`: `no` keeps members from leaving without staff.
- `parent`: the group this one is a subgroup of, or `none`. Its members become members of that group too, and that group's heads run it: see [[groups/subgroups|help:groups.groups/subgroups]].
- `independent`: `yes` keeps the heads of the groups above out of it.

A group is also a role: `group-` and a short form of its name. `@role` lists every role in the game, so players can still find the name of a hidden group there. They can't find out who is in it, because a character's roles are shown only to themselves, whoever controls them, and staff.
