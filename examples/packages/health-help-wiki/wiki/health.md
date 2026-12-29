`+health` shows staff how the game is doing, counted from poses and scenes rather than from time connected. It needs the `players.view` permission.

- `+health` sums up the last 30 days: how many approved characters posed, how many poses and scenes there were, next to the 30 days before, with new approvals, rooms used and dead, how many players are drifting, and the busiest hour.
- `+health/drifting` lists regulars who have slowed down.
- `+health/cohorts` shows, for each month's new approvals, how many still pose.
- `+health/rooms` lists the busiest rooms and the ones nobody uses.
- `+health/when` maps the hours people pose, by weekday.

Give a number of days after any of them to count over that many instead: `+health/rooms 90`.

A pose is a pose, say, semipose or `@emit` by an approved character, or a pose added to a scene. Nothing anyone wrote is kept: only how many times each character posed each day, the hours of the day they posed in, and in which rooms.

For example:

`+health`

Output: a box titled `Health` with the counts for the last 30 days as figures, each with the change from the 30 days before under it, such as `18`, `Posed`, `down from 21`.

**Subtopics:** [[code|help:health.health_code]] · `+help health cohorts` · [[drifting|help:health.health_drifting]] · [[rooms|help:health.health_rooms]] · [[settings|help:health.health_settings]] · [[when|help:health.health_when]]
