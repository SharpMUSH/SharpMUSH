Staff with the `softcode.finger.edit` permission set anyone's fields. A game hands it out: `@role/allow wizard=softcode.finger.edit` gives it to every wizard, and `@permission/allow <player>=softcode.finger.edit` to one player.

- `+finger/set <player>/<field>=<text>` sets one, and tells the player.
- `+finger <player>` shows them every field, set or not, and which are hidden.

A player's value is their `` PROFILE`<KEY> `` attribute, so the portal's profile page and other code read the same text.
