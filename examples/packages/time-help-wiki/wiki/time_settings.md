`+config time` lists the settings and `+config time/<setting>=<value>` changes one (`config.admin`):

- `zone`: the game's time zone, the one `+time` calls game time. `UTC` by default.
- `zone-store`: where `+timezone` keeps a player's zone. `both`, the default, keeps one on their account as `TZ` on `#acct:<key>` and lets a character have its own: `+timezone <zone>` changes the one in use, `+timezone/account` and `+timezone/character` choose. `account` keeps it on the account only, so every character on it shares one zone; `character` keeps one on each character. A player on no account, such as God, keeps theirs on the character either way. A character's own `TZ` wins over the account's, as it does for `time()`, and setting the account's takes the character's off.
- `format`: how a time is written, in `timefmt()`'s codes. `$a $d $b $Y, $H:$M` by default, which writes `Thu 15 Oct 2026, 20:00`.
- `detect`: what a zone a player's client reports does when they set none. `set`, the default, fills it in, hidden, and tells them; `offer` tells them at login, and `+timezone/detect` sets it; `off` does nothing. See [[+help timezone client|help:time.timezone_client]].
- `detect-ip`: what to do for a player who set no zone and whose client reports none. `off`, the default, does nothing. `set` and `offer` ask the zone service where the player connects from, at login, and then work as for `detect`. Anything but `off` sends those players' addresses to that service, so say so in your game's privacy policy. A guess from an address is often wrong behind a VPN, a proxy or a mobile network, so `offer` suits it better than `set`.
- `ip-service`: the zone service, an https address with `<ip>` where the address goes. `https://ipinfo.io/<ip>/json` by default, which needs no account but limits how many lookups it answers. `https://ipwho.is/<ip>` is another. A private address, such as a player on the same network as the game, is never sent.
- `ip-field`: where the zone is in the service's reply, as a JSON path. `timezone` by default, for ipinfo.io; `timezone.id` for ipwho.is.
- `discord-line`: whether `+time <time>` shows a Discord timestamp for the time it converts. `yes` by default; `no` leaves the line out, for a game that does not use Discord.
- `match-zones`: the zones `+timezone/match` offers, in the order it lists them. Each must be a zone the server knows. About fifty by default, at least one for each offset most players live in.

Short names a player may give `+timezone` or `+time` are attributes on the Clock object, inside the Time object in the master room: `` ALIAS`<name> ``, one each, its value the zone. A short name wins over a zone of the same name.

For example, to keep the game on London time and let players type `irish`:

`+config time/zone=Europe/London`

`` &ALIAS`IRISH <Clock>=Europe/Dublin ``

The IC date has its own settings: see [[+help time ic|help:time.time_ic]].
