<!-- help-article
{
  "corpus": "help",
  "id": "config-command",
  "lookup": "@config",
  "since": "0.9.0",
  "aliases": [],
  "sections": [
    {"id": "listing", "heading": "Listing options", "lookup": "@config listing"},
    {"id": "help", "heading": "What options do", "lookup": "@config help", "aliases": ["@config/help"]},
    {"id": "set", "heading": "Changing an option", "lookup": "@config set", "aliases": ["@config/set"]},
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
`@config/preview <option>=<value>`<br>
`@config/help <category>|<option>`

With no arguments, @config lists the categories of configuration options for the MUSH. With an argument, @config lists the options in the given `<category>`, or the options whose names match `<option>`; see [@config listing].

When exactly one option matches, `@config` outputs its value, as `config()` returns it; otherwise it outputs nothing.

Only God can see the SQL credentials (sql_username, sql_database). The SQL password is not a configuration option: it is the `sql.password` secret, which nobody can see. See [@secret].

For information about parameters, see [@config parameters].

`/list` and `/lowercase` are accepted, as in PennMUSH, and list the same way as `@config` alone.

- [@config listing]: what a listing shows
- [@config help]: what each option does, its default and its help
- [@config set]: which values an option takes, and what cannot be set
- [@config conflicts]: what a tighter name rule, limit or page log retention finds already in the game
- [@config stored]: where a change is kept, and options the game does not read

## Listing options

`@config <category>`<br>
`@config <option>`

`@config <category>` lists the options in that category. `@config <option>` lists every option whose name starts with `<option>`, or, if none does, every option whose name contains it, and links the categories they are in. Each option's name, which runs `@config <name>` when clicked, stands beside its value; an option that takes one of a fixed set lists the set under it.

```sharp
> @config image
+=================< Configuration options matching 'image' >=================+
| image_hosts:     any                                                       |
|                  One of: any, allow, block, off                            |
| image_host_list:                                                           |
+============================================================================+
| Cosmetic * All categories                                                  |
+============================================================================+
```

## What options do

`@config/help <category>|<option>`

`@config/help` says what options do. Given a category, or a word several option names hold, it lists each option with a short description. Given one option, it shows the description, the value, the default, the values it takes and the help topic that explains it.

```sharp
> @config/help mud_name
+=============================< About mud_name >=============================+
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
