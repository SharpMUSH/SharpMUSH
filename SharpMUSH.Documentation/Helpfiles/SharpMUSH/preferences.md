<!-- help-article
{
  "corpus": "help",
  "id": "preferences",
  "lookup": "preferences",
  "aliases": ["preference groups"],
  "sections": [
    {"id": "storage", "heading": "Where a preference is kept", "lookup": "preferences storage"},
    {"id": "softcode", "heading": "Preferences in softcode", "lookup": "preferences softcode"},
    {"id": "json", "heading": "JSON preferences and their version", "lookup": "preferences json"},
    {"id": "play", "heading": "Play's settings", "lookup": "preferences play"},
    {"id": "signin", "heading": "Characters and signing in", "lookup": "preferences signin"},
    {"id": "notices", "heading": "Pop-up notices", "lookup": "preferences notices"},
    {"id": "map", "heading": "The World map", "lookup": "preferences map"}
  ]
}
-->
# Preferences

A package can let each player choose settings of their own: keyboard shortcuts, a client's sounds, how a sheet is shown. It declares them as preference groups. Each group has an id, `<package>.<group>`, and a set of keys, each with a type, a default and the values it allows.

Players change them on the portal's Game preferences page, which lists each group and opens it on a page of its own, and a portal application reads and writes its own group through `api/preferences`. Both check each value against the declaration. The values are ordinary attributes, so softcode reads and writes them with the attribute functions and commands.

- [preferences storage]: account and character groups, and the attributes that hold them
- [preferences softcode]: reading and writing a preference in softcode
- [preferences json]: a JSON value and the version of its shape
- [preferences play]: the portal's Play group, `portal.play`
- [preferences signin]: the starred character and the unlisted ones, `portal.signin`
- [preferences notices]: the portal's pop-up notices, `portal.notices`
- [preferences map]: the World map's group, `portal.map`, with the player's own marker

## Where a preference is kept

Each group says where its values live:

- `account`: on the player's account, `#acct:<key>`. Every character on the account, and every computer, sees the same value.
- `character`: on the character, so each has its own.

A value is the attribute ``PREF`<PACKAGE>`<GROUP>`<KEY>`` there, set NO_COMMAND. A character on no account has no account preferences, and `account()` returns nothing for it.

A `json` value is stored with the version of its shape; see [preferences json].

Uninstalling a package leaves its players' values in place, and installing it again picks them up.

## Preferences in softcode

A preference is an attribute, so [get()] reads it and [default()] reads it with a fallback while the player has set none. An account group's values are on `account(<player>)`; a character group's are on the character.

Example:
```sharp
> think default(account(%#)/PREF`CLIENT-PREFS`KEYBOARD`VOLUME, 70)
```
Output: "70" while the player has set nothing.

Example:
```sharp
> think default(%#/PREF`SHEET-DISPLAY`NOTICES`TAGLINE, none)
```
Output: the tagline the character set, or "none".

Example:
```sharp
> think if(account(%#), default(account(%#)/PREF`CLIENT-PREFS`KEYBOARD`VOLUME, 70), 70)
```
Output: "70" for a character on no account too, for which `account()` returns nothing.

The usual attribute permissions apply: a player reads their own account's attributes, and another player's only with `players.view`. A character sets its own character preferences with `&`, and its account's on `account(me)`, unless staff locked the attribute with [@attribute]. A package's command object that sets an account's value for a player needs `players.moderate`. Softcode setting an attribute directly is not checked against the declaration, so code reading it should cope with a value outside it.

## JSON preferences and their version

A `json` value is stored with the version of its shape: `{"version":<n>,"value":<the JSON>}`. The package declares the version on the key (`version:`, 1 unless given). When a new release of the package changes what a JSON value holds, the package raises the version. Its code then converts a value of an older version to the new shape when it reads one. A JSON value stored without a version, such as one softcode wrote directly, counts as version 1.

Example:
```sharp
> think json_query(get(account(%#)/PREF`CLIENT-PREFS`KEYBOARD`TRIGGERS), get, value)
```
Output: `[{"match":"page"}]` once the player has saved that list.

Example:
```sharp
> think json_query(get(account(%#)/PREF`CLIENT-PREFS`KEYBOARD`TRIGGERS), get, version)
```
Output: "2" for a value saved while the key was at version 2.

## Play's settings

The portal's group `portal.play` is kept on the account. It holds the Play page settings that follow the player from computer to computer, and how scenes and conversations read: echo (`echo`), keeping pages and channel lines out of the main output (`hide_pages`, `hide_channels`), the examples in the empty input boxes (`input_examples`), the page conversations archived out of Play's Pages list, each with the time of its latest page so a newer page lists it again (`archived_pages`), what a scene's story shows beside each pose (`story_portraits`, `story_names`, `story_times`), whether a channel's or a conversation's view shows each line's time (`comm_times`) and whether it reads as the terminal does, one line each with the name in it (`comm_classic`), the channel groups (`commgroups`), and the input shortcuts' keys, channel leads and escape character (`shortcuts`, `channel_leads`, `escape`). The JSON lists are stored with their version. Changing one on Play changes it for every computer and every character on the account. A tab open elsewhere shows the change when it comes back into view. Settings that only suit one screen, such as the width and the input box's height, stay in that browser.

No package may use the id `portal`.

Example:
```sharp
> think default(account(%#)/PREF`PORTAL`PLAY`HIDE_PAGES, 0)
```
Output: "1" once the player has turned on Hide pages in Play.

## Characters and signing in

The portal's group `portal.signin` is kept on the account. `character` is the character starred on the account page, which a new tab signs in as: its objid, or empty for the account's first character. A tab already playing a character keeps it.

`unlisted` holds the objids of the characters the player leaves out of the character switcher and the lists on Play and in the client, with a space between. The account page lists every character, and the eye beside each one leaves it out or puts it back. The character a tab is playing is always in its lists.

## Pop-up notices

The portal's group `portal.notices` is kept on the account. Its one key, `mail_fades`, decides what a new-mail pop-up does: on (the default), it closes by itself after 10 seconds, and stays open while the pointer rests on it; off, it stays until the player closes it or clicks Read. The unread count on the Mail icon stays either way. Players change it on Game preferences, under Notices.

Example:
```sharp
> think default(account(%#)/PREF`PORTAL`NOTICES`MAIL_FADES, 1)
```
Output: "0" once the player has turned off New mail pop-ups close by themselves.

## The World map

The portal's group `portal.map` is kept on the character. The World map page changes it.

- `reality`: the reality last chosen on a map that has several (see `help world realities`)
- `marker`: the picture that marks the character's own room on every map. Empty is a turning crystal.
- `marker_size`: how large the marker is, from 0.5 to 3. 1 is the ordinary size.

A marker is one of these:

- `<package>/<set>/<picture>`: a picture of an installed tile set. `:2` after it takes the second of a picture that has several.
- `/<path>` or `https://<address>`: a PNG, GIF or WebP image. An animated image plays on the map.

Only the player sees their own marker. To choose it, open the map the character is on, choose You are here, then Change your marker.

Example:
```sharp
> &PREF`PORTAL`MAP`MARKER me=tiles-fantasy/overworld/houses:2
> &PREF`PORTAL`MAP`MARKER_SIZE me=1.5
```
Output: maps show a house, half again as large as usual, where the player is.

::: seealso
- [accounts attributes]
- [accounts attribute permissions]
- [default()]
:::
