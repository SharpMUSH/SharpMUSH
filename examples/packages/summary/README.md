![Pose summaries logo](logo.webp)

# summary

`+summary <text>`: a line that sums up your last pose, told to the people in the room with you.

```
> +summary Bars the door and will not let anyone leave.
[SUMMARY] Mira: Bars the door and will not let anyone leave.
```

- **Local.** Everyone in the player's location hears it, the player included. Nobody elsewhere does.
- **Not recorded.** A scene running in the room does not log it, and it never reaches `+scene/recall` or
  the scene archive. The scene package records what its hooks on `POSE`, `SAY`, `SEMIPOSE` and `@EMIT` see,
  and its own `+scene/<mode>` verbs; `+summary` uses none of them and tells the room with `@remit`, which is
  not hooked.
- **Kept only in a scene.** This package stores no summary. With the Scene System installed, the
  [`summary-scene`](../summary-scene/) bridge keeps each one with the pose it sums up, and `+pot` and `+scene/last`
  show it.
- **Evaluated as the player.** `+summary` is added with `@command/add` and hooked to `` CMD`SUMMARY ``, so the
  text is evaluated as the player who typed it, as `say` is, before the code reads it.

A summary is refused when it is empty, longer than the limit, or when the player is gagged or fails the
room's Speech lock.

## Settings

One setting, kept on the Summary object. The `summary-config` bridge registers it with [`+config`](../plus-config/) (`+config summary`):

| Setting | Type | Default | What it changes |
|---|---|---|---|
| `max-length` | integer, 20 to 2000 | 200 | The longest summary, in characters. A longer one is refused, not cut. |

## Slots

- `summary/line` changes what the room is told. Each contribution gets the line so far as `%0`, the player as `%1`
  and the summary as `%2`, and returns the line. A game does the same without a package with an attribute named
  `` TRANSFORM`SUMMARY`LINE`<name> `` on the Summary object.
- `summary/given` runs after the room is told. Each contribution is triggered with the arguments `player` and `text`.

## Objects

- **Summary**, in the master room, `WIZARD`: the command, the setting and the line.
- **Summary Help**, inside it: the `+help summary` topics. The `summary-help` bridge registers them with the `+help` librarian.

Requires nothing else.
