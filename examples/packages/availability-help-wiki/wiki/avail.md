`+avail` keeps the times your character is busy and the times you are free to play, and finds a time a group of players is all free.

- `+avail` shows your entries, numbered, and your week ahead. When your account has other characters, their entries are listed too, numbered with their names, and the week counts them all: busy on one is busy on every one.
- `+avail <name>` shows another character's week: when they are free and when they are busy. Their notes stay theirs.
- `+avail/busy <when>[=<note>]` adds a time you are busy: `+avail/busy weekdays 9:00-17:00=Work`.
- `+avail/free <when>[=<note>]` adds a time you are free to play: `+avail/free sat sun 18:00-23:00`.
- `+avail/remove <n>` takes entry `<n>` away; `+avail/remove Bea/2` takes entry 2 of Bea, another character on your account. `+avail/clear` takes all of this character's.
- `+avail/skip <n>=<date>` leaves one date out of a repeating entry, a week you are away: `+avail/skip 1=2026-10-20`. `+avail/unskip <n>=<date>` puts it back. Both take `Bea/2` too.
- `+avail/find <names>[=<length>]` lists the times you and they are all free: `+avail/find Ann Bob=2h`.

A `<when>` can be a date, a range of dates, or a pattern that repeats, as an office calendar's can: every weekday, every other Tuesday, the last Friday of the month. See [[+help avail/when|help:avail.avail/when]].

Times are kept in your own zone, the one `+timezone` sets, and shown to each reader in theirs. A weekly 19:00 stays 19:00 for you when summer time starts.

**Free and busy.** Until you add a free time, you count as free whenever you are not busy. Once you add one, only the times your free entries cover count, less the times you are busy.

For example, from a player in America/New_York:

`+avail/busy every 2 weeks tue 20:00-22:00=Raid night`

Output: `[AVAIL] Done: Added 3, busy: Every 2 weeks on Tue, 20:00-22:00.`

**Privacy.** Your entries are kept on the Availability Calendar, not on your character, so no one who can examine your character reads them. Others see only when you are free or busy; your notes stay yours.

**On the website.** Where the game installs `availability-app`, your week and your times are under the scene schedule, with a form that adds, removes and skips them. They are the same entries.

**See also:** [[timezone|help:time.timezone]]
