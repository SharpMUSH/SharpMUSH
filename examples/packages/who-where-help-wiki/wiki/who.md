`+who` lists everyone connected, by name, with their alias, how long they have been idle and
connected, the first letter of their `@sex`, and where they are.

- `+who` lists everyone, by name unless the game has set another order.
- `+who/name` lists them by name, and `+who/idle` the least idle first, and
  `+who/conn` the longest connected first.
- `+who <name>` lists only the players whose name or alias starts with `<name>`.

A name is drawn muted once its player has been idle an hour, or as long as the game sets. A player who is unfindable, or
is in an unfindable room, is at `-`. The footer counts who is shown.

Example:

```
> +who mi
+==============================< Who's Online >==============================+
| Name  Alias  Idle  Conn  G  Location                                       |
| -------------------------------------------------------------------------- |
| Mira  Mi      29m   29m  F  The Old Mill                                   |
+============================================================================+
| 1 of 8 connected                                                           |
+============================================================================+
```

Output: a box with one row per player and the count under it.

It shows what a mortal may see, so anyone hiding from the who list is absent from yours as
well as from theirs. A Status column appears when another package gives some player a status,
such as `+status lfrp`.

**See also:** [[where|help:who-where.where]]
