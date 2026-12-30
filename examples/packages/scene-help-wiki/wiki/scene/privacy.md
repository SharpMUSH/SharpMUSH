Scenes are **public** by default: they appear in `+scene` and their log is readable.

A **private** scene runs like any other: it shows in its room, anyone there may join it, and its owner
and cast pose in it. Once it is finished or cancelled it and its log are hidden from everyone but those
who took part, who still find it in `+scene/mine` and their own lists.

A private scene that is also **invite-only** is hidden from the start, and stays hidden: only its owner,
its members, the players invited to it and staff see it, wherever scenes are listed or shown. See
[[+help scene/invite|help:scene.scene/invite]].

- `+scene/private [<id>]` — make the focused scene, or the one named, private
- `+scene/public [<id>]` — put it back

`+scene <id>` says which it is on its Privacy line.

Staff can turn private scenes off with `+config scene/private-scenes=no`. A scene that is private already
stays so until its owner makes it public.

Only the scene's owner (or staff) can change this. Privacy is about who may *read*; who may
*pose* is decided by who has joined.
