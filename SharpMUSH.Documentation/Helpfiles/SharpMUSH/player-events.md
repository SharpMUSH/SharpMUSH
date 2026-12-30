<!-- help-article
{
  "corpus": "help",
  "id": "player-events",
  "lookup": "Player Events",
  "aliases": ["Event Player", "Event Role"],
  "sections": [
    {"id": "channels-accounts", "heading": "Channels and accounts", "lookup": "player events channels and accounts"},
    {"id": "warnings-limits", "heading": "Warnings and limits", "lookup": "player events warnings and limits"},
    {"id": "roles", "heading": "Roles", "lookup": "player events roles"},
    {"id": "context", "heading": "Context", "lookup": "player events context"}
  ]
}
-->
# Player Events

- **player\`create** (*objid*, *name*, *how*, *descriptor*, *email*)
- Triggered when a player is created. *<how>* is one of "pcreate" or "create". If the player was `@pcreated`, %# is whoever did the `@pcreate`. If the player was made with `create` at the connect screen, %# is #1, *<how>* is "create" and *<descriptor>* is the connection that made it. *<email>* is empty: an account's email belongs to the account, not to the character.

- **player\`connect** (*objid*, *connections*, *descriptor*)
- Similar to `@aconnect`, but for events, and so you can use descriptor.

- **player\`disconnect** (*objid*, *connections*, *hidden*, *cause*, *ip*, *descriptor*, *connected*, *idle*, *received/sent/commands*)
- Similar to `@adisconnect`, but for event system, and with more information available.

- **player\`inactivity**
- Triggered when idle players are disconnected. Only run if at least one player gets idlebooted (Or auto-hidden), not at every inactivity check. The check runs every minute: a player idle longer than idle_timeout is disconnected, unless they may idle (the Idle power, wizards and royalty); one who may idle and is UNFINDABLE is hidden instead, if they may hide. A web portal tab is never idlebooted. With idle_timeout 0, the default, nobody is.

## Channels and accounts

- **player\`channels** (*objid*, *cause*, *channel*)
- Triggered for a connected player when their channel list may have changed. *<cause>* is one of connect, resume, join, leave, status (a change to their own channel flags, such as a gag or a title), rename or delete; *<channel>* is the channel concerned (its new name after a rename), and empty on connect and resume. resume is a web connection that came back to its session, still logged in (a page reload, or a dropped connection), and is sent the list again. Not triggered for a player who is not connected: they are sent their whole list when they connect.

- **player\`feeds** (*objid*, *cause*, *feed*)
- Triggered for a connected player when their place on a feed (see [@feed]) changes. *<cause>* is join, leave, status (they gagged or ungagged it), rename or delete, and *<feed>* is the feed, `<kind>/<key>`, with its new key after a rename. Moving a last-seen mark with @feed/seen triggers nothing. %# is #1.

- **player\`link** (*objid*, *account*)
- Triggered when a character is linked to an account, however it happened: @account/link, @account/claim or claim at the connect screen, the web portal, or a package. *<account>* is the account's `#acct:<key>`, as account() returns it. A character moved from one account to another triggers player\`unlink for the old account, then player\`link for the new one. %# is #1.

- **player\`unlink** (*objid*, *account*)
- Triggered when a character is taken off an account, by @account/unlink, the web portal, or a move to another account. *<account>* is the `#acct:<key>` of the account it left. The character itself is kept. %# is #1.

## Warnings and limits

- **player\`warn** (*objid*, *reason*, *account*)
- Stoppable. Triggered when staff warn a character from the web portal's moderation page. %# is the staff member's character, *<objid>* the warned character, *<reason>* what staff wrote, and *<account>* the staff member's account name. SharpMUSH keeps no warning itself beyond the audit log entry: the handler decides what a warning does, such as sending mail, opening a job or keeping a count. Nothing happens when the handler has no PLAYER\`WARN attribute.

- **player\`throttle** (*objid*, *descriptor*, *limit*, *value*, *times*)
- Triggered when a player goes over an input or output limit (see [@throttle]), at most once a minute for each player and limit. *<limit>* is input_limit, input_rate, output_limit or output_rate, *<value>* what it is set to, and *<times>* how often they went over it since the last time this was triggered. %# is the player. For a connection nobody is logged in on, *<objid>* is empty, *<descriptor>* names it and %# is #1; otherwise *<descriptor>* is empty.

### Roles

- **role\`assign** (*objid*, *role*, *account*)
- Triggered when an object or an account is given a role it did not hold through @role/assign, @set WIZARD or ROYALTY, @power Builder or Guest, or the web portal's Roles page, by a player or a package. *<role>* is the role's short name, such as `approved`. A role given to an object names it in *<objid>* and leaves *<account>* empty; one given to a whole account leaves *<objid>* empty and names the account's `#acct:<key>` in *<account>*. Giving a role already held triggers nothing. %# is whoever gave it, or #1.

- **role\`unassign** (*objid*, *role*, *account*)
- Triggered when a role is taken from an object or an account that held it, with the same arguments as role\`assign. Taking a role away that was not held triggers nothing. Neither event is triggered when roles change without one of those commands: deleting a role with @role/delete, the privileges @chown and @chzone strip, the roles @clone copies, or a database import. %# is whoever took it, or #1.

Approving a character gives it the `approved` role, so role\`assign with *<role>* `approved` is how a handler hears an approval.

```sharp
> &ROLE`ASSIGN #9=@assert strmatch(%<role>,approved); @cemit Staff=[name(%<objid>)] was approved.
```

## Context

- **player\`context** (*objid*, *cause*, *contexts*)
- Triggered for a connected player when their context stack changes, so a handler can send their client the commands the stack now puts first (see [context()]). *<cause>* is push or drop (@context/push or @context/drop, *<contexts>* the name), or use: a line the player typed ran a $-command, or an @input session took it, and that system was not already on top of the stack or was not on it at all. *<contexts>* is then the systems pushed, space-separated, the newest last. A context that fades with age, or is pushed again while it is on top, triggers nothing. %# is the player.
