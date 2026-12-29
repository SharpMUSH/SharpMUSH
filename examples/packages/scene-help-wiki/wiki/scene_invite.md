The owner of a scene, or staff, invites players to it:

- `+scene/invite <id>=<player>[,<player>...]` — invite one or more players. Each is told, with the scene's
  title and time, and how to join
- `+scene/uninvite <id>=<player>[,<player>...]` — withdraw invitations
- `+scene <id>` — the scene's card lists who is invited and has not joined yet

Example:

`+scene/invite 12=Alice, Bob`

Output:

`[SCENE] Invited Alice to scene 12.`
`[SCENE] Invited Bob to scene 12.`

A player who can't be invited is named with the reason, and the others are still invited. A player
needs the `scene.join` permission to be invited, and one already in the scene can't be.

An invitation lets a player join an **invite-only** scene (`+scene/policy <id>=invite-only`) and RSVP
to it with `+scene/tag`; nobody else can do either. Joining uses the invitation up: the player is then
in the scene.

A scene that is both invite-only and **private** is hidden from the start: only its owner, its members,
the players invited to it and staff see it in lists, on its card, in its room and in its log. See
[[+help scene privacy|help:scene.scene_privacy]].

**See also:** [[scene policy|help:scene.scene_policy]] · [[scene privacy|help:scene.scene_privacy]]
