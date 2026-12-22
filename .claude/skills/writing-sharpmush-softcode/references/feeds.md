# Message streams: feeds

Radios, text messages and logs: lines sent to a group and read back later.

## What a feed owns

A system where people send lines to a group and read them back later (a radio, text messages, a staff log) is a **feed kind**, not member lists and history kept in attributes. See `help @feed` and `help feed functions`; the `radio` package (`+radio`) in the official package library is the worked example.

| The feed owns | The system owns |
|---|---|
| Lines, with every name as it was when sent | Names, categories and descriptions of its streams |
| Limits: `max_messages`, `max_bytes`, `max_length`, `max_age` | Moderator and admin lists, and their locks |
| Members, gag, and each member's read position | Titles, personas, colours, restrictions, announcements |
| Two locks: `read` (who may be joined) and `send` (who may speak) | How a line looks: `` FEED`<KIND>`FORMAT ``, listings, recall layout |
| Delivery, and taps that hear every line | Its commands, and who may run them |

- **A wizard defines the kind once**, owned by the system's object: `@feed/define radio=<object>` (needs `feed.admin`, which the wizard role has). From then on, code that controls the owner runs every feed of the kind. Players never type `@feed`; the system's commands do.
- **Key feeds by a stable id, not the name players see.** Feeds are `<kind>/<key>` and have no rename. Keep `` F`<id>`NAME `` in the system and look ids up, so a rename is one attribute.
- **Send as the player.** `@feed/send radio/<id>=%q<text>` from a `$`-command speaks as `%#` (`:` poses, `;` semiposes). `@feed/send/as radio/<id>=<persona>/<text>` stores the name the line appears under.
- **`@feed`'s own messages go to the executor**, the system object, not the player. Report success yourself, and check state with functions (`feedmember()`, `feedinfo()`), not by reading what `@feed` said.
- **One formatter for live lines and recall.** `` FEED`<KIND>`FORMAT `` gets `%0` message, `%1` recipient, `%2` speaker, `%3` style, `%4` key, `%5` persona, `%6` line id. Recall is `feedrecall(<feed>,<n>)` (line ids), then `feedmsg(<id>,text|name|display|style|speaker)` through the same `u()`.
- **Two locks only.** An evaluation lock sees the feed key in `%0`. Everything else about who may do what (moderators, a restriction until a time) is the system's own attributes and `testlock()`.
- **Taps hear every line**: `` @feed/tap radio=<obj>/TAP`LOG `` gets `%0` line id, `%1` feed, `%2` recipients, `%3` speaker, `%4` style, `%5` message, `%6` persona. Use one to copy lines into scenes or a staff log; don't hook delivery for it.
- **A kind of scene line is a pose type.** Record it with `@scene/addpose <scene>=<author>,<showas>,<origin>,<type>,<source>,<tags>,<text>`, and attach `` TYPE`<KEY> `` (JSON: `label`, `presentation`, `tone`, `icon`, `hidden`, `order`) and `` TYPE`<KEY>`FORMAT `` (`%0` pose id, `%1` reader, `%2` line; empty hides it from that reader) to `{{scene/logger}}`, as `radio-scene` does for `radio`. `@scene/types` shows what the plugin made of them.
- **Watch the size.** `@feed/list` shows lines and stored bytes per kind; `feedinfo(<kind>,stored)` and `feedinfo(<kind>/<key>,stored)` give them to code. Set `max_messages` or `max_age` on the kind so a busy stream cannot grow without end.
