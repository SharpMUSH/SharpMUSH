A new group has four ranks: 1 Leader, 2 Second, 3 Officer and 4 Member. `+group/ranks [<group>]` shows a group's ranks and how many members have each.

A rank gives a member no permissions, except rank 1, which has them all. A leader gives permissions to members by name, or with an OOC role: see [[groups/permissions|help:groups.groups/permissions]] and [[groups/roles|help:groups.groups/roles]].

With the `manage` permission:

- `+group/addrank [<group>/]<name>` adds a rank below the others.
- `+group/namerank [<group>/]<rank>=<name>` renames a rank. Only rank 1 and group staff rename rank 1.
- `+group/delrank [<group>/]<rank>` deletes a rank. Its members get the rank new members get. Ranks 1 to 4 can't be deleted.

`+group/set [<group>/]start=<rank>` chooses the rank new members get.

## Example

```
> +group/addrank navy/Cadet
[GROUPS] Done: Navy has rank 5, Cadet. +group/rank navy/<player>=5 gives it to a member.
> +group/set navy/start=cadet
```

Output: whoever joins the Navy from here on is a Cadet.
