![Tabletop logo](logo.webp)

# Tabletop

Games with tokens on the World map. A storyteller starts a tabletop on a painted map, puts tokens on it for characters and
foes, and players move theirs: by dragging or with the arrow keys on the World map in the portal, or with `@token` on any
client. Walls and shut doors stop them, and they see what their characters can see.

```
@tabletop/new Barrow=The Barrow
@token/add *Anna=0,2
@token/add Ghoul=5,2
@tabletop/turns
```

`help @tabletop` and `help @token` have the commands, `help tabletop functions` what softcode can read.

## Rules

The tabletop knows no game system. With none, a token goes 6 squares a turn, acts in the order of a 1d20, and has the hit points
and conditions the storyteller gives it. A package for a game system changes that by filling these slots:

| Slot | What it does |
|---|---|
| `tabletop/system` | answers questions: speed, the cost of land, corner steps, turn order, sight, hit points and conditions |
| `tabletop/check` | refuses what a player does, with the reason |
| `tabletop/event` | runs commands when something happened |
| `tabletop/action` | gives the chosen token buttons, such as an attack |

A builder can do the same for one map with attributes on it, such as ``TABLETOP`CHECK`MOVE``. `help tabletop rules` has each with
an example.

## Turning it off

The plugin that draws and moves the tokens comes with the server and does nothing without this package. Uninstall the package, and
the commands say that the game has no tabletop. Tabletops that were in play are kept, and are there again when it is installed.
