Staff who change the game's configuration set these with `+config safety`:

- `topics`: the topics `+safety/topics` suggests, split by `|`. `+config/add safety/topics=Clowns` adds one.
- `warning-detail`: the scene detail holding content warnings. `warning`, which this package adds.
- `topic-length`: the longest line or veil. 40.
- `note-length`: the longest note on a pause or skip. 200; 0 allows none.
- `signal-wait`: how long a player waits between signals. 60 seconds.

Lines and veils are kept on the Safety Store inside it. A player's own are shown only to them, and a scene owner sees only counts. Staff who can examine every object can read the store.
