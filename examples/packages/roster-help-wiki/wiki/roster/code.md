Code on a WIZARD object can change the roster the way the commands do, and read it.

- ``@trigger/inline/nobreak/args Roster/INC`API`ASSIGN=character,<name>,to,<character or account>,actor,<objid>[,reason,<text>]`` gives a character to an account. `` INC`API`RETURN ``, `` INC`API`ADD `` (with `group`) and `` INC`API`REMOVE `` take the same arguments. Each leaves `%q<roster_error>` empty when it worked and says why when it did not, and tells nobody.
- ``u(Roster/FUN`API`STATE,<character>)`` is available, held or closed, and empty off the roster. ``u(Roster/FUN`API`FIELD,<character>,<field>)`` reads one field. ``u(Roster/FUN`API`LIST[,<state>])`` lists the roster's characters.

## Steps

After a change, the Roster runs every `` ON`<STEP>`<name> `` attribute on itself, in name order, each queued with `%<character>`, `%<actor>`, `%<reason>` and `%<account>` (the account, `#acct:<n>`). The steps are `ADD`, `ASSIGN`, `RETURN` and `REMOVE`. Wiping a returned character's notes, welcoming a new holder by mail or posting to a channel belongs here:

``&ON`RETURN`WIPE Roster=&NOTES %<character>``

## Switches

`` DATA`ROUTE`<SWITCH> `` on the Roster names the routine a switch runs, `` INC`CMD`<ROUTE> ``. A value with a / in it is an attribute on another object, run with `@trigger/inline/spoof` as the command runs, so another package adds a switch without changing the roster. A package that adds a way to apply says so under `+roster` by setting `` DATA`HOWTOGET`<its name> `` on the Roster.
