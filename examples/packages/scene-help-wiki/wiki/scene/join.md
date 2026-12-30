`+scene/join <id>` puts you in a scene and makes it your **focus** — the scene your poses are
recorded into. `+scene` lists the ids.

- `+scene/tag <id>` — RSVP to a scheduled scene without joining it yet
- `+scene/untag <id>` — withdraw the RSVP
- `+scene/leave` — leave the focused scene. You stay on its cast as inactive while it has poses
  of yours; with none you come off its cast. Deleted poses and out-of-character lines don't count.
  The owner can't leave: it makes them inactive, as `+scene/deactivate` does
- `+scene/deactivate` — stay a member but stop recording; `+scene/activate <id>` resumes
- `+scene/go <id>` — go to the room the scene is running in. Only a running scene: one that is
  scheduled, paused or finished is not happening anywhere. A FIXED character can't go.
  Nobody can go from a room set NO_TEL, except staff and whoever controls that room. An
  invite-only scene takes only its members, the players invited to it, and staff

Joining and going need the `scene.join` permission.

Staff can let posing do it: with `+config scene/join-by-posing=yes`, whoever poses in the room of a
running scene joins it and is told so. `+scene/deactivate` and `+scene/leave` still stop the recording:
whoever leaves stays on the cast as inactive, even with no poses.

**See also:** `+help pot`
