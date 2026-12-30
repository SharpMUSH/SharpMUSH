To ask whether someone is in a group or has a permission, use the roles and permissions in [[groups/locks|help:groups.groups/locks]]: ``hasrole(<player>,group-navy)`` and ``permission(<player>,group.navy.moderate)``.

The Groups object answers the rest. `<group>` is a name, key or abbreviation:

- ``u(Groups/FUN`API`GROUPS)`` lists every group's key, and ``u(Groups/FUN`API`GROUPS,<player>)`` those of a player's groups.
- ``u(Groups/FUN`API`KEY,<group>)`` is a group's key, and ``FUN`API`NAME`` its name.
- ``u(Groups/FUN`API`MEMBERS,<group>)`` lists its members, highest rank first.
- ``u(Groups/FUN`API`RANK,<player>,<group>)`` is a member's rank as `<number> <name>`, and ``FUN`API`TITLE`` their title. ``FUN`API`ROLES`` lists their OOC roles, with `|` between them.
- ``u(Groups/FUN`API`LOCK,<group>,members)`` is a lock key members and group staff pass. With `moderators`, those with the `moderate` permission pass. With a place's present lock as a third argument, the players `+group/allow` let in there pass as well.

A package can add a +group switch, a line on a group's screen, a kind of place `+group/allow` works for, and code that runs when someone joins or leaves or a group is deleted. `@package/slots groups` lists the places for them.
