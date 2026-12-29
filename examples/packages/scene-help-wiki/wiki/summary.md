`+summary <text>` sums up your last pose in a line, for the people in the room with you. Use it after a
long pose, so they can see quickly whether there is something to respond to.

In a scene, `+pot` also shows it beside your name until your next pose, or until the scene is finished.
A new summary replaces the one before. Before your first pose in a scene, only the room is told.

It is never in the scene's log. What you type is evaluated as you, as `say` is. A
summary can be up to 200 characters, or as many as staff set with `+config scene/summary-length`.

Example:

```
> +summary Bars the door and will not let anyone leave.
[SUMMARY] Mira: Bars the door and will not let anyone leave.
```

Output: the one line, told to everyone in the room, you included.

**See also:** `+help pot` · [[scene pose|help:scene.scene_pose]]
