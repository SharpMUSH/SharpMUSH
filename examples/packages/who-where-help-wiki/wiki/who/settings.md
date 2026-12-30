Staff change what `+who` and `+where` show with `+config who-where`:

- `idle-after`: how long a player is idle before their name is drawn muted. An hour by default.
- `who-order`: the order a bare `+who` uses, `name` or `idle`.
- `where-view`: the view a bare `+where` shows, `grouped`, `room` or `name`.

Example:

```
> +config who-where/where-view=room
[CONFIG] Done: who-where/where-view is now room, was grouped.
```

Output: one line saying what the setting is now and what it was.
