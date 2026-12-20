# @config attribs
These options control some attribute behavior.

- `adestroy=<boolean>`: Is the @adestroy attribute used?
- `amail=<boolean>`: Is the @amail attribute used?
- `player_listen=<boolean>`: Is @listen checked on players?
- `player_ahear=<boolean>`: Is @ahear triggered on players?
- `startups=<boolean>`: Run every @startup attribute when the server starts? Turn it off to keep a broken @startup from running; @restart still works.
- `room_connects=<boolean>`: Are @aconnect and @adisconnect triggered on rooms?
- `read_remote_desc=<boolean>`: Can players look at a far-away object that has no @describe? When it is off, they get "You can't see that from here." An object with a @describe can be looked at from afar unless the attribute is NEARBY.
- `empty_attrs=<boolean>`: Can attributes be set to an empty string?
- `gender_attr=<string>`: The attribute that holds an object's gender, which pronoun substitution reads and [@gender] sets. SEX when blank, and by default.
- `reverse_shs=<boolean>`: Accepted but ignored; imported PennMUSH passwords are checked in both byte orders.
- `subj_pronoun_attr=<dbref>/<attribute>`: An attribute that gives the subjective pronoun (%s) in place of the built-in one. It is evaluated as with u(), with %0 set to the pronoun the gender would give, and its result is used. Unset by default.
- `obj_pronoun_attr=<dbref>/<attribute>`: The same for the objective pronoun (%o).
- `poss_pronoun_attr=<dbref>/<attribute>`: The same for the possessive pronoun (%p).
- `abs_pronoun_attr=<dbref>/<attribute>`: The same for the absolute possessive pronoun (%a).
- `attribute_tree_separators=<chars>`: See [attribute trees separators].
- `attribute_tree_display=<char>`: See [attribute trees display].

# @config chat
These options control chat system settings.

- `chan_cost=<number>`: Accepted but ignored; channels cost nothing to create.
- `max_channels=<number>`: How many channels the game may have in all.
- `max_player_chans=<number>`: How many channels each non-admin player may own. 0 means only admins can create channels.
- `noisy_cemit=<boolean>`: Is @cemit/noisy the default?
- `chan_title_len=<number>`: How long can @channel/title's be?
- `use_muxcomm=<boolean>`: Turn on MUX-style channel aliases (addcom, delcom, comlist, comtitle, @clist and `<alias> <message>`)? See [MUXCOMSYS]
- `chat_token_alias=<character>`: A single character that can be used as well as + for talking on channels (+<chan> <msg>)
- `page_log=<boolean>`: Keep each player's pages so they can read their page history, in game (page/recall) and in the web portal? A SharpMUSH extension, on by default; set it to no to keep no page log. See [page log]
- `page_log_retention_days=<number>`: How many days a logged page is kept. -1 (the default) never deletes.

# @config cmds
These options affect command behavior.

- `noisy_whisper=<boolean>`: Does whisper default to whisper/noisy?
- `smart_quote_say=<boolean>`: Does a line that starts with a curly double quote (the opening or closing one a phone keyboard types for ") say the rest, as " does? On by default; set it to no so only " is the say shortcut. See [say]
- `possessive_get=<boolean>`: Does "get container's object" work?
- `possessive_get_d=<boolean>`: Does it work on disconnected players?
- `link_to_object=<boolean>`: Can exits have objects as their destination?
- `owner_queues=<boolean>`: Are command queues kept per-owner, or per-object?
- `full_invis=<boolean>`: Should say by a dark player show up as 'Someone says,'?
- `wiz_noaenter=<boolean>`: If yes, dark players don't trigger @aenters.
- `really_safe=<boolean>`: Does SAFE prevent @nuking?
- `destroy_possessions=<boolean>`: When a player is destroyed, are their objects as well?
- `probate_judge=<dbref>`: The player who is given a destroyed player's objects, channels and feed kinds when they are kept. #1 by default.

# @config costs
SharpMUSH has no money, so only quota_cost has an effect.

- `object_cost=<number>`: Accepted but ignored.
- `exit_cost=<number>`: Accepted but ignored.
- `link_cost=<number>`: Accepted but ignored.
- `room_cost=<number>`: Accepted but ignored.
- `queue_cost=<number>`: Accepted but ignored.
- `quota_cost=<number>`: How much @quota each object uses.
- `find_cost=<number>`: Accepted but ignored.

# @config db
These are database options.

- `player_start=<dbref>`: What room newly created players are in.
- `master_room=<dbref>`: The location of the master room.
- `ancestor_room=<dbref>`: If set to a good object, this is considered a global parent for all rooms. If -1 or a nonexistant object, then disabled.
- `ancestor_exit=<dbref>`: As ancestor_room for exits.
- `ancestor_thing=<dbref>`: As ancestor_room for things.
- `ancestor_player=<dbref>`: As ancestor_room for players.
- `base_room=<dbref>`: The starting room used to determine if other rooms are disconnected.
- `default_home=<dbref>`: The room to send things to when they're homeless.
- `event_handler=<dbref>`: The wizard object whose attributes handle game events. The seeded Event Handler, #9, by default. See [events].
- `package_manager=<dbref>`: The wizard object that owns the objects softcode packages create. #7 by default.
- `messages_object=<dbref>`: See [messages object].
- `exits_connect_rooms=<boolean>`: Is a room with any exit of its own counted as connected, so `@dbck` and the scheduled purge don't warn its owner about it? See [FLOATING].
- `zone_control_zmp_only=<boolean>`: Do we only perform control checks on ZMPs, or do we check ZMOs and ZMRs too?
- `allow_browser_code=<boolean>`: May plugins ship compiled components that run in visitors' browsers as part of the web portal? Off by default. Turn it on only for plugins you trust.

# @config dump
These options affect database saves and other periodic checks.

- `dump_message=<string>`: Shown when a backup of the world starts. Default: `Backing up the database.`
- `dump_complete=<string>`: Shown when a backup of the world is written. Default: `Backup complete.`
- `dump_warning_1min=<string>`: Shown one minute before a scheduled backup. Default: empty, so no warning.
- `dump_warning_5min=<string>`: Shown five minutes before a scheduled backup. Default: empty, so no warning.

These four go to connected wizards and royalty only, each after the `[GAME]` lead, as in `[GAME] Backing up the database.` An empty one shows nothing. Each keeps the colours it is set with; see [@config formatted].
- `warn_interval=<time>`: Seconds between automatic @wchecks.
- `purge_interval=<time>`: Seconds between automatic @purges.
- `recover_keep_players=<time>`: How long a destroyed character stays on the recover list: `forever`, or a time such as `90d`. Default: `forever`
- `recover_keep_objects=<time>`: How long any other destroyed object stays on the recover list. Default: `30d`

A save is a backup: the messages are shown around every `@backup`, `@dump` and scheduled backup, and an empty one is not shown. How often backups are scheduled is the server's SHARPMUSH_BACKUP_INTERVAL setting, not an option, so PennMUSH's dump_interval is read and ignored; so is dbck_interval, since `@dbck` runs only when asked (see [event dump] and [event db]).

# @config flags
These options set the default flags for newly-created objects and channels. Each is a
space-separated list, and setting one replaces the default rather than adding to it.

- `player_flags=<string>`: List of flags to set on newly created players. Default: `enter_ok ansi no_command`
- `room_flags=<string>`: List of flags to set on newly created rooms. Default: `no_command`
- `thing_flags=<string>`: List of flags to set on newly created things. Default: `no_command`
- `exit_flags=<string>`: List of flags to set on newly created exits. Default: none
- `channel_flags=<string>`: The privileges `@channel/add` gives a channel when it names none, such as `player`. Empty by default, which gives none.

An object set NO_COMMAND is not checked for `$`-commands. Use `@set <object>=!NO_COMMAND` on the
ones that carry them, or drop the flag from `thing_flags` if your game puts `$`-commands on things
as a matter of course.

New players also get a basic lock; see [@config player lock].

::: seealso
- [NO_COMMAND]
- [@set]
- [FLAG LIST]
- [@config player lock]
:::

# @config player lock
The basic lock a newly created player gets. It belongs to the flags category.

- `player_basic_lock=<key>`: A lock written as `@lock` takes it, with `me` meaning the new player. Default: `=me`, so only the player passes it and nobody else can pick them up with `get`. Empty sets no lock. A key that is not a lock is refused.

The lock is set as if the player had typed `@lock me=<key>`, so they can change or remove it. If a name in the key finds nothing, the player is locked to themselves instead. It does not stop `@tel`: a player is moved by whoever controls them, or owns the room they are in unless they are HEAVY. Players brought in by a database import keep the locks they had.

Example:
```
> @config/set player_basic_lock=
> @config/set player_basic_lock==me
```
Output: The first creates new players with no basic lock; the second puts the default back.

::: seealso
- [@config flags]
- [@lock]
- [HEAVY]
:::

# @config funcs
These options affect the behavior of some functions.

- `safer_ufun=<boolean>`: Accepted but ignored: the privilege rule described in [u()] always applies.
- `function_side_effects=<boolean>`: Are function side effects (functions which alter the database) allowed?

# @config log
These options affect logging.

- `log_commands=<boolean>`: Should every command be written to the command log? Commands by SUSPECT players are always written, and commands by NO_LOG objects never are. Passwords are starred out.
- `log_forces=<boolean>`: Should @force by wizards, and @force of wizard-owned objects, be written to the wizard log?
- `use_connlog=<boolean>`: Can connlog(), connrecord() and addrlog() read the connection log? On by default; when it is off they return `#-1 CONNECTION LOG DISABLED`.
- `use_syslog`, `error_log`, `command_log`, `wizard_log`, `checkpt_log`, `trace_log`, `connect_log` and `mem_check`: Accepted but ignored. The server writes its logs through Serilog, set in the Serilog section of its appsettings.json, and keeps staff actions in the audit log as well.
