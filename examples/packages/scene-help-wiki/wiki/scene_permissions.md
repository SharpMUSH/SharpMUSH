Four permissions decide what a character may do with scenes. A game changes who holds them with
`@role/allow` and `@role/deny`, like any other permission.

- `scene.view` — read scenes you are not in: `+scene`, `+scene/old`, `+scene/upcoming`, a scene's
  card and its log, here and in the portal. A scene you are in stays readable to you without it
- `scene.join` — `+scene/join`, `+scene/tag`, `+scene/activate`, `+scene/mark` and `+scene/unmark`
- `scene.pose` — have your poses recorded, pose from the portal, `+scene/as`, and fix your own
  poses with `+scene/edit`, `/rewrite`, `/undo`, `/redo` and `/delete`
- `scene.create` — `+scene/create` and `+scene/schedule`, and running a scene you own: `/start`,
  `/pause`, `/finish`, `/title`, `/pitch`, `/set`, `/policy`, `/limit`, `/invite`, `/public`,
  `/private`, `/move`, `/relocate`, `/reschedule` and `/cancel`

A new game gives `scene.view` to everyone, and the other three to the `approved` role, royalty
and wizards. `scene.close` and `scene.manage` are for staff; see [[+help scene|help:scene.scene]].

Examples:

`@role/allow player=scene.join` — every character may join scenes, approved or not.

`@role/deny guest=scene.view` — guests cannot read scene logs.

`think permission(me,scene.pose)` — whether you may pose into scenes.

Output:
`1`

**See also:** [[scene join|help:scene.scene_join]] · [[scene pose|help:scene.scene_pose]]
