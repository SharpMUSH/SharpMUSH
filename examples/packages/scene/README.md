![Scene System logo](logo.webp)

# Scene System

Scenes are shared, logged pieces of roleplay. Once a character joins one, ordinary poses, says and `@emit`s
in that room are recorded, and the log is readable afterwards in the game and in the portal. This package
is the scene logger and the `+scene` commands, and the game policy the engine leaves out, such as who may be
associated with a scene.

![A running scene with `+scene 4`](shots/scene.webp)

*A running scene with `+scene 4`.*

![The scene's log with `+scene/log 4`](shots/scene-log.webp)

*The scene's log with `+scene/log 4`.*

![The scenes running now, with `+scene`](shots/scene-list.webp)

*The scenes running now, with `+scene`.*

## Commands

- `+scene` lists the scenes running now; `+scene <id>` shows one, and `+scene/log [<id>]` reads its log.
- `+scene/join <id>` joins a scene and makes it your focus; `+scene/leave` stops posing into it.
- `+scene/create <title>[=<pitch>]` starts one here; `+scene/pause`, `+scene/start` and `+scene/finish` run it.

## Add-ons

- `colors-scene`
- `scene-availability`
- `scene-config`
- `scene-help`
- `scene-here`
- `scene-map`
- `scene-rooms`
- `scene-rooms-config`
