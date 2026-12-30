If you control a map, the World map shows **Edit map**. While you edit, nothing reaches the game; the map shows what it will look like once your changes run.

- Choose a room you control to rename or describe it, set its place or size, give it a sign, dig a room above or below it, or take it off the map.
- Its exits are listed with it: rename or destroy one you control, or open a way to another room on the map.
- Choose an empty cell next to a room (a spot on a picture map) to dig a room there, joined to the room straight beside it by an exit and, if you like, an exit back. The exit names follow the direction: `East;e` there and `West;w` back.
- Add a room that this map's exits lead to and that is on no map, or a room by its dbref.
- On a grid, name the level on show (``MAP`LEVEL`<n>``).

**Review and apply** lists each change as the commands it runs, and counts the rooms and exits it builds against your quota. **Apply** runs them as you, with your permissions, one by one, and checks each. The first that fails stops the rest, and the list says which changes ran.

On the Isle, a picture map, digging a Tar shed at a spot joined to the Ford runs:

```
@dig Tar shed
@chzone #115=Isle
&MAP`POS`X #115=380
&MAP`POS`Y #115=520
@open Tar lane;tar=#115,Ford path;fp,#73
```

Output:
```
Tar shed created with room number 115.
Zone changed.
Tar shed/MAP`POS`X - Set.
Tar shed/MAP`POS`Y - Set.
Opened exit #116
Trying to link...
Linked exit #116 to #115
Opened exit #117
Trying to link...
Linked exit #117 to #73
```
