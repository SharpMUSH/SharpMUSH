A scene's IC date is two scene details, readable with `scene()` by anyone who can see the scene:

- `` scene(<id>,icdate) ``: the words, as the Clock's `` FORMAT`IC `` writes them.
- `` scene(<id>,icsecs) ``: the IC moment in seconds, before the calendar's years are added. It orders the timeline, and the portal's.

`` u(<Timeline>/FUN`TIMELINE`SCENES,<player>) `` gives a player's finished scenes in IC order, as the reader may see them, and `` u(<Timeline>/FUN`DATE`WRITE,<seconds>) `` writes an IC moment in words.

The Scene plugin raises an event when a scene starts (`help event scene`). This package's `` SCENE`STATUS`TIMELINE `` on the event handler is how a scene is dated then.
