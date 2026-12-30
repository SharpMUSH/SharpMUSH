Staff set duties with `+config staff/duties`, a table. Each duty has a name to change it by, a
`title` that `+staff` shows, the `holder`, and an `order`, lower first. A character is listed at
their lowest duty, before everyone holding none.

- `+config/add staff/duties/<name>=<title>` adds a duty, open until someone holds it.
- `+config staff/duties/<name>/holder=*<player>` gives it to a player. An empty holder opens it again.
- `+config staff/duties/<name>/order=<number>` moves it, from 0 to 999. 50 when added.
- `+config/remove staff/duties/<name>` takes it away.

Example:

```
> +config/add staff/duties/director=Head Director
[CONFIG] Done: Added staff/duties/director. +config staff/duties/director shows it.
> +config staff/duties/director/holder=*John
[CONFIG] Done: staff/duties/director/holder is now John (#24), was none.
```

Output: one line from `+config` for each change.

For two builders, add two duties with the same title, such as `builder` and `builder2`.
