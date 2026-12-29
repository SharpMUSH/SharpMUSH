A **scene** is a shared, logged piece of roleplay. Characters in the room can be in one; the log
is readable afterwards, in-game and in the portal. What you may do depends on the scene
permissions you hold; see [[+help scene permissions|help:scene.scene_permissions]].

`+event` is the same command as `+scene`, with the same switches: `+event/join` does what
`+scene/join` does. Both words can be plural, and so can a switch that names a thing, such as
`+scene/invites`. A plural with nothing after it lists what is scheduled.

## Getting in

- `+scene` (or `+scene/list`) — the scenes running now
- `+scene/old` — the finished ones; `+scene/mine` — yours
- `+scene/list <name>` — the unfinished scenes of a character; `+scene/old <name>` — their finished ones
- `+scene/with <name>` — the scenes you and they are both in; `+scene/with <name>=<name>` for two
  other characters
- `+scene <id>` (or `+event <id>`) — what a scene is, where it is, and who is in it. Its
  title, or the start of it, works as well as its number
- `+scene/log [<id>]` — read a scene's log, your focused one or any you can see
- `+scene/go <id>` — go to the room a running scene is in. In `+scene`, click its room
- `+scene/join <id>` — join it and make it your focus
- `+scene/leave` — stop posing into it

A list longer than your screen comes in pages, and the page is a last switch:
`+scene/old/2` is the second page of finished scenes.

Once you have joined, ordinary `pose`, `say` and `@emit` in that room are recorded. You do
not have to use a special command to speak.

Your focused scene is where those go. If it is running in another room, they are refused, so
nothing lands in the wrong place: `+scene/pose <id>=<text>` poses into it from anywhere, and
`+scene/deactivate` stops it. If another scene running in your room had a pose more recently
than yours, your pose still goes to yours, and you are told which one, in case you meant it.

## Running one

- `+scene/create <title>[=<pitch>]` — start one here and focus it
- `+scene/title [<id>=]<text>` — rename it
- `+scene/pitch [<id>=]<text>` — say what it is about, so people can decide to come
- `+scene/set [<id>/]<detail>=<value>` — a detail, such as its verse or a content warning;
  see [[+help scene details|help:scene.scene_details]]
- `+scene/pause` — stop it for now; it leaves the live list for the schedule
- `+scene/start` — resume a paused scene
- `+scene/relocate [<id>]` — move a paused scene to the room you stand in, log, cast and settings
  and all. Walk everyone over as usual, then `+scene/start` resumes it there
- `+scene/finish` — close it. A finished or cancelled scene stays that way
- `+scene/finish <id>` — close a scene by id. Its owner can, and so can anyone holding the
  `scene.close` permission, which this package defines; allow it on a role, such as helper, with
  `@role/allow helper=scene.close`

The scene's members, wherever they are, and the others in its room are told when it starts, pauses,
resumes or ends, with its title and, for a public scene, how to join it. While it runs, they are
also told when a pose in it is edited, or an edit is undone or redone:

`[SCENE] Alice started scene 12: The Docks · +scene/join 12 to join`
`[SCENE] Alice edited their pose 34 in scene 12.`
`[SCENE] Alice undid an edit to their pose 34 in scene 12.`

Staff turn this off with `+config scene/announce=no`.

Wizards, and anyone holding the `scene.manage` permission, can do all of these on any scene.

**Subtopics:** [[details|help:scene.scene_details]] · [[filters|help:scene.scene_filters]] · [[invite|help:scene.scene_invite]] · [[join|help:scene.scene_join]] · [[limit|help:scene.scene_limit]] · [[permissions|help:scene.scene_permissions]] · [[pitch|help:scene.scene_pitch]] · [[policy|help:scene.scene_policy]] · [[pose|help:scene.scene_pose]] · [[privacy|help:scene.scene_privacy]] · [[schedule|help:scene.scene_schedule]] · [[types|help:scene.scene_types]]

**See also:** `+help pot`
