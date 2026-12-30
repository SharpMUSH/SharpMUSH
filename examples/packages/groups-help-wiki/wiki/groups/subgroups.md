A subgroup is a group inside another, such as a squadron of a navy. It has its own members, ranks, titles, settings and channels.

- `+group/subgroup <group>=<name>` makes one. It needs the `subgroups` permission in the group it goes in. You lead it, when you are a member of that group.

Members of a subgroup must be members of the group above it, so whoever leaves that group leaves its subgroups as well.

## Heads

Members with the `subgroups` permission in a group are the heads of every group below it, however deep. Without being in those groups, a head can do whatever rank 1 can there, and delete them. Their channels, frequencies and boards are open to the head as well, though a head is not put on them.

Rank 1 always has the permission. To choose other heads, with the `manage` permission:

- `+group/grant <group>/<player>=subgroups` makes a member a head, and `+group/grant <group>/members=subgroups` every member.
- `+group/revoke` takes it back.

`+group` marks the groups you head with `head`, and `+group <group>` shows a group's heads.

For staff:

- `+group/set <group>/parent=<group>` puts a group under another, and so under its heads.
- `+group/set <group>/independent=yes` keeps a group where it is, but out of the control of the heads above it. The groups below it answer to its own heads only.

```
> +group/create Fleet=Raya
> +group/set navy/parent=fleet
> +group/grant fleet/Tomas=subgroups
```

Output: Raya, who leads the Fleet, and Tomas can run the Navy and every group in it.
