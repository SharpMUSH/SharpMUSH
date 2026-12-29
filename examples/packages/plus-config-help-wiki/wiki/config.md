`+config` shows and changes the settings that the game's softcode systems keep for themselves,
such as how long a status lasts or which fields a profile shows. Each system declares what its
settings accept, and `+config` refuses anything else.

- `+config` lists the systems that have settings.
- `+config <system>` lists a system's settings: the value, what it accepts and what it does.
  A `*` marks a value that is not the default.
- `+config <system>/<setting>` shows one setting, with its default and who may change it.
- `+config <system>/<setting>=<value>` changes it.
- `+config/add <system>/<setting>=<items>` and `+config/remove <system>/<setting>=<items>` add
  words to a list setting or take them out.
- `+config/reset <system>/<setting>` puts back the default.

Some settings are tables: named entries that each have the same fields, such as the statuses
a player may choose.

- `+config <system>/<table>` lists the entries, and `+config <system>/<table>/<entry>` shows one.
- `+config <system>/<table>/<entry>/<field>=<value>` changes one field of an entry.
- `+config/add <system>/<table>/<entry>=<value>` adds an entry, and
  `+config/remove <system>/<table>/<entry>` takes one away.
- `+config/reset <system>/<table>/<entry>/<field>` sets a field to what a new entry starts with.

Anyone may look. Changing a setting needs the `config.admin` permission, the one `@config`
needs, unless the system names another for that setting.

Example:

```
> +config who-where/idle-after=2h
[CONFIG] Done: who-where/idle-after is now 2h, was 1h.
```

Output: one line saying what the setting is now and what it was.

[[+help config types|help:plus-config.config_types]] lists what settings accept, and [[+help config writing|help:plus-config.config_writing]] is for coders
giving a system settings of its own.

**Subtopics:** [[types|help:plus-config.config_types]] · [[writing|help:plus-config.config_writing]]
