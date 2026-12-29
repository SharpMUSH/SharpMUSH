The `<when>` after `+avail/busy` and `+avail/free` is words in any order. Capitals and commas do not matter.

**Days of the week** repeat every week:

- `mon`, `tuesday`, `thursdays`, or several: `mon wed fri`
- `weekdays`, `weekends`, or a run of days: `mon-thu`, `fri-sun`

**Dates** happen once, written year first: `2026-10-20`, `today`, `tomorrow`. Two dates with `to` between them are a range: `2026-12-20 to 2026-12-28` is busy for those whole days.

**Repeats**:

- `daily`: every day. `every 3 days`.
- `every 2 weeks tue`, `every other week thu`, `fortnightly fri`. The weeks are counted from the week of the first date, today unless you give one.
- `monthly`: the same day of each month as the first date. `15th`, or `1st 15th`: those days of each month.
- `2nd tue`, `last fri`, `2nd and 4th thu`: those weekdays in those weeks of each month.
- `from <date>`: the first day, when it is not today. `until <date>`: the last.

**Times**: `19:00-22:00`, `7pm-10pm`, `7:30 pm - 10 pm`, `9-5` (read as 9:00 to 17:00). A time that ends before it starts runs past midnight: `23:00-02:00`. With no time, the entry is all day.

A range of dates with a time is that time on each of the days: `2026-10-20 to 2026-10-23 18:00-22:00`.

Some whole entries:

- `+avail/busy weekdays 9:00-17:00=Work`
- `+avail/free sat sun 18:00-23:00`
- `+avail/busy every other week tue 20:00-22:00`
- `+avail/busy last fri 19:00-23:00=Board games`
- `+avail/busy daily 23:00-07:00=Asleep`
- `+avail/busy 2026-12-20 to 2026-12-28=Holiday`
- `+avail/free tomorrow 7pm-11pm`
- `+avail/busy mon from 2026-11-02 until 2026-12-14 18:00-21:00=Evening class`

Not kept: a yearly repeat, or two times of day in one entry. Add another entry for those.

**See also:** [[avail|help:avail.avail]] · [[timezone|help:time.timezone]]
