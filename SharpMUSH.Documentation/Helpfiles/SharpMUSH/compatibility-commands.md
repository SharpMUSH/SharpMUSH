<!-- help-article
{
  "corpus": "help",
  "id": "compatibility-commands",
  "lookup": "compatibility commands",
  "aliases": [],
  "sections": [
    {
      "id": "added-commands-do-not-run-unimplemented-command",
      "heading": "Added commands do not run `UNIMPLEMENTED_COMMAND`",
      "lookup": "compatibility commands added commands do not run unimplemented command"
    },
    {
      "id": "config-set-is-stored",
      "heading": "`@config/set` is stored",
      "lookup": "compatibility commands config set is stored"
    },
    {
      "id": "config-listings-are-drawn-as-titled-boxes",
      "heading": "`@config` listings are drawn as titled boxes",
      "lookup": "compatibility commands config listings are drawn as titled boxes"
    },
    {
      "id": "entrances-listings-are-drawn-as-titled-tables",
      "heading": "`@entrances` listings are drawn as titled tables",
      "lookup": "compatibility commands entrances listings are drawn as titled tables"
    },
    {
      "id": "command-restrictions-reapplies-without-a-restart",
      "heading": "`command_restrictions` reapplies without a restart",
      "lookup": "compatibility commands command restrictions reapplies without a restart"
    },
    {
      "id": "a-new-game-restricts-no-commands",
      "heading": "A new game restricts no commands",
      "lookup": "compatibility commands a new game restricts no commands"
    },
    {
      "id": "pennmush-s-file-and-allocator-housekeeping-answers-not-supported",
      "heading": "PennMUSH's file and allocator housekeeping answers `NOT SUPPORTED`",
      "lookup": "compatibility commands pennmush s file and allocator housekeeping answers not supported"
    },
    {
      "id": "the-http-and-event-handlers-exist-from-the-start",
      "heading": "The HTTP and event handlers exist from the start",
      "lookup": "compatibility commands the http and event handlers exist from the start"
    },
    {
      "id": "a-drop-to-move-s-event-names-who-caused-it",
      "heading": "A drop-to move's event names who caused it",
      "lookup": "compatibility commands a drop to move s event names who caused it"
    },
    {
      "id": "typed-input-is-bounded-by-a-pending-count-not-a-replenishing-rate",
      "heading": "Typed input is bounded by a pending count, not a replenishing rate",
      "lookup": "compatibility commands typed input is bounded by a pending count not a replenishing rate"
    },
    {
      "id": "stats-counts-sharpmush-s-own-objects",
      "heading": "`@stats` counts SharpMUSH's own objects",
      "lookup": "compatibility commands stats counts sharpmush s own objects"
    },
    {
      "id": "forward-lists-accept-me-and-names",
      "heading": "Forward lists accept `me` and names",
      "lookup": "compatibility commands forward lists accept me and names"
    }
  ]
}
-->
# Compatibility Commands

Deliberate differences in the command table, the configuration, the objects the game starts with and the words a forward list accepts.

## Added commands do not run `UNIMPLEMENTED_COMMAND`

**A choice.**

**PennMUSH** runs a command made with `@command/add` and never `@hook`ed through the `UNIMPLEMENTED_COMMAND` entry (`command.c:1900-1903`), so a hook on `UNIMPLEMENTED_COMMAND` changes what every such command does.<br>
**SharpMUSH** has the added command print "This command has not been implemented." itself. A hook on `UNIMPLEMENTED_COMMAND` changes only what typing `UNIMPLEMENTED_COMMAND` does, and that can be typed directly.<br>
**Why.** Both print the same text, so only a hook on `UNIMPLEMENTED_COMMAND` can tell them apart. Re-entering hook dispatch by command name from inside a command body needs a mechanism only `HUH_COMMAND` has. (#1257)<br>
**Workaround.** `@hook` the added command itself rather than `UNIMPLEMENTED_COMMAND`.

```sharp unchecked
> @command/add foo
> foo
This command has not been implemented.
```

## `@config/set` is stored

**A choice.**

**PennMUSH** changes the running value; the change is lost at restart unless it is also written to `mush.cnf`.<br>
**SharpMUSH** keeps one stored configuration, which the portal also edits, and every `/set` is written to it and lasts across restarts. `/save` does the same and says so.<br>
**Why.** There is no `mush.cnf` for a running game to fall back to.<br>
**Workaround.** Set the value back when a change was meant to be temporary.<br>
**No example.** The difference shows only after a restart, and the parity harness starts each server once per run.

## `@config` listings are drawn as titled boxes

**A choice.**

**PennMUSH** prints each option `@config <option>` matches as a line of its own, the name padded to 40 columns and then the value.<br>
**SharpMUSH** draws the matches as it draws a category: one titled box with each option's name beside its value, the values an option of a fixed set takes under it, and links to the options' categories at the bottom. A client without UTF-8 gets the box in ASCII, and a narrow client gets it laid out again at its own width.<br>
**Why.** The same listing reads as labelled values on a terminal, in the web portal and to a screen reader, and each name is a link to the option.<br>
**Workaround.** Code that reads an option goes through `config()`, which answers as PennMUSH's does. When one option matches, `@config` still outputs its value as `config()` returns it.<br>
**Example.** The parity case `admin.lists` in `tools/parity/scenarios/20-admin-commands.scn` runs `@config names` on both servers.

## `@entrances` listings are drawn as titled tables

**A choice.**

**PennMUSH** prints each entrance as a line of its own, the object followed by `[from: <room>]`, `[home]` or `[dropto]`, then a dashed `Entrances Done` line and a `Totals:` line.<br>
**SharpMUSH** lists the same entrances in the same order as one titled table in the game's look: each entrance, its kind (exit, home or drop-to) in its theme colour, and the room an exit is in, with the totals by type under it. A client without UTF-8 gets the table in ASCII, and a narrow client gets it laid out again at its own width.<br>
**Why.** The listing reads as columns on a terminal, in the web portal and to a screen reader, and follows the game's theme like the other listings.<br>
**Workaround.** Code that wants the entrances calls `entrances()`, which answers with the list of entrances. `@entrances` outputs the same list, and still says `Nothing found.` when there are none.<br>
**Example.** The parity case `reach.entrances` in `tools/parity/scenarios/69-mortal-reach.scn` runs `@entrances` on both servers.

## `command_restrictions` reapplies without a restart

**A choice.**

**PennMUSH** applies the `restrict_command` lines of `mush.cnf` at startup and restart (`game.c:757`, `bsd.c:1284`). `@config/set restrict_command=<command> <restriction>` applies one more while the game runs (`cmds.c:334-335`, `conf.c:866-896`). Each one replaces the command's restriction (`command.c:1752-1760`). There is no list to take a line out of, so nothing restores a command's original restriction.<br>
**SharpMUSH** keeps the lines as one setting, `command_restrictions`. `@config/set restrict_command` adds a line to it, or replaces the line for that command, and applies it at once, as PennMUSH does. The setting is applied at startup, before `@STARTUP` runs, as PennMUSH does. It is applied again whenever it is changed from the portal or `@config/set`. Each time, every command named in the old or the new setting goes back to its original restriction before the new setting applies. So a command the change no longer restricts is open again, even one the configuration had disabled with `nobody`, and a live `@command/restrict` on any of those commands is lost. Commands the setting does not name, and changes to other options, leave live restrictions alone. (#1250) `@config/set restrict_command` with words that are neither restriction words nor a valid lock says `Couldn't set that option.`; PennMUSH says `Option set.` and leaves the command unlocked.<br>
**Why.** The configuration can be changed while the game is running; a restriction that waits for a restart looks as if it had been ignored. A mistyped restriction is refused rather than leaving the command open to everyone.<br>
**Workaround.** After changing `command_restrictions`, repeat any `@command/restrict` still wanted on a command it names, or put it in the setting itself.<br>
**Example.** The parity case `choice.restrictions-reapply` in `tools/parity/scenarios/40-compat-choices.scn` runs it on both servers.

## A new game restricts no commands

**A choice.**

**PennMUSH** ships `restrict.cnf` and includes it from `mush.cnf`, so a stock game applies 21 `restrict_command` lines at startup (`game/restrictcnf.dst`). A guest cannot `@create`, `@dig`, `@open`, `@set`, `@link` or `@lock`. A FIXED player's `home` is refused with `You can't do that IC!`. `@destroy` is `noplayer` with its own message, so a player's `@destroy <thing>` is answered `Use @recycle instead` and the thing is not destroyed (`game/restrictcnf.dst:86`, sent by `command.c:2336-2339`).<br>
**SharpMUSH** ships `command_restrictions` empty. Every command in a new game is open to whatever its own permission check allows: a player's `@destroy <thing>` destroys the thing, and a guest can `@create`. An imported game keeps its own: reading a PennMUSH `mush.cnf` carries its `restrict_command` and `restrict_function` lines into `command_restrictions` and `function_restrictions`, which are applied at startup (see [restrict imported]).<br>
**Why.** Those lines are one site's policy, not the engine's behaviour; `restrict.cnf` is a file the administrator edits, and two PennMUSH games rarely ship the same one. Taking `@destroy` from ordinary players on a fresh install is the game's decision, and SharpMUSH does not make it for a world nobody has configured yet.<br>
**Workaround.** Put the lines back, in the words PennMUSH writes them: `@config/set restrict_command=@destroy noplayer " Use @recycle instead`, one per command, or set `command_restrictions` (or `function_restrictions`) from the portal's configuration page. Each word means there what it means in `restrict.cnf`, and the restriction applies at once and lasts across restarts.<br>
**Example.** The parity case `choice.no-restrictions` in `tools/parity/scenarios/40-compat-choices.scn` runs it on both servers.

## PennMUSH's file and allocator housekeeping answers `NOT SUPPORTED`

**A choice.**

**PennMUSH** trims its own log files with `@logwipe` and reports its attribute-chunk allocator with `@stats/chunks`, `/regions`, `/paging` and `/freespace`.<br>
**SharpMUSH** writes its logs to the sinks named in its configuration and stores attributes in its database, so it has neither. Those commands return `#-1 NOT SUPPORTED`, and `@logwipe` also records the attempt in the server log.<br>
**Why.** Nothing in the game owns the resource those commands manage.<br>
**Workaround.** Rotate logs where they are configured.<br>
**Example.** The parity case `choice.housekeeping` in `tools/parity/scenarios/40-compat-choices.scn` runs it on both servers.

## The HTTP and event handlers exist from the start

**A choice.**

**PennMUSH** has no HTTP or event handler until a wizard creates an object and points `http_handler` or `event_handler` at it.<br>
**SharpMUSH** creates the HTTP Handler (#8) and the Event Handler (#9) in a new database, with the options already pointing at them and the default HTTP verb attributes installed.<br>
**Why.** The web portal is built on handler routes and needs them present.<br>
**Workaround.** Extend the shipped handlers rather than creating new ones. See `help http` and `help event`.

A new PennMUSH database has no `#8` or `#9`, and answers `#-1 NO SUCH OBJECT VISIBLE` twice:

```sharp
> think [name(#8)]|[name(#9)]
HTTP Handler|Event Handler
```

## A drop-to move's event names who caused it

**A choice.**

**PennMUSH** reports the move of an object sent through a drop-to as caused by `SYSEVENT` (`move.c:187`).<br>
**SharpMUSH** has no `SYSEVENT` object and passes on the enactor whose action caused the move. This shows only in the enactor of the ``OBJECT`MOVE`` event. (#1006 item 9)<br>
**Why.** There is no `SYSEVENT` dbref to name.<br>
**Workaround.** Do not rely on an ``OBJECT`MOVE`` handler's enactor to tell a drop-to move from any other.<br>
**Example.** The parity case `choice.dropto` in `tools/parity/scenarios/40-compat-choices.scn` runs it on both servers.

## Typed input is bounded by a pending count, not a replenishing rate

**A choice.**

**PennMUSH** keeps a typed line out of the queue entirely. `run_user_input` hands its `QUEUE_SOCKET` entry straight to `do_entry` (`cque.c:1076-1088`), so it never touches the tally `queue_limit` reads. PennMUSH bounds typed lines on the descriptor instead: a burst of `COMMAND_BURST_SIZE` commands that replenishes at `COMMANDS_PER_SECOND` (`conf.h:99-100`, `bsd.c:197,1000-1004`).<br>
**SharpMUSH** also keeps typed input out of `player_queue_limit`, so a full owner queue never stops its owner typing and a typed line is never why another of that owner's commands is refused. It bounds it by socket with `command_burst_size`, which defaults to the same 100 but caps the number of typed lines waiting to run rather than the rate at which they start. A connection over that cap is told `Queue admission rejected: ConnectionLimit.` (#1320)<br>
**Why.** SharpMUSH queues typed input rather than running it inside the network loop, so a pending count is the quantity it has; a replenishing rate would delay input the queue is already ready to run.<br>
**Workaround.** None needed for softcode. Raise `command_burst_size` if a client that sends large scripted bursts is refused.

PennMUSH answers `#-1 NO SUCH CONFIG OPTION`:

```sharp
> think config(command_burst_size)
100
```

## `@stats` counts SharpMUSH's own objects

**A choice.**

**PennMUSH** starts a database with Room Zero, One and the Master Room, so `@stats` counts the game's own objects.<br>
**SharpMUSH** counts its own system objects as well: the Package Manager player, the ancestor objects, the HTTP and event handlers, and the objects of the bundled packages. A world imported from PennMUSH gets them too, so its `@stats` totals are higher than PennMUSH's.<br>
**Why.** Those are real objects in the world, and `@stats` counts objects.<br>
**Workaround.** Don't compare `@stats` totals across the two servers. Count the objects you care about with `lsearch()`.<br>
**Example.** The parity case `admin.search` in `tools/parity/scenarios/20-admin-commands.scn` runs it on both servers.

## Forward lists accept `me` and names

**A choice.**

**PennMUSH** refuses any word in `FORWARDLIST`, `DEBUGFORWARDLIST` or `MAILFORWARDLIST` that is not a dbref or objid, with "DEBUGFORWARDLIST should contain only dbrefs." (`attrib.c:2331`), so `@debugforwardlist Bot=me` is refused and code writes `%#` instead.<br>
**SharpMUSH** finds each other word as the setter would (`me`, `here`, a name, `*player`) and stores that object's objid. A word that finds nothing, or more than one object, is refused with PennMUSH's message. Every list PennMUSH accepts is stored unchanged.<br>
**Why.** `me` is what people type first, and an objid keeps naming the same object after a rename.<br>
**Workaround.** Write dbrefs or `%#`, for code that has to run on both.<br>
**Example.** The parity case `choice.forwardlist-me` in `tools/parity/scenarios/40-compat-choices.scn` runs it on both servers.
