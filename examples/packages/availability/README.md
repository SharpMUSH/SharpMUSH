![Availability logo](logo.webp)

# Availability

`+avail` keeps when each character is busy and when they are free to play, as dates, ranges and repeating
patterns like an office calendar's, and finds the times a group of players are all free. Times are kept in
each player's own zone and shown to each reader in theirs; notes stay private.

![A week of busy and free times with `+avail`](shots/availability.webp)

*A week of busy and free times with `+avail`.*

## Commands

- `+avail` shows your entries and your week ahead; `+avail <name>` shows someone else's week.
- `+avail/busy <when>[=<note>]` and `+avail/free <when>[=<note>]` add a time, such as
  `+avail/busy weekdays 9:00-17:00=Work`.
- `+avail/remove <n>`, `+avail/skip <n>=<date>` and `+avail/clear` change them.
- `+avail/find <names>[=<length>]` lists the times you and they are all free.

## Add-ons

- `availability-alts`
- `availability-config`
- `availability-help`
