`+where` shows where everyone connected is standing.

- `+where/grouped` gives each location a line with its name and how many are there, and lists
  the players there under it, by name. `+where` shows this view unless the game has set another.
- `+where/room` lists one player per line, sorted by location.
- `+where/name` lists one player per line, sorted by name.

A player who is unfindable, or is in an unfindable room, is listed under Unfindable, or at `-`
in the one-per-line views.

Example:

```
> +where
===================================< Where >==================================
=< Harbour Watch >===============================================< 1 player >=
Bram
=< Market Square >==============================================< 3 players >=
Ash     Sorrel  Tomas
=< Room Zero >===================================================< 1 player >=
God
=< The Old Mill >===============================================< 2 players >=
Elin  Mira
=< Unfindable >==================================================< 1 player >=
Kit
==============================================================================
8 connected in 4 locations
```

Output: a heading, a line per location with the players there under it, and the count.

**See also:** [[who|help:who-where.who]]
