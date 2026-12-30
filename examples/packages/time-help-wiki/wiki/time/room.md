A room can have an IC time of day of its own, such as a cave where it is always midnight. Set `` ICTIME `` on it to a time as `HH:MM`:

`` &ICTIME here=23:30 ``

Output: `` The Docks/ICTIME - Set. ``

`+time` then shows 23:30 to everyone in the room. The time does not move on until you change it. Rooms take `` ICTIME `` from their parent, so one parent sets the time in a whole district.

`` &ICTIME here `` clears it, and the room has the time of its parent again, or else the game's IC time. In a scene's room copy, the scene's owner sets it with `+scene/room/time 11:30pm`.

With the World map installed, maps are drawn in the light of this time. See [[+help map/light|help:world-map.map/light]].
