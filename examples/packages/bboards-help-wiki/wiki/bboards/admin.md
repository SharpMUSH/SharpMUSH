## Running the boards

Wizards use these, and so does anyone with the BBoard Admin role.

- `+bbnewgroup <name>`: make a board at the top. `+bbnewgroup <board>/<name>` makes one inside another. `+bbcreate` is the same command.
- `+bbcleargroup <board>`: remove an empty board. `+bbcleargroup/confirm <board>`, or `+bbdelete <board>=<its name>`, removes it with its posts.
- `+bbrename <board>=<new name>`: give a board another name.
- `+bbparent <board>=<board>`: move a board, with everything in it, inside another. `=top` moves it to the top.
- `+bborder <board>=up`, `=down` or `=<number>`: move a board among the boards of its category.
- `+bbcategory/create <name>` makes a category at the top, and `+bbcategory/create <board>/<name>` one inside a board.
- `+bbcategory <board>=<category>` puts a board in a category, and `+bbcategory <board>=none` takes it out.
- `+bbcategory/rename <name>=<new name>`, `+bbcategory/order <name>=<number>` and `+bbcategory/delete <name>` change a category at the top. For one inside a board, write `<board>/<name>`.
- `+bbcategory/prefix <name>=<letters>`: put letters before the numbers of a category's boards. See Numbers with a prefix.
- `+bbcategory/info <name>`: a category's boards, prefix and locks.
- `+bbinfo <board>`, or `+bbexamine <board>`: a board's settings and locks.
- `+bbconfig`: the defaults. `+bbconfig all`: every board's settings and locks. `+bbconfig all <board>` starts from one board.
- `+bbconfig <board>/<option>=<value>`: set `description`, `color`, `prefix` (letters before its number), `timeout` (days, 0 for never), `pins` (0 to `max-pins`), `comments` (1 to `max-comments`), `anonymous` (a name shown in place of the poster's) or `name`.
- `+config bboards`: the game-wide settings, for staff who change the game's configuration. `+config bboards/<setting>=<value>` changes one: `default-timeout`, `default-pins` and `default-comments` for boards that set none, `max-pins` and `max-comments` (the most `pins` and `comments` may be set to; 10 and 200 to start), `title-length` (120), `thread-page` (comments on a page of `+bbread`, 10), `cleanup-every` (how often timed-out posts are removed, a day) and `read-store` (where what each player has read is kept: `account`, the default, shared by every character on their account, or `character`, apart for each character; marks are not moved when it changes: the marks already kept the other way wait, and count again if it is changed back).

## Numbers with a prefix

A board at the top can have letters before its number, such as `MED1`. Boards with the same prefix are counted on their own, from 1, and the boards with no prefix are counted without them.

- `+bbcategory/prefix Medics=MED` numbers the boards in the category Medics `MED1`, `MED2` and so on.
- `+bbconfig <board>/prefix=CoS` gives one board a prefix. It is used in place of its category's.
- The letters can have colours: `+bbcategory/prefix Medics=[ansi(hr,MED)]`. Board lists, headers and notices then show them so.
- Leave out what follows the `=` to take a prefix away: `+bbcategory/prefix Medics=`.

A prefix is 1 to 8 letters. Type the number with it, in capitals or not: `+bbread med1` opens the first of them and `+bbread med1/3` its item 3. Boards inside a board have plain numbers, as in `MED1/2`.

## Locks

Each board has four locks, written as `@lock` would take them. `+bblock <board>=<lock>` with no kind sets the read lock.

- `+bblock <board>/read=<lock>`: who may see the board.
- `+bblock <board>/post=<lock>`: who may post. `+bbwritelock <board>=<lock>` is the same.
- `+bblock <board>/comment=<lock>`: who may comment.
- `+bblock <board>/moderate=<lock>`: who moderates it.

For example, `+bblock 5/post=role^approved` lets only approved players post on board 5. `+bbunlock 5/post` clears it, as an empty lock does: `+bblock 5/post=`. `ReadLock`, `PostLock` and `AdminLock` are other names for `read`, `post` and `moderate`.

A category can have the same four locks, set with `+bbcategory/lock <name>/<read, post, comment or moderate>=<lock>`. `+bbcategory/lock Official/post=role^staff` sets who may post on every board in Official.

On the web portal, Categories in the sidebar of the Boards page lists every category with its prefix and locks. Open one to change them.

A board with no lock of a kind takes it from its category, and then from the board it is in and that board's category. A board that sets its own lock uses that one instead of the category's.

Reading is stricter for boards inside boards: a player must also be able to read every board above.
