![Watch list logo](logo.webp)

# Watch list

`+watch` tells you when the people you follow connect and leave, and shows their `+who` status. `+friend`
is the same command.

![The watched players who are on, with `+watch`](shots/watch.webp)

*The watched players who are on, with `+watch`.*

## Commands

- `+watch/add <name>` watches someone, and `+watch/del <name>` stops.
- `+watch` lists the people you watch who are on, with where they are and their status.
- `+watch/mute` keeps the list but stops the lines for this character.
- `+watch/accadd <name>` has every character on your account watch someone, and `+watch/accdel <name>` stops. The person watched sees only the name of the character who added them.
- `+watch/optout` stops anyone watching you, and `+watch/optin` lets them. `+watch/accoptout` and `+watch/accoptin` are for your whole account.
- `+watch/watchers` shows who watches you.

Staff choose whether players can be watched until they opt out, or only once they opt in: `+config watch/optin`.

## Add-ons

- `watch-config`
- `watch-help`
- `watch-alts`, with the `alts` package: `+watch/alts <name>` also watches the alts on someone's public `+alts` list
