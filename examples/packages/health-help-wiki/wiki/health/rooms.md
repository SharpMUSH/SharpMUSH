`+health/rooms` lists the rooms with the most poses in the window, then the dead rooms: rooms older than 90 days that have had no pose in 90 days.

For each busy room: its poses, the days it had any, how many people posed there, the scenes started there when the game records scenes, and the day of its last pose.

A dead room is a candidate for tidying, not a fault: a room people pass through but do not pose in is dead here too.

For example:

`+health/rooms 90`

Output: a box titled `Rooms` with a `Busiest` table, a `Dead` table and a line counting both.
