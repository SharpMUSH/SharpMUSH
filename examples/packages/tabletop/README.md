![Tabletop logo](logo.webp)

# Tabletop

Games with tokens on the World map, with `+tabletop`.

- A **tabletop** is a group that plays together. It can have several storytellers.
- Its **stages** are maps set up for play. Each person is on one of them, so two storytellers can run two stages at the same time.
- **Tokens** are the characters and foes on a stage. Players move their own, round walls and through doors, and see what their
  characters can see.

Everything works by typing, on any client. In the portal the World map draws the stage, tokens are dragged or moved with the arrow
keys, and a bar over the map shows who is on which stage.

```
+tabletop/new Thursday
+tabletop/member Anna
+tabletop/stage Barrow=The Barrow
+tabletop/go The Barrow
+tabletop/add *Anna=0,2
+tabletop/add Ghoul=5,2
+tabletop/call The Barrow=all
+tabletop/turns
```

A stage you prepared is copied for each session: `+tabletop/copy The Barrow=Friday in the Barrow`.

`+help tabletop` has the commands, when the game has `+help` and the `tabletop-help` package.

## Who may do what

`+tabletop` is softcode on this package's object, and decides it. Storytellers do anything at their tabletop, but never move another
storyteller. Players move their own tokens and go to the stages they were called to, or that are open. A map can be set up by whoever
controls it, or passes its lock: `@lock/user:TABLETOP <map>=<key>`.

Everyone may start a tabletop, up to five each. Take the permission `softcode.tabletop.start` from the `everyone` role to choose who
may, and change the number with `+config tabletop/most` (package `tabletop-config`).

## Softcode

`+tabletop` runs `@tabletop`, which is for wizards: it names who acts and the address of what it is about, and does it. Your own
softcode can use it too, such as an event that moves a guard. `help @tabletop` and `help tabletop functions` have it all.

```
@tabletop/move 5/2/7=Mira,n n e
think tabletop(5/2/7,place)
```

## Rules

The tabletop knows no game system. With none, a token goes 6 squares a turn, acts in the order of a 1d20, and has the bars
and conditions the storyteller gives it. A package for a game system changes that by filling these slots:

| Slot | What it does |
|---|---|
| `tabletop/system` | answers questions: speed, the cost of land, corner steps, turn order, sight, and what a token's bars and conditions are |
| `tabletop/check` | refuses what a player does, with the reason |
| `tabletop/event` | runs commands when something happened |
| `tabletop/action` | gives the chosen token buttons, such as an attack |
| `tabletop/bars` | adds bars to those that tokens are offered, such as hit points or stress |
| `tabletop/conditions` | adds conditions to those that tokens are offered, such as poisoned |

This package fills the last two itself, with HP and common conditions, for a game that has no system. Turn them off with
`+config tabletop/bars=0` and `+config tabletop/conditions=0` (package `tabletop-config`), or change the JSON in ``DATA`BASICS``
on the Tabletop object.

A builder does the same for one map with attributes on it, such as ``TABLETOP`CHECK`MOVE``, and a storyteller for a whole tabletop with an
object of house rules. `help tabletop rules` has each with an example.

## Turning it off

The plugin that keeps the tabletops comes with the server and does nothing without this package. Uninstall the package, and the
game has no tabletop. Tabletops that were in play are kept, and are there again when it is installed.
