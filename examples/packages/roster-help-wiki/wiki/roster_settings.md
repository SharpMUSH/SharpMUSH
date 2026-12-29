`+config roster` shows the settings and changes them:

- `max-per-account`: how many roster characters one account may hold at once. 1 by default; 0 is no limit.
- `idle-days`: the days `+roster/idle` uses when given none. 60.
- `how-to-get`: the line under `+roster` and under an available character saying how a player gets one.
- `return-message`: what the account's characters are told when one of theirs goes back to the roster.
- `field-order`: the fields an entry shows first, in order. `GROUP SUMMARY`.

For example, to let an account hold two:

`+config roster/max-per-account=2`

Output: `[CONFIG] Done: roster/max-per-account is now 2, was 1.`
