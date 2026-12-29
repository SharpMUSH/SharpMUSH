``MUDFORGE`DRAW`` says how an object is drawn:

- **A thing**: `wolf`, `goblin` or another creature MudForge has a drawing for, or a kind: `humanoid`, `animal`, `beast`, `insect`, `reptile`, `undead`, `fungoid` or `elf`. Also `trainer`, `healer` and `questgiver`. A thing without the attribute is not on the map.
- **A room**: `home`, `inn`, `shop`, `smithy`, `temple`, `library`, `barracks`, `stable`, `kitchen`, `bedroom`, `bath`, `cellar`, `hall`, `generic` or `empty`, in place of the room's landmark.
- **An exit** north, east, south, west, up or down: `open`, `closed`, `locked` or `none`. Without it, an exit is a locked door when its lock refuses the player.
- **A player**: their figure, such as `elf/mage`, in place of the race and class on their sheet.

``MUDFORGE`MARKS`` marks a thing: `aggressive`, `shop`, `miniboss`, `boss` or `superboss`.

```sharp
> &MUDFORGE`DRAW Old Nan=humanoid
> &MUDFORGE`MARKS Old Nan=shop
> &MUDFORGE`DRAW Nan's Kitchen=kitchen
```

Output:
```
Old Nan/MUDFORGE`DRAW - Set.
Old Nan/MUDFORGE`MARKS - Set.
Nan's Kitchen/MUDFORGE`DRAW - Set.
```
