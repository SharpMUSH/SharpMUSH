Some clients tell the game which time zone they are in. When you have not set one, the game uses it:

- The web portal always reports your browser's zone.
- BSD telnet and inetutils telnet report it when you type `environ define TZ Europe/Paris` and then `environ export TZ` at the `telnet>` prompt, before you open the game.
- PuTTY reports it when you add `TZ` with your zone, such as `Europe/Paris`, under Connection, Data, Environment variables.
- Mudlet, TinTin++, MUSHclient and most other MUD clients report none. Use `+timezone/match` or `+timezone <zone>`.

When your client reports no zone, a game may look one up from where you connect from, by asking a zone service on the internet. Staff decide whether it does and which service it asks. The guess is often wrong behind a VPN or on a mobile network.

A zone set this way is hidden, since you did not choose to share it: `+timezone/unhide` shares it. A zone you set yourself is never changed. A game may only tell you what it found, and leave setting it to `+timezone/detect`, or ignore it: see `+help time settings`.

Output, on logging in from the web portal in Paris with no zone set: `[TIME] Done: Your time zone is now Europe/Paris (UTC+02:00), from your client. Only you and staff see it: +timezone/unhide shares it, and +timezone <zone> changes it.`
