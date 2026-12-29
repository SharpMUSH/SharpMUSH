An **OOC role** says what a member does for the group out of character, such as Moderator, and gives them the permissions for it. It has nothing to do with their rank: a new recruit can be the group's Organizer. A member can have several.

A new group has three:

- Organizer: `invite`, `members`, `title`, `moderate`, `subgroups` and `manage`.
- Moderator: `moderate` and `title`.
- Recruiter: `invite`.

`+group/roles [<group>]` shows a group's OOC roles, their permissions and who has them. The end of `+group <group>` shows who has one.

With the `manage` permission:

- `+group/assign [<group>/]<player>=<OOC role>` gives a member an OOC role. You must have every permission it brings.
- `+group/unassign [<group>/]<player>=<OOC role>` takes it away, and its permissions with it.

Only rank 1 and group staff can use these on themselves or on a member at rank 1.

For rank 1 and group staff:

- `+group/addrole [<group>/]<name>=<permissions>` makes an OOC role, or changes the permissions of one, for everyone who has it. Leave the permissions out for a role that is only a name.
- `+group/delrole [<group>/]<name>` deletes one. Those who had it lose its permissions.

## Example

```
> +group/assign navy/Wren=moderator
[GROUPS] Done: Wren is now Moderator of Navy.
> +group/addrole navy/Quartermaster=vault
```

Output: Wren may moderate the Navy's channels and change titles, and the Navy has the OOC role Quartermaster, which brings its own permission `vault`.
