The numbers come from `activity()`, which returns them as JSON: see `help activity()`. Your own code can draw them another way.

## Adding to +health

Another package adds lines to the `+health` summary by filling the slot `health/screen` under `contributes:` in its manifest. Each contribution, in the order `@package/slot health/screen` lists, is given the summary so far as `%0`, the reader as `%1` and the days as `%2`, and returns the summary with its own lines added. A game does the same without a package with an attribute named `` TRANSFORM`HEALTH`SCREEN`<name> `` on the Health object, which runs after the packages', in name order.

A package adds a view by attaching `` INC`VIEW`<name> `` to the Health object: `+health/<name>` runs it, after the permission check, with `%q<days>` and `%q<zone>` set. The health-jobs package adds `+health/staff` this way.
