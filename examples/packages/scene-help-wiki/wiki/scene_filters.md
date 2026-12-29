A package can change what `+scene` shows without editing the scene package. It fills one of
scene's **slots** under `contributes:` in its manifest, with an attribute on one of its objects.
Where `+scene` draws that slot, each contribution in turn gets what would be shown as `%0` and
returns what is shown instead; the next one gets that.

- `scene/card` — the body of `+scene <id>`'s card. `%1` is the scene
- `scene/list-title` — a scene's title in `+scene`, `+scene/old` and `+scene/mine`. `%1` is the scene
- `scene/log-head` — the lines over `+scene/log`. `%1` is the scene
- `scene/pose-rule` — the right side of the line under a pose, plain text. `%1` is the scene, `%2` the pose
- `scene/detail-show` — a scene's value for a detail, wherever it is shown. `%1` the scene, `%2` the detail
- `scene/join` — what a player is told when they join. `%1` is the scene, `%2` the player
- `scene/summary` — the line the room is told for `+summary`. `%1` is the player, `%2` the summary
- `scene/help` — the command list `+scene/help` shows

A contribution runs as the object it is on, with `%#` the player reading. `@package/slot
scene/card` lists a slot's contributions in the order they run.

A game does the same without a package: an attribute named `` TRANSFORM`<point>`<name> `` on the
Scene Logger, such as `` TRANSFORM`DETAIL`SHOW`CAPS ``, runs after the packages', in name order:

`` &TRANSFORM`DETAIL`SHOW`CAPS <logger>=if(strmatch(%2,verse),ucstr(%0),%0) ``

**See also:** [[scene details|help:scene.scene_details]] · [[scene types|help:scene.scene_types]]
