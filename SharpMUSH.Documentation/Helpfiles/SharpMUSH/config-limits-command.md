<!-- help-article
{
  "corpus": "help",
  "id": "config-limits-command",
  "lookup": "@config limits",
  "aliases": [],
  "sections": [
    {
      "id": "attribute-limits",
      "heading": "Attribute limits",
      "lookup": "@config limits attributes"
    },
    {
      "id": "communication-and-economy-limits",
      "heading": "Communication and economy limits",
      "lookup": "@config limits communication and economy limits"
    },
    {
      "id": "evaluation-and-queue-limits",
      "heading": "Evaluation and queue limits",
      "lookup": "@config limits evaluation and queue limits"
    },
    {
      "id": "input-and-output-limits",
      "heading": "Input and output limits",
      "lookup": "@config limits input and output limits"
    },
    {
      "id": "connection-and-alias-limits",
      "heading": "Connection and alias limits",
      "lookup": "@config limits connection and alias limits"
    }
  ],
  "redirects": {
    "@config limits2": "@config limits communication and economy limits",
    "@config limits3": "@config limits evaluation and queue limits",
    "@config limits4": "@config limits connection and alias limits"
  }
}
-->
# @config limits

Limits and other constants.

- `max_dbref=<dbref>`: The highest dbref an object can have. If 0, there is no limit on database size.
- `max_logins=<number>`: The most connections that may have a player logged in at once. Past it, only wizards and holders of the Login power may log in, and anyone else is shown the full message (see [@motd]). 0, the default, is no limit.
- `max_guests=<number>`: The maximum number of connected guests. If 0, no limit. If -1, limited by the number of guest players in the db.
- `max_named_qregs=<number>`: Accepted but ignored: SharpMUSH does not limit named q-registers.
- `connect_fail_limit=<count>`: Once an IP address has failed this many logins in ten minutes, its login attempts are refused until the oldest failure is ten minutes old, from 1 to 100.
- `idle_timeout=<time>`: The number of seconds a player can be idle before getting booted, from 0 to 86400. 0 means no limit.
- `unconnected_idle_timeout=<time>`: The number of seconds a connection can sit at the login screen before getting booted, from 0 to 3600. 0 means no limit.

## Attribute limits

- `max_attrs_per_obj=<number>`: The most attributes an object can have, branches included. A set that would create more fails with `#-1 TOO MANY ATTRIBUTES`. From 10 to 1000000; 100000 by default.
- `max_attribute_value_length=<number>`: The longest attribute value, in UTF-8 bytes of its plain text, that `valid(attrvalue, ...)` accepts. From 100 to 1000000; 65536 by default. A set of a longer value fails with `#-1 ATTRIBUTE VALUE TOO LONG`.
- `max_wizard_attribute_value_length=<number>`: The longest attribute value on an object owned by a wizard, a wizard's own player included. From 100 to 5242880; 2097152 (2 MB) by default. `max_attribute_value_length` applies instead where it is larger. `valid(attrvalue, ...)` does not use this option.

## Communication and economy limits

- `whisper_loudness=<number>`: The percentage chance of a whisper/noisy being heard.
- `starting_quota=<number>`: How much quota new players get.
- `starting_money=<number>`: Accepted but ignored; SharpMUSH has no money.
- `paycheck=<number>`: Accepted but ignored; SharpMUSH has no money.
- `max_pennies=<number>`: Accepted but ignored; SharpMUSH has no money.
- `mail_limit=<number>`: How many @mail messages the folder new mail arrives in may hold. New mail is refused when that folder is full. Messages filed into other folders do not count, so this is not a limit on all the mail a player keeps. Mail stays until it is deleted and purged.
- `max_depth=<number>`: How deep indirect @lock chains can go.
- `player_queue_limit=<number>`: The number of commands a player can have queued at once.
- `global_queue_limit=<number>`: How many jobs all the queues together may hold, running ones included. 10000 by default. See [queue budgets].
- `command_burst_size=<number>`: How many typed lines one connection may have waiting or running. Typed lines never count against player_queue_limit. 100 by default. See [queue budgets typed input limits].
- `queue_loss=<number>`: Accepted but ignored; SharpMUSH has no money.
- `queue_chunk=<number>`: Accepted but ignored; the queue does not run in batches.

## Evaluation and queue limits

- `function_recursion_limit=<number>`: The depth to which softcode functions can call more functions.
- `function_invocation_limit=<number>`: The maximum number of softcode functions that can be called in one command, 100000 by default. [@livewire] gives one object, or one owner's objects, a limit of its own.
- `memo_max_bytes=<number>`: The most memory, in bytes, [memo()] may keep answers in. Past it the least recently used answers are dropped; 0 keeps none.
- `memo_max_entries=<number>`: The most answers [memo()] may keep. Past it the least recently used answers are dropped; 0 keeps none.
- `memo_window=<number>`: The most seconds a [memo()] answer is kept; 0 for no time limit. A change to anything it looked at drops it sooner.
- `guest_paycheck=<number>`: Accepted but ignored; SharpMUSH has no money.
- `max_guest_pennies=<number>`: Accepted but ignored; SharpMUSH has no money.
- `player_name_len=<number>`: The maximum length of a player name.
- `queue_entry_cpu_time=<number>`: The maximum number of milliseconds a queue entry can take to run.
- `use_quota=<boolean>`: Controls if quotas are used to limit the number of objects a player can own.

## Input and output limits

How much a player may send into the game, or have it produce. A role sets its own with `@role/limit`, and one player's are set with [@throttle], which explains how they work. A rate of 0 is no limit.

- `input_limit=<number>`: The most characters in one line a player sends, from 128 to 5242880; 5242880 by default.
- `input_rate=<number>`: The most lines a player sends in a minute; 0 by default.
- `output_limit=<number>`: The most characters one function may produce for a player, from 1024 to 5242880; 5242880 by default.
- `output_rate=<number>`: The most characters a minute a player's commands and code send to other people; 0 by default.
- `guest_input_limit=<number>`: `input_limit` for guests and connections not logged in; 8192 by default.
- `guest_input_rate=<number>`: `input_rate` for guests and connections not logged in; 120 by default.
- `guest_output_limit=<number>`: `output_limit` for guests and connections not logged in; 65536 by default.
- `guest_output_rate=<number>`: `output_rate` for guests; 50000 by default.

## Connection and alias limits

- `max_aliases=<number>`: The maximum number of aliases a player can have.
- `max_gallery_images=<number>`: The most images one character's profile gallery may hold. An upload past it is refused.
- `push_idle_seconds=<number>`: Seconds without input after which `@push` treats a player as away, unless a portal tab of theirs is in view (see [@push]).
- `push_limit=<number>`: The most push notifications `@push` sends one player in a minute.
- `push_devices=<number>`: The most browsers one account may turn push notifications on in.
- `keepalive_timeout=<time>`: How long a KEEPALIVE player's telnet connection can go without output before it is sent a telnet NOP, to stop routers dropping idle connections. See [KEEPALIVE].
- `max_parents=<number>`: The maximum number of levels of parenting allowed.
- `call_limit=<number>`: The maximum number of times the parser can be called recursively for any one expression.
- `chunk_migrate=<number>`: Accepted but ignored; every attribute is kept in the database file.
