A member invites you, or you apply to a group that takes applications.

- `+group/accept <group>` accepts an invitation, and `+group/decline <group>` turns it down.
- `+group/apply <group>=<message>` applies to join. The members who may invite see your message.
- `+group/withdraw <group>` takes back your application.
- `+group/leave <group>` leaves a group. You leave its subgroups too.
- `+group/title [<group>/]me=<title>` sets your title, in a group that lets members choose their own.

Only members of a group can join its subgroups. Some groups don't let members leave without staff.

## Example

```
> +group/apply navy=I served on the Resolute.
[GROUPS] Done: You applied to join Navy. +group/withdraw navy takes it back.
```

Output: the connected members who may invite are told, and find it in `+group/requests navy`.
