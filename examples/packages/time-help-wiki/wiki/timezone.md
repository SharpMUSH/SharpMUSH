`+timezone` sets your time zone, the one `+time` shows your time in and reads a time you type in.

- `+timezone` shows yours.
- `+timezone <zone>` sets it: `+timezone America/New_York`.
- `+timezone/clear` clears it. Times are then shown and read in the game's.
- `+timezone/account <zone>` sets one zone for every character on your account, and `+timezone/character <zone>` one for this character alone, which comes first. These work when the game keeps zones on both, as it does unless staff change `+config time/zone-store`; `+timezone <zone>` then changes the one in use, and `+timezone/clear` clears it, so a character's own gives way to the account's.
- `+timezone/hide` keeps your zone to you and staff: `+time <name>` tells anyone else you keep it to yourself, and other packages read nothing. `+timezone/unhide` shows it again.
- `+timezone/detect` sets the zone your client reported. When it reported none, a game may look up where you connect from instead.
- `+timezone/match <time>` lists the zones where it is that time now, each a link that sets it: `+timezone/match 8:15pm`.

A zone is named the way the tz database names it: a region and a city, such as `America/Chicago`, `Europe/Berlin` or `Australia/Perth`, or `UTC`. Capitals are put in for you, so `america/new_york` works. Short names work too:

- `eastern`, `est`, `edt`: America/New_York
- `central`, `cst`, `cdt`: America/Chicago
- `mountain`, `mst`, `mdt`: America/Denver
- `arizona`: America/Phoenix
- `pacific`, `pst`, `pdt`: America/Los_Angeles
- `alaska`: America/Anchorage
- `hawaii`: Pacific/Honolulu
- `uk`, `gmt`, `bst`: Europe/London
- `cet`, `cest`: Europe/Paris
- `eet`: Europe/Athens
- `jst`: Asia/Tokyo
- `aest`, `aedt`: Australia/Sydney
- `nzst`, `nzdt`: Pacific/Auckland

`est` is New York's time, which moves to summer time and back, not a clock fixed five hours behind UTC. A game may keep more short names: see `+help time settings`.

For example:

`+timezone pacific`

Output: `[TIME] Done: Your time zone is America/Los_Angeles (UTC-07:00). It is <the time there> for you.`

`+timezone/match` suits a client that reports no zone: type the time where you are, rounded as you like, and pick your zone from the list.

`+timezone/match 9pm`

Output: `[TIME] It is 21:04 now in these zones. Choose yours:` and a line for each zone, such as `+timezone Europe/Paris · UTC+02:00`.

See [[+help timezone client|help:time.timezone_client]] for the zone your client reports.

Your zone is a `TZ` attribute, as PennMUSH keeps it: on your account, shared by every character on it, unless the game keeps one per character or you have no account. `time(*<name>)` and `timezone(*<name>)` read it too. Everyone can read it unless you hide it, which clears the attribute's `visual` flag. A zone you hide stays hidden when you change it.

**Subtopics:** [[client|help:time.timezone_client]]

**See also:** [[time|help:time.time]]
