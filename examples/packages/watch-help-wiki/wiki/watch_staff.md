Staff who can change the game's configuration (the `config.admin` permission) change these with `+config watch`; `+config watch/<setting>=<value>` changes one:

- `optin`: yes means nobody can be watched until they opt in with `+watch/optin`. No means everyone can until they opt out with `+watch/optout`. When you turn it on, watches on people who have not opted in stop working until they do. No.
- `max`: how many people a character's own list may hold, and an account's. 100.
- `quiet`: how long before a player's connect is announced again, so a dropped connection does not announce itself each time. 5 minutes.
