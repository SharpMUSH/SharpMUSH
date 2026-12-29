Each step on the checklist is an entry on the Onboarding Steps object, inside the Onboarding object in the master room: `` STEP`<STEP> `` holds its label, with `HINT` (how to do it, in a line), `DETAIL` (more about it, for `+welcome <number>`) and `ORDER` (where it comes, lowest first) beneath. A step's name starts with a letter. The steps that come with the game are `basics` (10), `describe` (30), `channel` (40) and `approval` (60).

Code for a step goes on the Onboarding object, keyed the same way, each given the player as `%0`:

- `` CHECK`<STEP> ``: true once the step is done. A step without one is ticked off by the player.
- `` SHOW`<STEP> ``: false leaves the step off that player's list. `describe` and `approval` are left off a guest's.
- `` NOTE`<STEP> ``: a line shown in place of the hint, such as where an application stands.

A package adds a step by attaching an entry to the store and its code to the Onboarding object. What a player has done is on the player: `` ONBOARDING`DONE`<STEP> `` for each step they ticked off, and `` ONBOARDING`HIDE `` when they hid the list. A guest's is cleared when its last connection closes.
