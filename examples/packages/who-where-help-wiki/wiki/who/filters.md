A package can put a status in `+who` without editing who-where. It fills the slot
`who-where/status` under `contributes:` in its manifest, with an attribute on one of its
objects. For each player, `+who` runs every contribution in the order `@package/slot
who-where/status` lists. Each gets the status so far as `%0`, empty to begin with, and the
player as `%1`, and returns the status to show; the next gets that. The Status column appears
when any player's status is not empty. To mark staff, a contribution could be
`` if(hasrole(%1,wizard),Staff,%0) ``.

A package can also add a column. It fills the slot `who-where/columns` with an attribute named
`` COLUMN`<NAME> `` that gives a player's cell, `%0` being the player. Beneath it,
`` COLUMN`<NAME>`HEADING `` is the column's heading, with a `>` before it to set the column at the
right. `` `PRIORITY `` is 1 for a column every screen shows, and higher for one a narrow screen
drops sooner. With `` `GROW `` set to 1 the column takes spare width. The column stands where the
`who-columns` setting has a `*`, or its own name.

A contribution runs as the object it is on, with `%#` the player reading. A game adds a status
without a package with `` TRANSFORM`WHO`STATUS`<name> `` on the Who-Where Function Object, which
runs after the packages', in name order.
