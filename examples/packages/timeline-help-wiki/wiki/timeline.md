`+timeline` lists a character's finished scenes in the order they happen in the game's IC calendar, earliest first, with each scene's IC date and where it was played.

- `+timeline` shows yours.
- `+timeline <name>` shows another character's: the scenes you can see. A private scene shows only to the people in it.
- `+timeline/2 [<name>]` shows the second page, and so on. Each page but the last ends with the command for the next.

A scene's title is a link: a client that can click opens its card, as `+scene <id>` does. The portal shows the same list on a character's scenes page, under Timeline.

For example:

`+timeline`

Output: a table of IC dates, scene titles and rooms, under the title `Timeline: <your name>`.

A scene is placed by its IC date, which it gets when it starts: see `+help scene date`. A flashback dated in the past sits among the scenes of that time, however long after them it was played. Scenes with no IC date come last, marked `not dated`.

## Settings

`+config timeline/stamp`: `yes`, as shipped, gives a scene the IC date when it starts. `+config timeline/stamp=no` leaves every scene undated until its owner dates it. A page holds as many scenes as fit your screen.

The IC calendar itself, its start, its speed, its months and how a date is written, is the time package's: see `+help time ic`.

**Subtopics:** [[code|help:timeline.timeline_code]]
