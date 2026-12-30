`+config avail` lists the settings and `+config avail/<setting>=<value>` changes one (`config.admin`). Lengths take `2h`, `90m` or seconds.

- `slot`: minutes in one step free time is counted in: 15, 20, 30 or 60. `30` as shipped.
- `find-days`: how many days ahead `+avail/find` looks, 1 to 28. `7`.
- `find-length`: the length `+avail/find` looks for when none is given. Two hours.
- `find-results`: how many times it lists at most. `10`.
- `find-players`: how many players it takes at once, the one asking included. `12`.
- `entries`: how many entries one character may keep. `30`.
- `note-length`: how long a note may be. `60`.

For example, to look two weeks ahead:

`+config avail/find-days=14`

Output: `[CONFIG] Done: avail/find-days is now 14, was 7.`

Entries are kept on the Availability Calendar inside it, `` PLAYER`<key>`<n>`<leaf> ``, one leaf per fact: `KIND`, `REPEAT`, `EVERY`, `DAYS`, `DATE`, `TIME`, `MINUTES`, `UNTIL`, `ZONE`, `SKIP` and `NOTE`. They stay there rather than on the characters for privacy: a character's attributes can be read by whoever may examine it, and a note is its owner's alone.
