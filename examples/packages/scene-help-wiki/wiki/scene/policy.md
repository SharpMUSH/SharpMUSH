Who may join a scene is its **joining policy**, which its owner sets:

- `+scene/policy [<id>=]open` — anyone holding `scene.join` may join. This is the default
- `+scene/policy [<id>=]invite-only` — only the players invited to it may join; see [[+help scene/invite|help:scene.scene/invite]]
- `+scene/policy [<id>=]limited` — anyone may join until the scene is full. Set a limit first

`+scene/limit [<id>=]<number>` sets how many players the scene holds, up to 10000, under any policy.
`0` removes the limit, but not while the policy is limited. A limit below the number of players already
in the scene is refused.

The owner, GMs and players in the scene take a seat each; observers and invited players who have not
joined do not. Joining uses an invitation, and only when a seat is free. A player who leaves and comes
back keeps their role and seat.

A scene's card shows its policy and its limit. In a list, a scene that has not ended shows
`[invite]` or its limit, such as `[cap 5]`, beside its title. A scene anyone may join shows neither.
