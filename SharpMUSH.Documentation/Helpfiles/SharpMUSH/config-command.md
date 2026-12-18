<!-- help-article
{
  "corpus": "help",
  "id": "config-command",
  "lookup": "@config",
  "since": "0.9.0",
  "aliases": [],
  "sections": [
    {"id": "listing", "heading": "Listing options", "lookup": "@config listing"},
    {"id": "option", "heading": "One option", "lookup": "@config option"},
    {"id": "set", "heading": "Changing an option", "lookup": "@config set", "aliases": ["@config/set"]},
    {"id": "formatted", "heading": "Formatted options", "lookup": "@config formatted"},
    {"id": "conflicts", "heading": "What a tighter value finds", "lookup": "@config conflicts", "aliases": ["@config/preview"]},
    {"id": "stored", "heading": "The stored configuration", "lookup": "@config stored", "aliases": ["@config/save"]}
  ]
}
-->
# @config

`@config`<br>
`@config [<category>|<option>]`<br>
`@config/set <option>=<value>`<br>
`@config/save <option>=<value>`<br>
`@config/preview <option>=<value>`

With no arguments, @config lists the categories of configuration options for the MUSH. With an argument, @config lists the options in the given `<category>`, or the options whose names match `<option>`; see [@config listing].

When exactly one option matches, `@config` outputs its value, as `config()` returns it; otherwise it outputs nothing.

Only God can see the SQL credentials (sql_username, sql_database). The SQL password is not a configuration option: it is the `sql.password` secret, which nobody can see. See [@secret].

For information about parameters, see [@config parameters].

`/list` and `/lowercase` are accepted, as in PennMUSH, and list the same way as `@config` alone.

- [@config listing]: what a listing shows
- [@config option]: one option's description, default and help
- [@config set]: which values an option takes, and what cannot be set
- [@config formatted]: options that keep colours, such as wall_prefix
- [@config conflicts]: what a tighter name rule, limit or page log retention finds already in the game
- [@config stored]: where a change is kept, and options the game does not read

## Listing options

`@config <category>`<br>
`@config <option>`

`@config <category>` lists a category's options. `@config <option>` lists the options whose names start with `<option>`, or else contain it, with links to their categories. Each name runs `@config <name>` when clicked; beside it is the value, and under it what the option does and any fixed set of values it takes. One match is shown on its own: see [@config option].

```sharp
> @config chan_
+=================< Configuration options matching 'chan_' >=================+
| chan_cost:      1000                                                       |
|                 Cost in pennies to create a new channel                    |
| chan_title_len: 80                                                         |
|                 Maximum length of channel titles                           |
+============================================================================+
| Chat * All categories                                                      |
+============================================================================+
```

## One option

`@config <option>`

When exactly one option matches, `@config` shows it on its own: what it does, its value and default, its category, the values it takes, and the help topic that explains it. It outputs the value, as `config()` returns it.

```sharp
> @config mud_name
+================================< mud_name >================================+
| Name of your MUSH as displayed to players                                  |
+============================================================================+
| Value:    SharpMUSH                                                        |
| Default:  SharpMUSH                                                        |
| Category: Net                                                              |
| More:     help @config net web                                             |
+============================================================================+
```

## Changing an option

`@config/set <option>=<value>`

The wizard-only `/set` switch changes the value of `<option>` to `<value>`. Booleans take yes/no, true/false or 1/0; numbers may be written with a leading `#`; an object option takes -1 for none. A value that does not fit the option, or that the configuration's own checks reject, is refused and nothing changes. Options naming files (the File and Message categories), the SQL credentials, and list-valued options (banned names, sitelock rules, restrictions; see [@sitelock]) cannot be set this way. Database settings, which rename stored data, are listed but set with [@dbconfig].

## Formatted options

Most options keep only the text of `<value>`. The wall prefixes (`wall_prefix`, `rwall_prefix`, `wizwall_prefix`) and the backup messages (`dump_message`, `dump_complete`, `dump_warning_1min`, `dump_warning_5min`) keep its colours too, so a value built with ansi() or tone() is shown as it was set. `config()` returns the value with its colours. The wall prefixes start as `[ANNOUNCEMENT]`, `[ADMIN]` and `[BROADCAST]`, drawn as the `[GAME]` notices are. The portal's configuration page edits these options with the format menu.

```sharp
> @config/set wall_prefix=[ansi(hr,Announcement:)]
Option set.
> @wall The game restarts in five minutes.
Announcement: The game restarts in five minutes.
```

Output: the wall, with "Announcement:" in bright red.

## What a tighter value finds

`@config/preview <option>=<value>`

Four options apply only to what is written after a change: `player_name_spaces`, `player_name_len`, `max_attrs_per_obj` and `max_attribute_value_length`. A lower `page_log_retention_days` makes the hourly purge delete older logged pages.

When `/set` or `@disable` makes one tighter, it lists what already breaks it: how many, and the ten largest (pages are only counted). `/preview` does this without setting anything and outputs the number. The portal shows it before saving.

```sharp
> @config/preview player_name_len=15
Players with names longer than 15 characters: 3. They keep their names; new names and renames must fit.
+===========================< player_name_len=15 >===========================+
| Object                                                          Characters |
| -------------------------------------------------------------------------- |
| Wanderer_of_the_Wastes(#24)                                             22 |
| Thessaly_Nightbloom(#28)                                                19 |
| Captain Ironvale(#26)                                                   16 |
+============================================================================+
```

Output: `3`, the number found.

## The stored configuration

`@config/save <option>=<value>`

SharpMUSH keeps one stored configuration, which the web portal's configuration page also edits, and the game reads its options from it. So every `/set` is stored and lasts across restarts. God may also use `/save`, which does the same and says so; there is no mush.cnf to write back to. A few options are not read by the game at all (the listening addresses and ports belong to the connection server's own configuration), so setting them has no effect.
