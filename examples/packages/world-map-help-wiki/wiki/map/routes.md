Choosing a room on the World map shows the way there from where you stand: the exits to take in turn, over the exits you can see, on this map or across others. The way is drawn on the map, and under it is one line you can paste into any client, such as:

```
walk North Up
```

**Walk there** runs that line as your character. `walk` stops at the first exit that refuses you, such as a locked door, and the map then shows where you are.

`walk` takes exits separated by spaces, so an exit whose name has a space is written by its first alias without one. Give such exits a one-word alias: `@name Coast road=Coast road;road`. A route through an exit with no such name is still shown, with no line to paste.

See `help walk`.
