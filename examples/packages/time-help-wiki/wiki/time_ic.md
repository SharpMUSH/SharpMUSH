The IC date `+time` shows comes from these settings, changed with `+config time/<setting>=<value>`:

- `ic-anchor`: a moment, in seconds since 1970, when the IC clock reads the same as the real one. `1767225600`, 1 January 2026 at midnight UTC, by default.
- `ic-ratio`: how many IC seconds pass each real second. `1` by default; `2` makes an IC day pass in twelve real hours.
- `ic-days`: days added to the IC date. Below 0 goes back.
- `ic-hours`: hours added to the IC time. Below 0 goes back: `-5` has it five hours behind UTC.
- `ic-years`: years added to the year shown.
- `ic-months`: the twelve month names, January's first, split by `|`. Empty uses the real ones.
- `ic-weekdays`: the seven weekday names, Sunday's first, split by `|`. Empty uses the real ones.
- `ic-show`: `no` takes the IC date off `+time`.

How the date is written is `` FORMAT`IC `` on the Clock object. It is evaluated with `%<year>`, `%<month>` (1 to 12), `%<monthname>`, `%<day>`, `%<weekday>` (its name), `%<hour>`, `%<minute>` and `%<second>`.

For example, a game set 300 years on, whose IC days run twice as fast from 1 March 2026. `convtime()` turns the date into seconds:

`think convtime(2026-03-01T00:00:00Z)`

Output: `1772323200`

`+config time/ic-anchor=1772323200`

`+config time/ic-ratio=2`

`+config time/ic-years=300`

The IC calendar is the real one's: twelve months of the real lengths. A calendar of its own, with other month lengths, is a game's own code in `` FORMAT`IC ``.
