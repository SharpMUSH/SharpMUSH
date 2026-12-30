A `coordinates` or `compass` map shows one level at a time. The arrows beside the level names step up and down, and choosing a room's up or down exit goes to its level.

``MAP`LEVEL`<level>`` names a level; a level without a name is numbered. ``MAP`LEVEL`` is the level a visitor sees first. Someone standing on the map starts on their own level, and `+map` names it on its first line.

```
&MAP`LEVEL`-1 Harbour=Sewers
&MAP`LEVEL Harbour=-1
```

Output:
```
Harbour/MAP`LEVEL`-1 - Set.
Harbour/MAP`LEVEL - Set.
```
