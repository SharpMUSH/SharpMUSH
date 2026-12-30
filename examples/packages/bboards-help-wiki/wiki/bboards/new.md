## What's new

- `+bbnext`: the next post with something new, its unread text and its oldest ten new comments. Typing it again goes on from there. `+bbnext <board>` stays on one board and the boards below it. `+bbnew` is the same command.
- `+bbscan`: one line for each board with something new.
- `+bbcatchup <board>`: mark a board and the boards below it read. `+bbcatchup all` marks everything.

## Following

You follow every board you can read until you leave it.

- `+bbleave <board>`: stop following a board. It stays readable, and `+bbread/all` still lists it.
- `+bbjoin <board>`: follow it again.
- `+bbnotify <board>=off`: no notice when someone posts or comments there. It still counts as new. `+bbnotify <board>=on` turns it back on.
- `+bbnotify off`: no notices anywhere, the same as `+bboptions notify=off`. `+bbnotify on` turns them back on.
- `+bbfollow <post>`: hear about every comment on one post. `+bbunfollow <post>` stops.
