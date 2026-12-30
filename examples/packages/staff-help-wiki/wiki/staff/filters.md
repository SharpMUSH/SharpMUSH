A package can change the status after each name in `+staff` without editing the staff package. It fills
the slot `staff/status` under `contributes:` in its manifest. For each row, `+staff` runs every
contribution in the order `@package/slot staff/status` lists. Each gets the status so far as `%0`,
a badge with On duty, Off duty or Offline to begin with, the character as `%1`, and `1` as `%2` when they are
connected, and returns the status to show.

The `staff-status` package is one: it adds a connected staff member's `+status`, such as
`[On duty] · LFRP`.

A game does the same without a package with `` TRANSFORM`STAFF`STATUS`<name> `` on the Staff
List, which runs after the packages', in name order.
