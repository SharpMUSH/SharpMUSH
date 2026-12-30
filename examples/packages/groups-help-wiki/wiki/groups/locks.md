Every group is a role, `group-<group>`, and its permissions are permissions of the game, `group.<group>.<permission>`. Any lock or code can ask about them. A member's rank is on the member, as a number.

- `role^group-navy` passes the members of the group Navy.
- ``GROUPS`MEMBER`NAVY`RANK:1`` passes the members at rank 1.
- `perm^group.navy.moderate` passes the members with the `moderate` permission.
- `perm^group.navy.vault` passes the members with a permission the group made for itself, `vault`.

The rank lock works only on what staff own.

```
> +group/addpermission navy/vault=open the vault
> @lock vault door=perm^group.navy.vault
```

Output: the exit lets through every member `vault` is granted to. Rank 1 always has it, and so does every wizard.

`navy` is the group's key: its first name, in lower case, with only its letters a to z and digits. It stays the same when the group is renamed, and the last line of `+group/settings` gives it.

Staff may also give someone the group's role with `@role/assign <player>=group-navy`, in the web portal, or with a rule of the game. They join at the starting rank, exactly as with `+group/add`.
