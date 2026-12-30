Staff with the `softcode.groups.admin` permission, which the `groups-admin` role allows, run every group: they may do everything a rank 1 member may, in every group, without being in it. Wizards are always group staff, and have every permission of every group, so a lock that asks for one lets them through too. Being a wizard makes nobody a member.

- `+group/create <name>[=<leader>]` makes a group. Name a leader, or give it one later.
- `+group/add [<group>/]<player>[=<rank>]` puts a player in a group without an invitation, and in every group above it.
- `+group/delete <group>` says what goes, and `+group/delete <group>=confirm` deletes it. Delete its subgroups first. Its channels stay, for group staff only.

Guests and #1 can't be in a group.

## Example

```
> +group/create Navy=Raya
[GROUPS] Done: Navy is a group now, led by Raya. +group navy shows it.
> +group/set navy/category=Military
> +group/channel navy=Bridge
```

Output: Raya leads the Navy, which is listed as Military and has the channel Bridge.
