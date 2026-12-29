A package can put a status in `+who` without editing who-where. It fills the slot
`who-where/status` under `contributes:` in its manifest, with an attribute on one of its
objects. For each player, `+who` runs every contribution in the order `@package/slot
who-where/status` lists. Each gets the status so far as `%0`, empty to begin with, and the
player as `%1`, and returns the status to show; the next gets that. The Status column appears
when any player's status is not empty. To mark staff, a contribution could be
`` if(hasrole(%1,wizard),Staff,%0) ``.

A contribution runs as the object it is on, with `%#` the player reading. A game does the same
without a package with `` TRANSFORM`WHO`STATUS`<name> `` on the Who-Where Function Object, which
runs after the packages', in name order.
