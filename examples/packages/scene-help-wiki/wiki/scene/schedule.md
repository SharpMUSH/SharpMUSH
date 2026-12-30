A scene can be announced before it happens, so people can plan around it.

- `+scene/schedule <when>/<title>=<pitch>` — announce one. `<when>` is a date and time, such as
  `+scene/schedule tomorrow 7pm/Market day=An evening of trading and intrigue`, `next Tuesday 18:30`, `Jan 20 19:00 2027`, `in 7 days at 18:30`, `first Saturday of next month at noon`, an ISO date such as `2026-12-31 20:00`, or an elapsed offset: `+3d`, `+12h` or `+1w`
- `+scene/schedule/private`, `+scene/schedule/invite-only` or `+scene/schedule/private/invite-only` — the same, and the scene is private, invite-only or both from the moment it exists. A private invite-only scene is seen only by its owner, its members and the players invited to it
- `+scene/upcoming` (or `+scenes`, `+events`) — what is scheduled in the next 30 days (or as many
  as `+config scene` sets), by day, and how many have RSVP'd. Paused scenes are listed too, but one
  that has been quiet for longer than that is only counted
- `+scene/upcoming <days>` (or `+scenes <days>`) — look further ahead; `all` for everything
- `+scene/tag <id>` (or `+scene/rsvp <id>`) — RSVP; `+scene/untag <id>` (`+scene/unrsvp`) withdraws it
- `+scene/reschedule <id>=<when>` · `+scene/unschedule <id>` (or `+scene/cancel <id>`)
- `+scene/pause [<id>][=<when>]` — pause a running scene, and optionally give it a new time
- `+scene/start [<id>]` — start a scheduled scene here, or resume a paused one

Rescheduling a running scene pauses it. A scheduled or paused scene records nothing and is not
listed as live until its owner starts it. A finished or cancelled scene can't be rescheduled.

`+scene/cancel` also works on a scene that was started, as long as nobody posed in it. Talk with
`ooc` does not count as a pose.

Times are read in your `+timezone`, or in UTC if you have not set one. A zone name after the time
overrides it: `tomorrow 7pm America/Chicago`; its slash does not end the time. The confirmation shows the
date and time understood, with the zone and its offset from UTC. Everyone sees scheduled times in their
own zone.

A date needs a time: `next Tuesday` and `tomorrow evening` are refused, with a request to say when. A
time alone is today, so one that has passed is refused. Weeks start on Monday: `this Tuesday` is in this
week, `next Tuesday` is the next one after today, and `next week Tuesday` is in next week. `in 7 days`
keeps the time of day across a summer-time change; `+7d` is exactly 168 hours. A time that summer time
skips or repeats is refused: give another, or an ISO time with its offset. Dates such as `03/04`, zone
abbreviations such as `CST`, ranges and repeats are refused rather than guessed. See
`help dateparse policies`.
