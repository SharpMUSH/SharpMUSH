![Bulletin boards logo](logo.webp)

# Bulletin boards

Bulletin boards that nest, with posts, comments and replies, pinned posts and unread tracking per reader,
using the `+bbread` and `+bbpost` commands Myrddin's board players know.

![The boards a player follows, with what is new](shots/bboards.webp)

*The boards a player follows, with what is new.*

![A post read with `+bbread 5/3`](shots/bboards-read.webp)

*A post read with `+bbread 5/3`.*

![The boards in the web portal, from `bboards-app`](shots/app-boards.webp)

*The boards in the web portal, from `bboards-app`.*

## Commands

- `+bbread` lists the boards you follow and what is new; `+bbread <board>` and `+bbread <post>` read them.
- `+bbnext` reads the next new post, and `+bblist` shows the boards as a tree.
- `+bbpost <board>/<title>=<text>` posts, and `+bbcomment <post>=<text>` comments.

The `bboards-app` package adds the boards to the web portal. `+help bboards` covers the rest.

## Add-ons

- `bboards-app`
- `bboards-config`
- `bboards-help`
