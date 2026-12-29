`+time` shows the game's time, your own and the IC date, and converts a time from one zone to another.

- `+time` shows the game's time, yours, and the IC date.
- `+time <name>` shows another player's time, and how far ahead of you or behind it is.
- `+time <time>` reads a time in your zone and shows it in the game's: `+time 8pm`, `+time 20:30`, `+time 8:30 am`.
- `+time <time> <zone>` reads it in another zone: `+time 8pm pacific`.
- `+time <date> <time> [<zone>]` reads it on another day, the date written year first: `+time 2026-10-20 8pm`.

A converted time also shows how long until it, or how long ago it was, and a Discord timestamp such as `<t:1792540800:F>`, unless the game turns that line off. Paste that into Discord and each reader sees the time in their own zone.

For example, from a player whose zone is America/New_York:

`+time 2026-07-15 8:30 pm pacific`

Output: a box titled `20:30 on Wed 15 Jul` with the time in America/Los_Angeles, the game time, your time, how far off it is, and the line for Discord.

Until you set your zone with `+timezone`, a time you type is read in the game's. See [[+help timezone|help:time.timezone]].

A room can have an IC time of its own. See [[+help time room|help:time.time_room]].

**Subtopics:** [[code|help:time.time_code]] · [[room|help:time.time_room]]

**See also:** [[timezone|help:time.timezone]]
