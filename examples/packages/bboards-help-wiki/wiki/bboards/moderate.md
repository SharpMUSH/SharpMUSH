## Moderating

Moderators of a board, and anyone holding the BBoard Moderator role, can do this on any post there:

- `+bbpin <post>`: pin a post to the top. `+bbpin <post>=<place>` moves a pin. `+bbpin <board>` lists the pins, and `+bbunpin <post>` puts a post back in date order.
- `+bbclose <post>`: no new comments. `+bbopen <post>` allows them again.
- `+bbmove <post> to <board>`: move a post and its comments.
- `+bbtimeout <post>=<days>`: remove the post that many days after its last activity. A time such as `2w` works too, rounded up to whole days. `=never` keeps it, `=default` uses the board's setting.
- `+bbedit` and `+bbremove` on anyone's post or comment.

A board's moderators are whoever passes its moderate lock: see `+help bboards/admin`.
