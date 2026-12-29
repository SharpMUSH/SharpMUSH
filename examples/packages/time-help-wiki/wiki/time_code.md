Other code reads the time through functions on the Clock object, with `u()`. The Clock is VISUAL, so any object may call them.

- `` u(<Clock>/FUN`IC`DATE) ``: the IC date now, as `` FORMAT`IC `` writes it. Give a moment in seconds for another time: `` u(<Clock>/FUN`IC`DATE,<seconds>) ``.
- `` u(<Clock>/FUN`IC`SECS,<seconds>) ``: the IC clock's moment, in seconds, before the years are added.
- `` u(<Clock>/FUN`IC`HERE,<room>) ``: the IC date and time in a room, which may have a time of its own ([[+help time room|help:time.time_room]]).
- `` u(<Clock>/FUN`OOC`FOR,<seconds>,<player>) ``: that moment in the player's zone, or the game's when they set none.
- `` u(<Clock>/FUN`OOC`SHOW,<seconds>,<zone>) ``: that moment in a zone, the game's when it is left empty.
- `` u(<Clock>/FUN`ZONE`OF,<player>) ``: the player's zone, or nothing.
- `` u(<Clock>/FUN`ZONE`GAME) ``: the game's zone.
- `` u(<Clock>/FUN`ZONE`FIND,<text>) ``: the zone a player's text names, short names included, or nothing.
- `` u(<Clock>/FUN`DATE`INSTANT,<date>,<hour>,<minute>,<zone>) ``: a date such as `2026-10-20` at that hour and minute in that zone, in seconds.

For example, with the shipped settings:

`` think u(<Clock>/FUN`IC`DATE,1767225600) ``

Output: `Thursday, 1 January 2026, 00:00`

`` timeofday(<room>) `` gives the time of day in a room as `HH:MM`: the room's own, else the game's IC time. With `ic-show` off it is the real time in the game's zone. See `help timeofday()`.

`` WATCH`ICTIME`<name> `` on the event handler runs when a room gets another `` ICTIME ``: `%0` is the room and `%3` the new time.

## Adding to +time

Another package adds lines to the `+time` screen by filling the slot `time/screen` under `contributes:` in its manifest. Each contribution, in the order `@package/slot time/screen` lists, is given the screen so far as `%0`, the player reading as `%1` and the moment as `%2`, and returns the screen with its own lines added. A game does the same without a package with an attribute named `` TRANSFORM`TIME`SCREEN`<name> `` on the Time object, which runs after the packages', in name order:

`` &TRANSFORM`TIME`SCREEN`WEATHER <Time>=%0%r[fields(,Weather,Light rain)] ``
