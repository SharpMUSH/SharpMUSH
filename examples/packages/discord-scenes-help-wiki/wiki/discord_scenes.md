A scene scheduled with `+scene/schedule` shows in the Discord server's Events tab, where members can mark themselves interested. The game keeps the event in step:

- `+scene/reschedule` moves it, and `+scene/title` renames it.
- `+scene/start` shows it as happening now.
- `+scene/finish` ends it, and `+scene/cancel` cancels it.
- A scene paused with a new time is a new event at that time. One paused without a time is taken down until it has one.

The event's name is the scene's title, its description the scene's summary, and its place the scene's page on the game's website, or the game's name and the scene's room when the game has no website address (`mud_url`).

For example:

`+scene/schedule +1d/Harbour Night=An evening by the docks`

Output: the scene is scheduled as usual, and Harbour Night appears in the Discord server's Events tab a day from now.

Only scenes anyone may watch are published. A scene that is made members-only is taken down.

## Settings

- `+config discord-scenes/publish`: `yes`, as shipped, publishes scheduled scenes. `no` stops; events already published stay until their scenes finish.
- `+config discord-scenes/private`: `no`, as shipped. `yes` publishes members-only scenes too, and everyone in the Discord server sees their titles and times.
- `+config discord-scenes/length`: how long an event lasts from its start, `3h` as shipped. Discord needs an end; a scene that runs longer is ended when it finishes.

The bot needs the Create Events permission in the server. The package's Discord Scenes object publishes the events, and holds the Discord Admin role to do it. `@discord/event` lists what the game has published (`help @discord events`).

**See also:** [[scene schedule|help:scene.scene_schedule]] · [[discord channels|help:discord-channels.discord_channels]]
