Other code reads availability through functions on the Availability object. It is WIZARD, so only privileged code may `u()` them, such as the Scene Logger when scene-availability is installed.

- `` u(<Availability>/FUN`FREE`AT,<player>,<start>,<end>) ``: `1` when the player is free from `<start>` to `<end>`, in seconds, `0` when not, nothing when they have set no times.
- `` u(<Availability>/FUN`FIND`RUNS,<players>,<from>,<steps>,<least steps>[,<characters>]) ``: the times from `<from>` when every player is free for at least so many steps, each `<start>:<end>` in seconds. A player among `<characters>`, the characters of one account, is free only when all of them are.
- `` u(<Availability>/FUN`ENTRY`SPANS,<key>,<n>,<from>,<to>) ``: when one entry happens between two moments, each `<start>:<end>`. `` u(<Availability>/FUN`KEY,<player>) `` is the key.

Another package adds to `+avail` on the Availability object: a `` DATA`ROUTE`<SWITCH> `` leaf naming an `` INC` `` routine adds a switch, and a package fills two slots under `contributes:` in its manifest: `availability/find` adds to the footer under `+avail/find`'s times, given the footer so far and the times, and `availability/together`, given the characters so far and a player, returns the characters anyone may know are that player's, which then count as one. `@package/slots availability` lists who fills them. A game does the same without a package with a `` TRANSFORM`AVAIL`FIND`<name> `` or `` TRANSFORM`AVAIL`TOGETHER`<name> `` on the Availability object, which runs after the packages', in name order.

For example, for a player busy on weekdays from 9:00 to 17:00 in UTC:

`` think u(<Availability>/FUN`FREE`AT,*Ann,1792054800,1792062000) ``

Output: `0`
