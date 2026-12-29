# multidescer-rooms

Shows each character's short description beside their name in a room. [`multidescer`](../multidescer/) keeps the short
descriptions, so what others read changes with the outfit a character wears.

```
> look
Harbour Square
Gulls wheel over the wet cobbles.
Contents:
Mira              a tall woman in a grey wool coat
Tobin             a boy with a bandaged hand
Wooden Crate
```

- **`look`.** The package sets `@conformat` on the Ancestor Room (`ancestor_room` in the configuration), so it applies
  to every room without a `@conformat` of its own or on its parent. A long short description wraps in its own column. In
  a room where nobody has a short description, the list looks as it does without this package.
- **The Play page.** The *Here* card shows the short description under each picture. It changes there as soon as the
  character changes clothes.
- **Things.** A thing with a `SHORTDESC` attribute shows it too: `&SHORTDESC crate=nailed shut`.

A room's own `@conformat` gets the names as the reader sees them in `%<entries>`, and can read
`get(<object>/SHORTDESC)` for each object in `%<contents>`.

A package can change how names look in the list through the `name` slot: its attribute gets the name as `look` draws it
as `%0`, the player or thing as `%1` and the person looking as `%#`, and returns the name.

## Turning it off

The package arrives by itself on a game with `multidescer` and `room-contents`. An Ancestor Room that already has a
`@conformat` keeps it.

- For one room: `@conformat here=Contents:%r[iter(%<entries>,%i0,|,%r)]` keeps the plain list there.
- For the game: uninstall this package. Players keep their short descriptions, and it is not installed again
  by itself.

Requires `multidescer` 1.3 and `room-contents` 1.5, and an Ancestor Room.
