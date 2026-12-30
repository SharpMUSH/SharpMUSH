What you may do for a group depends on the permissions its leader gave you. If you have the `moderate` or `manage` permission, the end of `+group <group>` shows who has which.

With the `invite` permission:

- `+group/invite [<group>/]<player>` invites a player, and `+group/rescind [<group>/]<player>` takes the invitation back.
- `+group/requests [<group>]` lists the applications and invitations waiting.
- `+group/admit [<group>/]<player>` lets an applicant in, and `+group/refuse [<group>/]<player>[=<reason>]` turns them down.

With the `members` permission:

- `+group/rank [<group>/]<player>=<rank>` gives a member another rank, by its number or name.
- `+group/remove [<group>/]<player>[=<reason>]` takes a member out.

With the `title` permission:

- `+group/title [<group>/]<player>=<title>` sets a member's title. Leave the title out to clear it.

Rank 1 is the leader. Only group staff can use these commands on a member of rank 1, and only rank 1 and group staff can give rank 1. Anyone may lower their own rank. The only member of rank 1 must give it to another before leaving or taking a lower rank.
