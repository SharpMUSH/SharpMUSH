A permission lets a member do something for the group. Rank 1 always has every permission. No other rank has any: permissions are given to members by name or with an OOC role (see [[groups roles|help:groups.groups_roles]]), whatever their rank, and a member keeps them when their rank changes.

The end of `+group <group>` shows who has each permission. Members with the `moderate` or `manage` permission see it, and so do rank 1, the group's heads and group staff.

- `invite`: invite players and answer applications.
- `members`: remove members and change their rank.
- `title`: change members' titles.
- `moderate`: moderate the group's channels and boards, and let players from outside the group into them.
- `subgroups`: create subgroups and run every group below this one.
- `manage`: change the group's settings, ranks and permissions.

With the `manage` permission, for anyone but yourself and rank 1:

- `+group/grant [<group>/]<player>=<permissions>` gives a member permissions. Separate several with spaces. You can give only permissions you have.
- `+group/revoke [<group>/]<player>=<permissions>` takes them away. Permissions that an OOC role brings go with `+group/unassign`.

For rank 1 and group staff:

- `+group/grant [<group>/]members=<permissions>` gives permissions to every member, and `/revoke` takes them away.
- `+group/addpermission [<group>/]<name>=<what it lets a member do>` makes a permission of the group's own, for the game's locks to ask for: see [[groups locks|help:groups.groups_locks]].
- `+group/delpermission [<group>/]<name>` deletes one.

## Example

```
> +group/grant navy/Wren=invite moderate
[GROUPS] Done: Wren of Navy may now: invite players and answer applications and moderate the group's channels and boards.
```

Output: Wren may invite players to the Navy and moderate its channels, at any rank.
