A group's channel is a chat channel only its members and group staff can see, join and speak on. Members are put on it when they join the group and taken off when they leave. Members with the `moderate` permission can change the channel, except delete it: see `help @channel`.

- `+group/channel <group>=<channel>` makes a channel for the group. A group can have several: use it once for each.
- `+group/nochannel <group>=<channel>` takes a channel away from the group. Everyone is taken off it, and only group staff can join it until somebody changes its locks with `@clock`.

Group staff can do this for every group. So can members with the `manage` permission, if `+config groups/leader-channels` is on. Group staff can also name a channel that exists: it is locked to the group, and whoever is on it without being a member is taken off.

## Let in one player from outside the group

With the `moderate` permission:

- `+group/allow <group>/<player>=<channel>` puts a player on one of the group's channels. They don't join the group, and get nothing else of the group's.
- `+group/disallow <group>/<player>=<channel>` takes them off it.
- `+group/allow <group>` lists who was let in, and to what.

```
> +group/allow navy/John=Bridge
[GROUPS] Done: John may use Bridge now, without being in Navy. +group/disallow navy/John=Bridge takes that away.
```

Output: John is on the channel Bridge and is told so. If John joins the group later, this access ends when they leave it.

## Channels staff make by hand

A channel belongs to a group because its join lock names the group's role, so a channel staff lock to that role with `@clock/join` works the same way. A lock that asks for more than the role, with `!`, `&` or parentheses in it, doesn't count.
