# Changelog

SharpMUSH's releases, newest first. Each GitHub Release tagged `vX.Y.Z` publishes the Docker images and must have a section here.

Two version numbers matter:

- **The engine version** is the release: what `version()`, `numversion()`, `@version`, MSSP's `CODEBASE` and a package's `requires_server` see. The `vX.Y.Z` tag sets it. A patch number (the last one) only fixes
  things. New features, changed behaviour and a new world format each need a new minor number (the middle one).
- **The plugin contract version** belongs to the `SharpMUSH.Library` and `SharpMUSH.Implementation.Generated` NuGet packages, which C# plugins build against, and is checked against a plugin package's `binaries.min_server_version`. It changes only when that contract does, and is released with a `plugin-nuget/vX.Y.Z` tag.

## [Unreleased]

### Added

- A role can set a pattern of custom permissions: `@role/allow <role>=group.*` covers every custom permission whose name
  starts with `group.`, those defined later included. The portal's role editor has a field for it. See
  `help @role patterns`.
- A package can allow a pattern of its permissions on a role the game has, under `grants:` (package format 1.37).

### Changed

- The `groups` package allows `group.*` on the wizard role, so wizards have every group's permissions without the role
  `groups-wizards`, which the update removes (`groups` 1.8.0). Someone who is allowed `game.wizard` by another role or by
  an override is given group permissions with `@role/allow <role>=softcode.groups.admin group.*`.
- Every Docker Compose setup has the update agent, with nothing to set, so an administrator can update the game from the
  portal (Admin > Server > Updates). `SHARPMUSH_UPDATE_AGENT=0` in `.env` leaves it out. A setup that uses
  `docker-compose.update-agent.yml` keeps working.
- An update from the portal that replaces the game server copies the world first. If the copy fails, nothing is updated.
  The two newest of these copies stay in `pre-update/` under the backup path, apart from the scheduled ones, and
  `@backup/list` shows them. `SHARPMUSH_BACKUP_UPDATE_KEEP` sets how many stay, and `0` turns the copies off.
- A new game server also copies the world before it converts it to a newer format, when it was installed some other way,
  such as by Watchtower. If that copy fails, the log says so and the game starts.
- The Updates panel lists the update agent too, and shows the command that replaces it when a newer one is out. A game
  server now works with agents newer than itself, and says when one is too old.
- A release publishes a new renderer, socket server, edge or update agent image only when something in it changed.
  Otherwise it gives the image of the release before the new version's tags. This starts with the release after this one.
- An update from the portal leaves a part alone when its newest image is the one it runs, so an unchanged socket server no
  longer disconnects everyone. Players who were warned are told that they stay connected.
- A game that follows releases updates only when an administrator asks. `SHARPMUSH_WATCHTOWER=1` in `.env` makes Watchtower
  install new versions of the game server and the renderer by itself, and `docker-compose.prod.yml` has that choice too. It
  is on for games on `dev`. A one-click game that follows releases switches to this when the installer runs again;
  `sharpmush-configure` asks whether to keep automatic updates.
- With `docker-compose.cloudflare.yml` on `latest` or a release, set `SHARPMUSH_WATCHTOWER=0` to turn automatic updates off.
- A one-click server fetches new images at boot only when Watchtower is on.
- A package file that gives the same key twice in one block is refused, with the line of the second one. Before, the
  server kept the last value and dropped the others without saying so. The package tool and the package validator refuse
  it too.
- For developers: the World map page's state and editing rules are in plain C# classes (`WorldMapState` and the classes it
  holds), which tests can use without drawing the page. The page looks and works as before.
- For developers: reading World maps and drawing them with tile sets is in a project of its own, `SharpMUSH.Maps`, which builds
  on the engine. The engine's map functions ask for maps through `IGameMaps`. Maps look and work as before.
- Package repositories are kept beside the world, so a game downloads them once and not after every update. The server
  fetches the releases and the branch in use, not every branch: 89 MB in place of 202 MB for the official library.
  `SHARPMUSH_PACKAGE_CLONES_PATH` names another folder.
- One attribute writes the out-of-character line, for `ooc`, for the portal and for `+scene/recall`: ``OOC`LINE`` on the
  Scene Logger, which gets the mark, scene number, colour, name and words apart (`help ooc format`). It takes the place of
  the settings `scene/ooc-mark`, `scene/ooc-scene-mark`, `scene/ooc-says`, `colors/ooc-number` and `colors/ooc-names`. A
  game that set them sees the line the game comes with until it writes its own (`scene` 1.42.0, `colors` 1.4.0).
- An out-of-character line sent from a scene's page on the portal looks the same in the room as one typed with `ooc`. It
  was all grey, with the names underlined.
- The colour of `<OOC>` (`+color/ooc`, `+config colors/ooc`) comes from the new package `colors-scene`, which installs by
  itself where `colors` and `scene` are. Another package can give the colour through the new slot `scene/ooc-tone`.
- Plugin contract 4.4.0: `ICommunicationService.FramedSpeechAsync` can write a line for each player who hears it.
- Each bundled package's own files say when a game gets it, and the server's list is written from them, so adding or updating
  a package no longer means editing three lists. Which packages a game gets is unchanged.

### Fixed

- Theme packages get checks that other packages already had: one whose dependencies lead back to itself is refused, and a
  problem deleting its old history no longer undoes the install. Every package keeps its current version in its history,
  even when asked to keep none.
- The portal's update no longer replaces a game built from source with an older published version.

## [1.4.2] - 2026-12-31

The world stays at format 6, the same as in 1.4.0 and 1.4.1.

New in this release: the game's own look for out-of-character lines, Traefik in place of Caddy, a website behind
Cloudflare's proxy, and newer versions of the packages that come with SharpMUSH between releases.

### Added

- Traefik can serve the website in place of Caddy: `docker-compose.traefik.yml` after `docker-compose.prod.yml`. Caddy
  stays the default.
- `SHARPMUSH_WEB_EDGE=cloudflare` in `.env` is for a website behind Cloudflare's proxy (the orange cloud), with Caddy or
  Traefik. The server uses a Cloudflare origin certificate, and the game sees each visitor's own address instead of
  Cloudflare's.
- The nightly backup takes the key pair of an S3 service (Amazon S3, Cloudflare R2, DigitalOcean Spaces) from `.env`:
  `AWS_ACCESS_KEY_ID` and `AWS_SECRET_ACCESS_KEY`.
- `+config colors/ooc-number` gives the scene's number in `<OOC · 12>` a colour of its own when OOC has a colour,
  and `+config colors/ooc-names=no` leaves names and quoted words in out-of-character lines plain (`colors` 1.2.0).
- "Check for updates" on the Packages page also finds newer versions of the packages that come with SharpMUSH, when one
  is published for the release a game runs. An administrator reviews and applies them as usual.
  `SHARPMUSH_BUNDLED_UPDATES_URL=false` turns the look off.
- A game can write out-of-character lines its own way. `+config scene/ooc-mark` and `scene/ooc-scene-mark` set what stands
  before them, such as `-<OOC>-` and `-<OOC: 12>-`, and `+config scene/ooc-says=yes` writes `Ann says, "Hello."` in place of
  `Ann: Hello.` (`scene` 1.41.0, `colors` 1.3.0).

### Changed

- With `+color/ooc` or `+config colors/ooc`, the marks around the word OOC are grey, and only the word has the colour.

### Fixed

- A telnet client that shows no pictures gets the address of a picture once. A picture with a long description, such as a
  room's, had its address on every line that the description would have taken.
- The backup and restore commands in `deploy/README.md` run as written. They named `restic` once too often, which stopped
  a restore after the game had been stopped.
- The Packages page no longer warns that a release tag moved, or withholds the update, for a package that was installed
  from a repository's branch and has the same files as its release.
- Players can colour their own names with `@moniker`. Only wizards could, and everybody else was told "Moniker set." and
  kept a plain name. A moniker without a colour is refused, as in PennMUSH.
- On a game imported from RhostMUSH, `@ansiname me=<coloured name>` sets the coloured name itself instead of storing the
  code it was typed with.
- On Play, the "Who is online" button in the Here card is no longer cut off in a window about 1300 pixels wide or narrower.

## [1.4.1] - 2026-12-31

The world stays at format 6, the same as in 1.4.0.

New in this release: a calendar for the scene schedule that shows when players are free, a web page for `+avail`, letters
before bulletin board numbers, the game's own colours for names and speech, and tables that fill the width of the screen.

Two things change by themselves when a game updates. Public `+alts` lists show only approved characters and staff, so a
game that doesn't approve characters should set `+config alts/show-lock=#true`. New characters start in the room that
`player_start` names, not the one that `default_home` names. Both are described below.

### Added

- A landmark in a tile set may be up to 10 tiles wide and 18 high, for a tower or a mountain that rises over the places
  behind it. Other pictures that stand on a place stay at most 4 tiles wide and 5 high.
- The account page can leave a character out of the character switcher and the lists on Play and in the client: the eye
  beside it hides it, and shows it again. The character stays on the account and on that page.
- `+config alts/show-lock` is a lock that says which characters the public lists of `+alts` show: approved characters and
  staff by default (new bundled package `alts-config`, `alts` 1.9.0). A character it leaves out is marked `not shown` for its
  owner and staff. `#true` shows every character, as before.
- A bulletin board's number can start with letters, such as `CoS1` or `MED4`. `+bbcategory/prefix <category>=<letters>` numbers
  a category's boards that way, from 1, and `+bbconfig <board>/prefix=<letters>` sets one board's. The website's
  Categories page has the prefix too. The letters can have colours, which every number that starts with them shows
  (`bboards` 1.21.1). The boards of a group with an abbreviation start with it, in its colours, when the
  group gets its first board or a new abbreviation (`groups-bboards` 1.1.1, `groups` 1.7.1 with the slot
  `groups/on-abbreviation`).
- `+config scene/edit-changes=yes`: the message about an edited pose shows the text before and after the edit, as in
  `Pose 34 edited: "teh" to "the".`, to its editor and to those told about it. Undo, redo and the website's Edit show it too
  (`scene` 1.40.0). It is off by default.
- `grid()`, `datatable()`, `ldatatable()` and `datacolumns()` take `"fill":false`, for columns only as wide as their text.
- `@dig/quiet` and `@open/quiet` say nothing unless something goes wrong.
- `+config who-where/who-columns` chooses the columns of `+who`, their order and headings, and packages can add their own
  (`who-where` 1.13.0). The new bundled package `groups-who` adds a column with each player's groups, whose heading is
  `+config groups/who-heading`.
- `+config colors/me`, `colors/speaker`, `colors/others`, `colors/quotes` and `colors/ooc` set the game's own colours for
  names, speech and out-of-character lines (new bundled package `colors-config`). A player's `+colors` choice comes first,
  `default` goes back to the game's, and `+colors/ooc` colours the `<OOC>` mark (`colors` 1.1.0).
- `+config scene/join-by-posing=yes`: a player who poses in the room of a running scene joins it, and is told so. It is
  off by default. `+scene/deactivate` still stops the recording of one's own poses (`scene` 1.35.0).
- `+bb <text>` adds a line to an open draft when it names no board, as in Myrddin's boards. `+bbedit body=<old>/<new>`
  is the same as `text=`, and `+bbedit title=<title>` retitles the draft (`bboards` 1.19.0).
- A theme can draw boxes without sides, with `"look":{"side":""}`, and give table headings a colour of their own, with
  `"colors":{"heading":2}` (`help layout themes`).
- `dateparse()`, and so `+scene/schedule`, reads a date with the year last, such as `Jan 20 19:00 2027`.
- The website's schedule page switches between a list and a calendar. The calendar shows five weeks from this one with
  every day in them, so days without a scene stand out, and each coming day has a button that schedules a scene on it.
- The website's form that schedules a scene shows when players are free, from the times they set with `+avail`: a week
  of hours, each with how many of the invited players, or of everyone, can play a whole scene from then. Choosing an
  hour sets the scene's time (`scene-availability` 2.2.0, `+config avail/form-players` and `avail/form-days`). Packages
  can answer it through the new slot `scene/free-times` (`scene` 1.39.0).
- `+avail` has a web app, the new bundled package `availability-app`: your week, your times with buttons that remove one
  or leave out its next date, a form that adds more, and another player's week. It shows under the scene schedule and at
  `/apps/availability` (`availability` 1.10.0). A package puts its own app there with `scope: schedule`.

### Changed

- `+lore` headings and the bold names of `+config scene/name-marks=bold` are drawn with `tone(strong)`, so a theme decides
  how they look (`lore` 1.0.4, `scene` 1.39.0).
- `+scene <id>` tells the scene's owner and staff how to add a pitch while it has none, and others that there is no pitch
  yet, instead of `-` (`scene` 1.37.0).
- The line over a pose names the player beside the name they pose under, as in `Ann (as The Harbor)`. In `+scene/last`,
  `+scene/recall` and `+scene/log` it also has the pose's time, on the right (`scene` 1.37.0).
- `ooc <text>` in a running scene shows the scene's number, as in `<OOC · 12> Ann: hello`, as `+scene/ooc` does.
- `+group <group>` lists the members in a table with their rank, title and idle time (`groups` 1.6.1).
- Tables and grids take the whole width by default: `grid()`, `datatable()`, `ldatatable()`, `datacolumns()` and the
  server's own listings share the spare width between their columns.
- `+staff` shows each person's duty text, and a coloured badge beside the name: green for on duty, yellow for off duty and
  red for offline (`staff` 1.2.1).
- `+config scene/private-scenes=no` turns private scenes off: `+scene/private` and `+scene/schedule/private` refuse, and
  the portal's scene forms have no choice for them. It is on unless staff change it, and a scene that is private already
  stays so until its owner makes it public (`scene` 1.38.0).
- `+scene <id>` has a Privacy line in place of Watchers: Public, or who a private scene is for and from when (`scene`
  1.38.0).
- Screens name only the commands their reader may use. `+group`, `+group/roles` and `+group/settings` show how to change
  a group to those with its manage permission (`groups` 1.6.2), `+config` shows how to change a setting to those who may
  (`plus-config` 1.7.3, `bboards-config` 1.2.1), `+info` no longer offers to write a file staff keep (`info` 1.10.3), and
  the command palette offers "Post to a board" to those who may post on one (`bboards` 1.20.1).
- A notice of a new board post starts with the `BBS` mark, and links to the board and the post (`bboards` 1.20.0).
- `+scene/last` and `+scene/recall` name the scene once, above its poses, instead of on each line (`scene` 1.36.0).
- `+scene/upcoming` counts paused scenes apart from those to come, and only counts the ones that have been quiet for
  longer than it looks ahead. `+scenes all` lists them.
- The bundled packages' softcode puts text that has commas in `{ }`, where it had a `%,` or `\,` for each comma. Their
  commands print the same text. The softcode skill explains when braces work and when `%,` is still needed.
- A group's abbreviation may have up to 6 letters, and keeps its colours and capitals, so a list shows `(ASCAP)` in green
  (`groups` 1.4.0).

### Fixed

- `+approve` and `+unapprove` name a character who never sent in an application, instead of showing a dash (`chargen` 2.14.3).
- Updating a package keeps the names the game gave its objects. An update of `jobs` changed renamed ticket buckets back
  to the package's names, so `+ticket/create` no longer found them. The package's new name is used only for an object
  the game has not renamed. The first update after this one keeps every name as it is.
- A large package can be updated. The update of `bboards` was refused with "Review exceeds the size limit".
- A name somebody coloured with `@ansiname` on RhostMUSH keeps its colours after an import. The codes were stored as an
  `ansi()` call, which `@moniker` shows as nothing. Groups draw their leaders and members in these colours (`groups`).
- A new board post or comment is announced in parts, fifty readers at a time. With a few hundred players online it ran
  past the limit for one command, and nobody heard of it (`bboards` 1.20.0).
- `dateparse()`, and with it `+scene/schedule`, knows time zones whose names have no slash, such as `EST5EDT`, `GMT` and `Singapore`.
  Players with one of them, common after an import from RhostMUSH, could not schedule a scene.
- A scene's card counts each player's poses without their out-of-character talk and radio lines (`scene` 1.35.0).
  `sceneposes()` takes the pose types to list as its fourth argument.
- A scene that has only out-of-character lines in it can be cancelled by its owner, also while it runs. `+scene/leave` takes a player who
  only talked out of character off the cast (`scene` 1.35.0).
- `+scene/set` no longer ends its answer with two full stops when the text ends in one (`scene` 1.35.0).
- When staff decide a character application, its ticket names them instead of "Someone" (`chargen-jobs` 1.2.2). A
  ticket another package writes on names that package's object (`jobs` 1.26.3).
- `+group <group>` shows what a group's wiki page says as the group's description. It printed the whole wiki page above the
  group, with the page's header, and then said "Described on its wiki page".
- A RhostMUSH database with purged objects in it can be imported. The import stopped at each of their empty numbers.
- A new character starts in the room `player_start` names, and has its home there, as in PennMUSH. The login screen, the portal
  and `@pcreate` put it in `default_home`.
- Packages that need each other can be installed from the portal in one go. A system's `+help` topics and wiki pages were
  refused when the system was queued with them.
- The list of channels and feeds is only made for players on the portal or a GMCP client (`comm-feed` 1.6.1). It was also
  made for everyone else and then thrown away, so with many plain telnet players online, a change to a radio frequency
  held up the game's queue.

## [1.4.0] - 2026-12-30

This release moves the world to format 6. The server upgrades the world by itself the first time it starts on 1.4.0,
and servers older than 1.4.0 can't open it after that. The new format lets an attribute store object IDs only
(`@attribute/objids`), so a list of objects never keeps one that has been destroyed.

Also new: guilds and factions with `+group`, Discord channels that a lock or a group opens, `+help` topics on the wiki,
colours for the names you see, a pose order with summaries in scenes, and a Characters page that can be browsed by group
or theme.

Two things may need a look after updating. Softcode on a player's object can no longer read the roles of characters that
player does not control. A game that has the separate `summary` package should uninstall it, because `+summary` is now
part of the Scene System. Both are described below.

### Added

#### Groups and the Characters page

- `+group`, for guilds, factions, crews and clubs: groups with ranks, titles, invitations and applications, subgroups,
  and chat channels only their members can join, or a player a moderator lets in with `+group/allow`. The heads of a
  group run every group below it. The leader gives permissions, such as inviting, to members by name, to all of them, or
  with an OOC role such as Moderator. A group can have a logo beside its description, for clients that draw pictures.
  Each group is a role and has permissions of its own, so any lock can ask for them. Wizards have every permission of
  every group. The `groups` package is bundled and not installed by default; `groups-bboards` adds bulletin boards for
  members only, listed under the group's name.
- A group's description is kept on a wiki page: `+group/set <group>/description=<text>` makes a page named after the
  group, or writes to the page it has, and `+group/set <group>/wiki=<page>`, or `<page>#<heading>`, links one that
  exists. `+group <group>` shows the page, and the group's card on the Characters page shows its opening paragraph; both
  link to it. Only those who can read the page on the wiki see either. `+config groups/descriptions=group` keeps
  descriptions on the group instead.
- The portal's Characters page can show characters by group: a card for each group, with its logo and description, opens
  its members by rank. Install the `groups-profile` package and set `+config groups/page=yes`. It is off until then.
  Hidden groups and private member lists stay hidden from those who can't see them with `+group`.
- The portal's Characters page can show characters by theme or another census dimension staff choose. Each value is a
  card that opens its characters. Values of different dimensions can be combined, such as a theme and where the
  characters live, and the page's address can be shared. Install the `census-profile` package and turn on a dimension's
  `page` setting, such as `+config census/dimensions/theme/page=yes`. No dimension is on until staff turn it on. A
  visitor sees only the dimensions and values `+census` shows everyone.
- Staff can take a value off `+census` with `+census/unlist theme=Marvel` and put it back with `+census/list`. Counts
  and wildcard filters leave the characters who hold it out and say how many. An exact filter still finds them, and
  `+census/unlisted theme` shows what is unlisted. A dimension can also leave new values out until staff list them.
- The Characters page sorts by name, newest or who is online when a package has added a way to arrange it.

#### Discord

- A lock can decide who sees a linked Discord channel: `@discord/restrict <channel id>=<lock>`, `@discord/link <channel
  id>=<lock>`, or "Who sees it" on the portal's Discord page. Discord members see the channel while one of their
  characters passes the lock, and nothing is posted there until it is hidden from everyone else.
- The bot can create Discord channels in a category staff choose, and delete the ones it created: `@discord/category`,
  `@discord/create <name>[=<lock>]` and `@discord/delete <channel id>=<name>`, or "New channels" on the portal's Discord
  page. A channel created with a lock is hidden from the start. The bot needs the Manage Channels permission.
- A game channel joined to a Discord channel decides who sees it there. When the game channel is for staff only, or has
  a join or see lock, only players who may join it see the Discord channel, and changing the lock changes who sees it.
  `+discord/channel <channel>=new` has the bot create the Discord channel, `/open` shows one to every linked member,
  `/follow` goes back, and `/delete` deletes one the bot created. Packages can make other things linkable with the
  `discord-channels/sources` slot. A channel linked earlier with `+discord/channel/confirm` stays open to every linked
  member until staff use `/follow`.
- `+group/discordchannel <group>=<channel>` makes a group's channel together with a Discord channel for it that only the
  group's members see. The `groups-discord` package is bundled and not installed by default.
- Only admins, who hold `discord.admin`, change the Discord channels of game channels and groups. `+config
  discord-channels/manage-lock` is a lock that says who else may, with the bundled `discord-channels-config` package.
  Owning the game channel is no longer enough by itself.

#### Playing and staffing

- `+app/approve <name>` approves a character whether or not they have an application, and `+app/unapprove <name>` takes
  the approval back. `+approve` and `+unapprove` are aliases of them. Both take a message, record who decided and when,
  and tell the character and the other reviewers. The character applications page in the portal has the same: **Approve
  a character** in its sidebar, and **Take approval back** on an approved character. They are part of the `chargen`
  package. A character who has the approved role from `@role/assign`, an import, or from before `chargen` was installed
  counts as approved, and is in `+apps/decided` too.
- A game can limit how many approved characters one account has: `+config chargen/account-cap=<number>`. At the limit,
  the account's other characters cannot be submitted or approved. It is off by default.
- When the game refuses to give or take the approved role, `+app/approve`, `+app/unapprove` and the portal say why: a
  missing permission, a character or role ranked too high, a guarded role, or an account that holds the role. The
  reviewers are told when a character on the waitlist is refused it.
- `+color`, for the colours a player sees names in: choose a colour for one person, for your own name, for whoever is
  speaking, for everyone else, and for quoted words, in what people around you say, pose and emit. Colours are picked by
  name, such as `green` or `primary`, and are drawn from your own theme. They change your screen only, and every
  character on your account shares them. `+color/aliases` gives a character other names to colour, such as a nickname.
  The `colors` package is bundled and not installed by default.
- `@hearformat`: code of yours that decides how a line somebody says, poses or emits looks on your own screen. It gets
  the line, its type and who sent it. Other people see the line unchanged. Set on the Ancestor Player, it applies to
  every player without one of their own.
- `+event` is the same command as `+scene`, with every switch, and both take a plural: `+events/join` does what
  `+scene/join` does. A switch that names a thing takes a plural too, such as `+scene/invites` and `+scene/tags`.
  `+scenes` and `+events` alone still list what is scheduled, and `+scene` says how many scenes are.
- `+scene/list <name>` and `+scene/old <name>` list one character's scenes, running or finished.
- `+pot`, the pose order of a scene, also works for someone in the room who has not joined, and lists the others in the
  room. `+pot/observe` takes you out of the order until your next pose. `+pot/gm` marks a GM pose and shows who has
  posed since. `+pot/brief` leaves the summaries out.
- `+summary` is part of the Scene System now, and `+pot` shows its line beside your name until your next pose or the end
  of the scene. It is never in the scene's log. Its length limit is `+config scene/summary-length`, and its slot is
  `scene/summary`. The separate `summary` package is no longer bundled. If your game has it, uninstall `summary-help`
  and `summary-config`, then `summary`; until then its own `+summary` answers, and `+pot` does not show the line.
- `+scene/last` shows everyone's last pose in a scene, or one character's with `+scene/last <name>`. `+scene/with
  <name>` lists the scenes you and that character were both in.
- Staff can add kinds of file that work as `+info` files do, each with a command of its own, such as `+spell`: add one
  to `+config info/kinds`. A kind can give each file a number that staff set, and can leave its files to staff once a
  character is approved. Packages can add kinds too, and their files can belong to something other than a character,
  such as a room.
- `+info` and `+pinfo` files can have a summary (`/summary`), which the list shows, and a place in the list (`/order`,
  `/reorder`). `/all` reads every file at once, and staff lock or unlock all of a character's files with `/lockall` and
  `/unlockall`.
- `+watch/accadd` has every character on your account watch someone. The person watched sees only the name of the
  character who added them.
- `+watch/optout` stops anyone watching you: they can't add you, hear when you connect or leave, or see when you were
  last on. `+watch/accoptout` does it for your whole account. Staff can turn on `+config watch/optin` so that nobody can
  be watched until they opt in.
- `+watch/alts <name>` watches someone and the alts on their public `+alts` list. The `watch-alts` package adds it where
  `watch` and `alts` are both installed.
- `+alts/group` splits your characters into numbered groups. Someone who asks about one of them sees only the others in
  the same group, and isn't told there are more.
- Players can be told who reads their `+finger` or `+oocfinger`. Staff allow it with `+config finger/notify=yes`, and
  each player turns it on with `+finger/notify on` or on the portal's Game preferences page. `+finger/silent` reads a
  profile without telling its player. The start of a switch is enough, such as `+finger/f` for `+finger/fields`.
- `+job`, `+bucket` and `+bb` take more names for what they do: `+job/staffcomment`, `/finished` and `/pending`,
  `+bbcreate`, `+bbdelete`, `+bbrename`, `+bbexamine` and `+bbunlock`, and `PostLock` and `AdminLock` for a board's or a
  bucket's locks (`ReadLock` for a board's). `+job/unassign` takes one person off a job, `+bucket/grant` and
  `+bucket/revoke` give and take a bucket's role, `+bucket/describe` sets its description, `+bucket/unlock` clears a
  lock, and `+job/due` reads `8d 5h`.
- `+job/finished`, `/old`, `/pending` and `/list` with a job's number show that job.
- `+bbtimeout` takes a time such as `2w` or `30d`, and `-1` for never. `+bboptions <board>/<option>=<value>` sets a
  board's option, as `+bbconfig` does.
- `+who/conn` lists the longest connected first, and `+config who-where/who-order` takes `conn`. `+help/rename` changes
  the name of one of a game's own help topics, and `+help/add` is another name for `+help/write`.
- `+help/delete <topic>=<topic>` deletes a topic when the two names are the same.
- `+jobs`, `+job` and `+buckets` can be clicked in clients that draw links. A job's number reads it, a bucket's name
  lists its jobs, and a job's title has a menu: staff find Claim, Watch, Put on hold, Reopen and the like there,
  whichever the job can take at that moment. Staff tick a checklist step by clicking its box.
- A package can list its system's feeds on the Play page in a section of their own, used as channels are: unread counts,
  history, who is listening, a box to talk in with the title or alterego you speak under above it, and a list to join,
  leave and gag them from. Channel groups can hold them beside channels, and the switch that hides channel messages from
  the main output hides theirs too. The `radio-play` package does this for `+radio`. The bundled `comm-feed` package has
  a slot for it, `comm-feed/sources`; see `help @feed play`.

#### Wiki and help

- `+help` can show wiki pages. Install the `plus-help-wiki` package, then the wiki package of each system whose topics
  you want on the wiki, such as `jobs-help-wiki`. Every bundled system with topics in `+help` has one. The pages are in
  the wiki category "+help files", where staff edit them and players read them. `+help/write` makes a page, and a
  subtopic is a subpage. `+config help/wiki=no` goes back to the built-in topics, and `+config/add help/builtin=jobs`
  does so for one system.
- A wiki page can have subpages. `Help:House Rules/Pets` is below `Help:House Rules`: the page above lists it, it links
  back up, and both show only the pages the reader may open. This works for every page, on the portal and in `@wiki`,
  and `wiki(<page>, subpages)` and `wiki(<page>, above)` return the same pages. Packages can bring them (package format
  1.36).
- A wiki page, category or namespace can require a lock, written as `@lock` takes it: `@wiki/require staff_notes=read
  role^storyteller|flag^wizard`. The permissions form on the wiki takes one too, and `wiki(<page>, lock)` returns what a
  page requires of its readers. `+help/restrict` puts any lock on a topic's page and on the pages of its subtopics. The
  staff topics of Jobs and `+help` are pages only staff can read.
- `/quiet` leaves out the "done" line of `@wiki/edit`, `/append`, `/delete` and `/require` too.
- Help topics on the wiki link to each other, and the same links work in `+help`. Text saved with `+help/write` links to
  a topic wherever it says `` `+help <topic>` ``, and `+help` makes that text a link in built-in topics too.
- On the portal, a wiki category's page lists its subcategories first, each with a line about it and its number of
  pages, then the pages in none of them. "+help files" shows a card for each system, then the game's own topics. Pages
  without pictures are listed one to a line with the start of their text.

#### World maps

- The Map card on the Play page has a button that brings the view back to your character. It also returns to the level
  your character is on.
- World maps show "Loading the map…" in a corner while their places and pictures are being read, in the flat, 3D and
  2.5D views and on the Map card. The map can be moved, zoomed and clicked meanwhile.

#### Softcode and packages

- `@attribute/objids <attribute>` makes an attribute store object IDs only. Dbrefs are stored as objids, any other word
  is refused, and an object that is destroyed is removed from every list that holds it, so reading the list only gives
  objects that exist. Packages can set it with `objids: true` (package format 1.35). See `help @attribute objids`. The
  world's format becomes 6: an older server cannot open a world that this one has opened.
- `json_get(<json>, <pointer>, <register>, ...)` reads several values from one piece of JSON and puts each in a
  register. See `help json_get()`.
- `json_merge(<json>, <json>, ...)` makes one JSON object with the members of several. See `help json_merge()`.
- In `json_fill()`, a `?` after a pointer, as in `/hint?`, leaves that member out when its value is empty.
- `@respond/cache <seconds>` keeps the response of a softcode web page in the server's memory. Everyone who asks for the
  same address gets it until the time has passed, and the softcode does not run.
- `renderplayers()` can also look for names kept in an attribute of each player, such as nicknames, with the option
  `names=<attribute>`.
- `wikiaccess(<page>, <action>, #-1)` answers for a visitor to the web wiki who isn't signed in.
- `max_wizard_attribute_value_length`, an `@config` option: attributes on objects owned by a wizard can hold up to 2 MB.
  Everyone else's keep the 64 KB limit of `max_attribute_value_length`.
- A feed tap is told which object's code sent the line, as `%<executor>`, so a system can skip the lines it sent itself.
- `+config` has a `lock` type, for a setting that holds a lock. It refuses one the game can't read, and keeps the
  players in it by dbref.
- A package can name the Ancestor Player as `{{$ancestor_player}}`.
- A package's wiki pages can show up to 100 pictures. The limit was 50. The size limits are the same: 4 MB for each
  picture and 32 MB in all.
- A package's wiki pages can be listed in the collection of a package it depends on, with `wiki_collection` in its
  manifest (package format 1.36).
- Packages can add their own ways to arrange the Characters page through the `character-views` slot of
  `profile-handler`, which its README describes.
- Event `` PLAYER`FEEDS ``: a connected player joined, left, gagged or ungagged a feed, or one they are on was renamed
  or deleted.

### Changed

#### Playing and staffing

- Which roles a character holds is no longer public. `roles()`, `hasrole()`, `permission()`, `isapproved()` and
  `@role/player` answer only about yourself, what you control and, for staff, everyone. An object may ask what its owner
  may, so staff's globals and doors work as before. An object that belongs to a player gets `#-1 PERMISSION DENIED`
  about anyone else. `testlock()`, `elock()` and `lockfilter()` refuse `role^` and `perm^` keys in the same way. A lock
  with such a key still works for whoever tries it. See `help roles seeing`.
- The Wizard and Royalty roles can review character applications. Before, only players with the Application Reviewer
  role could. To take it away again: `@role/clear wizard=softcode.chargen.review`.
- Wizards can use the staff commands of every bundled package without being given a role first. New for them are those
  of achievements, bulletin boards, `+finger`, `+info`, relationships, the roster, `+status` and the Discord link. On a
  game with RhostMUSH's staff levels, immortals can too. To take one away again: `@role/clear
  wizard=softcode.roster.manage`.
- `+job/create <bucket>/<title>=<text>` files a job for anyone who may file in that bucket, as `+request` does. Before,
  only staff who work the bucket could. `+job/new` with a bucket, title and text does the same (`jobs` 1.25.0).
- Pictures and other files attached to Discord messages keep opening in the game for as long as they are on Discord. The
  line holds an address on the game's website (`mud_url`), which forwards to a new Discord link each time. Discord's own
  links, which lines held before, stop working after a day; lines already in recall keep those.
- `+scene/types` and `+scene/type <type>` need the `layout.admin` permission. `+scene/hide` alone lists the pose types
  for everyone.
- Scene lists no longer show `[open]` beside every title. A scene that has not ended shows `[invite]` or its player
  limit.
- A category of bulletin boards has read, post, comment and moderate locks of its own, set with `+bbcategory/lock`. They
  count for its boards that set none. `+bbcategory/info` shows them. In the portal, board admins set them on the
  Category locks page.
- `+bbread` starts a table for each category of boards, with the category's name at its head.
- The bulletin boards package answers other packages: they can make a board, find one, set its locks and list it under a
  heading of their own.
- The bulletin boards, jobs, descriptions, relationships and notifications packages keep the fixed JSON of their portal
  pages in separate attributes that are never evaluated, instead of inside their code. The pages are unchanged.
- On the Play page, a room with more than six exits lists them one to a line, each with a small picture, its name and
  where it leads. The phone's list of exits keeps its size.
- Moving the pointer quickly over the exits on the Play page shows one preview at a time. A preview closes as soon as
  another opens, and 0.1 seconds after the pointer leaves the exit and its preview.
- The portal's character list works on games with 10,000 characters. Above 500 characters it is built in parts, so
  players' commands run in between, and the last finished list is shown until the next one is ready. Once its rows are
  kept, a list of 2,000 characters answers in about 205 ms, from about 490 ms.
- The Characters page draws 300 characters at first, and more as you scroll down, so it opens and searches quickly on a
  game with thousands of them.

#### Wiki and help

- `/` separates a `+help` topic from its subtopics, so a topic's name can have spaces: `+help scene/join` is the
  subtopic "join" of "scene", and `+help/write house rules/pets=<text>` writes "pets" under "house rules". `+help scene
  join` still finds "scene/join". For package authors: a topic is a level of its `HELP` tree and `_` is a space, so
  ``HELP`HOUSE_RULES`PETS`` is "house rules/pets". Write `/` in `SEE` lists and in `[topic]` links. A topic your staff
  wrote as "house rules" is "house/rules". `+help/rename house/rules=house rules` changes it.
- `/wiki/<namespace>/<category>/<page>`, an old address of a wiki page, no longer leads to it. It is the address of a
  subpage.

#### World maps

- The scroll wheel zooms the Map card on the Play page. Shift with the wheel, or dragging, moves the map.
- Reloading the browser shows the flat World map and the Map card at once, from what the tab had already read. The
  portal checks it with the game at the same time and draws whatever has changed. Only the character who read the map is
  shown it, and logging out or closing the tab removes it.
- Maps with tile pictures no longer spend time drawing what nobody can see. A map or minimap that is folded away,
  scrolled past or in a background tab stops drawing. Torches, smoke, fog, moving water and local rain only play while
  they are in view. The 2.5D and 3D views skip levels that are out of view. Maps look the same as before.
- Maps with tile pictures take less graphics memory: in a test, a map of 12,000 places took 36 MB instead of 100 as a
  flat map, and 71 MB instead of 146 in 3D. A tile set of smooth, full-colour pictures saves about a quarter. Zoomed in,
  a map also appears sooner on a slow connection, because less of the land out of view is loaded.

#### Softcode

- One command may make 100,000 function calls by default (`function_invocation_limit`), up from 25,000. A game that is
  already set up keeps its own number: `@config/set function_invocation_limit=100000` raises it.
- `memo()` drops a kept answer when anything its code looked at changes, not only an attribute: an object's name, flags,
  roles, powers, locks, owner, location, home, parent or zone, what is in a room, or a `@config` option. It does not
  keep an answer that depends on a search, mail, id sets, wiki pages, a modification time or the `CONNECTED` flag.
- `memo()` refuses functions about who is connected or how, such as `lwho()`, `cwho()`, `ports()`, `doing()` and
  `width()`, as it does `conn()` and `idle()`. Their answers change with nothing for `memo()` to notice.
- `memo()` answers faster in a list that calls it many times, such as the portal's character list. Kept answers that
  read the same attributes share one record of it, so each is checked once per command or web request, and again after
  anything is changed. The kept answers of a list of 2,000 characters take a third of the memory.
- `json_array()` leaves out empty items, so an empty list gives `[]` with any separator. With a separator other than a
  space, an empty list used to be an error.

#### Servers and packages

- The Compose files let the game server use up to 1536 MB of memory, or what `SHARPMUSH_SERVER_MEMORY` in `.env` says,
  and every CPU core. Docker used to stop it at 768 MB, however much the machine had free. The one-click installer sets
  the limit to half of the machine's memory. The limits of NATS and Caddy are 512 MB each. A game that is already
  installed gets the new limits with the new Compose files: run the one-click installer again, or copy them from
  `deploy/`.
- Queueing a package on the portal's Browse page also queues the packages it needs, from any source you have added or
  from the ones that come with the server. Each is marked with the package that needs it, and leaves the queue with it.
  The review adds the ones an update needs. Nothing is installed until you apply the reviewed changes.
- The check that protects C# plugins from breaking changes compares with 1.3.1. Parts of the plugin contract marked
  experimental in that release may change without failing it.

### Fixed

#### Playing

- A layout with many colours in it, such as a palette in `grid()`, reaches the reader. It used to grow so large that it
  was never sent (MarkupString 2.37.6).
- A line of output too large to send is replaced by a notice that says so. The reader used to see nothing.
- In the portal, the title of a box with a double border shows when the box is inside a gradient, and so do the names in
  a graph. They were invisible there (MarkupString 2.37.6).
- `+scene/go` no longer takes a player out of a room set `NO_TEL`, and neither do `+scene/create/copy` and
  `+scene/start/copy`. Staff and whoever controls the room can still go, as with `@teleport`.
- `@channel/gag` ends when your last connection closes, as its help says. It used to stay until you ungagged the
  channel.
- Bulletin boards work on games with a hundred boards. `+bbread`, `+bbread/all`, `+bbscan` and the portal's new post and
  What's new pages could run into the limit on function calls.
- `+census role=<role>` finds only the roles staff chose to count. It found the holders of any role.
- On the Play page, a table row with an empty cell is as tall as the other rows. It had a gap under it.
- In a portal form that reported an error on a field, the first press of the button after correcting the field works. It
  was lost when the error line went away and the button moved.
- `+bbtimeout` refuses a time it can't read all of, such as `2mo`, and the lists of scenes say `50+ scheduled` when
  there may be more than the 50 they count.
- Text beside a picture at the top of a card keeps its distance from the card's edge (MarkupString 2.37.4).
- `+census` counts attributes flagged `mortal_dark` for wizards and royalty, who can read them.
- A linked picture in a line sent to Discord, such as one repeated from another Discord channel, goes out as its
  address. It went out as `[address](address)`, which Discord shows with the brackets.
- On a game with many jobs, the Jobs package goes on checking for overdue jobs and removing old closed ones after a
  restart. The first check could run out of processor time, and then no other followed.
- `notice()` and `badge()` take each reader's own theme colours, so a package's `[RADIO] Done:` is the same green as the
  engine's `[CHAT] Done:`.
- On the portal, `gauge()`, `chart()`, the striped rows of tables and field lists, and the lines between the parts of a
  layout take the reader's theme colours. On a light theme the striped rows were too dark to read.
- `gradient()` on plain text uses the reader's theme when its colours are theme colours:
  `gradient(Welcome,primary|error)` runs from the reader's primary colour to their error colour, on the portal, in a
  saved log and on telnet, as it already did on a `box()`. Text saved before this version keeps the colours it was saved
  with (MarkupString 2.38.0).
- `@feed/rename` makes the new key lower case, as every other feed command does. A key with a capital letter left a feed
  that no command could reach.

#### Servers

- The game takes input again by itself after its machine loses power or is stopped without a shutdown. NATS could come
  back having lost its place, and then nobody could connect or send a command although the website worked. The shipped
  setups now run NATS 2.14 and save its state to the disk every second. An existing game gets both when it takes the new
  Compose file and `nats.conf` and recreates its `nats` container.

#### Wiki and help

- The wiki's sidebar shows a category's own picture, as its card on the wiki's front page does. It showed the picture of
  one of the category's pages.
- The permissions of a single wiki page can be saved in the portal. It answered "Not found."
- The portal says "You don't have access to this page." on a wiki page whose permissions keep the reader out. It said
  the page was for its members, also when the page had none.
- Opening a wiki page by its address works when the page's name has a dot in it, such as `help/jobs.request`. It gave a
  "not found" answer before the portal loaded.
- The wiki's list of the game's own categories shows a category's name when an installed package brought the category's
  page.
- `+help` lists the topics a game writes below a package's topic, such as `scene/house rules` under `scene`, and a
  subtopic whose middle level has no topic of its own.

#### World maps

- The Map card on the Play page opens with your character in the middle, also after a reload and in a room at the edge
  of the map. It used to stop on the way there when the map's pictures arrived.
- Boats, crops and other objects on a World map are no longer partly under the water or the ground in the 2.5D and 3D
  views, when the depth picture in their tile set starts too far back.
- Hills near the bottom of the screen in the 2.5D and 3D map views no longer lose part of their ground picture.

#### Softcode

- `@dolist` keeps the braces inside its action: in `@dolist <list>=@if <condition>={<first>;<second>}`, `<second>` ran
  for every element, even when the condition was false.
- A lock on an attribute, such as `@lock door=rank:1`, passes only when the locked object may read that attribute, as in
  PennMUSH and as `help @lock-attribute` says. Anyone could use such a lock, or `testlock()`, to find out what a
  player's private attributes say.
- Below a `mortal_dark` attribute branch, someone who may not read it gets the same refusal for every name. `hasattr()`
  and `default()` used to say which names were there.
- `%>` holds the new ID after `@job/create` and `@snapshot/capture`, the IDs after `@job/list` and `@snapshot/list`, the
  token after `@snapshot/preview`, and the layer names after `@reality/list`. It was empty unless the command failed.
- `@editor` saves code that has several spaces in a row, such as indented lines. It answered "could not be saved". For
  the God character (#1), which the editor can never save for, `@editor` says so before it opens, not when the code is
  saved.
- `namelist()` finds players by name wherever they are, as `page` does, and no longer matches things or rooms by name.
- `@ids/list`, `@ids <object>` and `ids(<object>)` no longer answer with an internal error when the owner of an id set
  is destroyed while they run.
- `valid(channel,<name>)` answers 1 or 0 instead of an internal error when no channel to rename is given.

#### Installing packages

- Scenes, jobs and bulletin boards go into the game's own Master Room when they are installed. They went to #2, so on an
  imported game with another Master Room `+scene` answered "Huh?". If that happened to yours, move their objects with
  `@tel`.
- When a package in the portal's install queue cannot be installed, the review says why: the SharpMUSH version it needs
  and the one the server runs, each package that is missing or too old, or the command or other item that clashes. It
  used to give one general sentence.
- Reviewing several tile sets at once in the portal no longer runs the server out of memory. It answered with an error
  500, or restarted, on a server with little memory.
- Adding a package to the queue in the portal, or removing one, no longer checks the tile sets already in the queue all
  over again, so a long queue answers faster.
- Installing a package that gives a role a permission no longer clears the limits set on that role.

#### Importing a game

- Installed packages work in a game imported from RhostMUSH or TinyMUX. The import turns on options that give functions
  such as lattr() and edit() the other server's meaning, and packages then showed wrong lists or did nothing. Code that
  a package installed now always has SharpMUSH's own rules, and may change the game without the SIDEFX flag. The game's
  own code keeps the imported rules.
- Packages with locks, Jobs among them, install on a game that uses RhostMUSH's staff levels. The Package Manager was a
  Wizard there while the objects it installs are Immortals, so it was refused with "You do not control that object."
- A RhostMUSH import keeps staff-only attributes staff-only: the names an `atrperms` line covers, and names that start
  with `_`. Those several objects hold get an `@attribute/lock/write` key, which staff can point at any role.
- A RhostMUSH import no longer refuses a database in which an attribute's text ends in a line break.
- A RhostMUSH import no longer fails at its last check when the game had destroyed objects it had not yet purged.
- A RhostMUSH import reads emoji and other characters written with five or six digits, such as `%<u1f98b>`.
- On a game with RhostMUSH's staff levels, immortals, councilors and architects have the permissions a package gives
  wizards, royalty and builders. Before, an immortal could not work jobs, review applications or pose in a scene unless
  each permission was given by hand. An immortal's staff level on the portal is Wizard.

## [1.3.1] - 2026-12-28

Painted World maps are the largest part of this release: thirty-nine tile sets for land, towns and the insides of
buildings, light and weather over them, and an Edit map page that makes land and towns for you. It also adds limits on what a
player may send, and id sets, which remember things such as read posts and explored places.

The first start on 1.3.1 upgrades the world to format 5, and an older server then refuses it. Take a backup (`@backup`) before
updating if you may want to go back.

### Added

#### Game and softcode

- Limits on how much a player may send into the game, or have it produce: characters in a line, lines a minute,
  characters from one function, and characters a minute sent to other people. They are set for everyone and for guests in
  `@config`, for a role with `@role/limit`, and for one player with `@throttle`; the portal has them under Configuration,
  Roles and Moderation. Guests, and connections nobody is logged in on, start with a line of 8,192 characters, 120 lines
  a minute and 50,000 characters a minute to other people. `@throttle/recent` and the Moderation page list who went over
  a limit, `throttle()` reads them, and the event ``PLAYER`THROTTLE`` lets softcode act on it. See `help @throttle`.
- Id sets keep many whole numbers, or places such as x/y/z, on an object under a name: which posts a player has read,
  which parts of a map they have seen. `@ids` changes them, `ids()` reads one and `idscan()` compares several, with
  ranges (`1:5`), boxes (`60:80/30:40/0`), surroundings (`70~10/37~8/0`) and `all`. They are stored apart from attributes.
  `@ids/define` names a set and the object that owns it, and needs the new `ids.admin` permission, which the wizard role
  allows. Whoever controls the owner uses the set on anyone, so a board marks what players have read without being a
  wizard, and players see nothing of it. `@ids` and `@ids/list` show owners with their dbref and flags.
- `mapdraw()` draws a map as text for a player, with what they may see and as large as their screen, to use alone or
  inside `card()`, `areas()` and the other layout functions. Clients with UTF-8 get joined lines, others `-` and `|`.
  Rooms have the colours of the map's legend, show their names on the portal when pointed at, and are links where the
  player may go. It draws around a room or a position, works out the kind of
  map unless you say, and can call attributes of yours to draw each room and exit. `mapinfo()` gives the map, the rooms
  and types drawn and what is left out, as lists or JSON. See `help mapdraw()` and `help mapinfo()`.
- `timeofday()` returns the time of day in a room, such as `22:30`. A room can have a time of its own in the new standard
  attribute `ICTIME`, which is watched, so ``WATCH`ICTIME`<name>`` on the event handler runs when it changes. In a scene's
  room copy the scene's owner sets it with `+scene/room/time 10:30pm`. A package gives the game a time of day in place of the
  real one by filling the new slot `engine/time-of-day`, as `time` does with its IC time. `+config time/ic-hours` sets how far
  the IC time is ahead of or behind UTC.
- MudForge's graphical map shows the game around a player: the people and creatures in the rooms near them, walking as
  they walk, doors that are locked to them, kinds of building, and the hour and weather where they are. It is the new
  bundled package `gmcp-mudforge`, which staff install and set up with `+config gmcp-mudforge`. Someone in another room
  is shown only to those who could find them. Day and night follow the server's clock, or
  the in-character time when the `time` package is installed.
  See `+help mudforge`.
- The one-click installer has a short address: `curl -fsSL https://get.sharpmush.com | sudo bash`. Opened in a
  browser it shows the install guide, and `https://get.sharpmush.com/install.sh` is always the script.

#### World maps

- The World map can draw painted maps, square and hex, with pictures: moving water, coasts, forests, mountains, roads
  and towns. A tile map package (`kind: tile_map`, package format 1.33) brings them, as pixel art or as smooth full-colour
  land, with tiles of 16 to 128 pixels. In the map's settings a builder chooses the tile set, its colours and a new look,
  and sees each on the map before applying it. The colours can come from softcode, so night can fall. ``MAP`TILES``,
  ``MAP`PALETTE``, ``MAP`SEED`` and ``MAP`LEGEND`<type>`TILE`` hold the choices; see `help world tiles`.
  `SHARPMUSH_MAP_PICTURES_PATH` and `SHARPMUSH_MAP_PICTURES_MB` say where the drawn pictures are kept and how much space
  they may take. Plugin contract 4.3.0.
- Tile sets draw compass and coordinates maps too. The rooms and exits become a town with streets, houses and gardens, or
  the inside of a cave, a manor or a space station. A room is drawn as the type in its `ENVIRONMENT`, and in Edit map a
  builder can choose another building, ground or picture for it, kept in ``MAP`TILE`` on the room. All the sets that
  come with the World map can draw rooms, and Overworld has buildings such as an inn, a smithy, shops, a temple, a town hall,
  a windmill, and a lighthouse. A tile set says how it draws rooms under `rooms:` (package format 1.34).
  A home or another building joined to the streets of a town belongs to the town, unless its room names a terrain. Every
  house of the town stands on its paving, and old paving (`worn: true` on a tile set's ground) has an uneven edge,
  straight where the map ends.
  Grass grows between its stones along the edge, moss lies on it in places, and some of it is lighter or darker than the rest.
  A tile set lists such pictures for a ground under `overlay:`.
  Painted Land, Blossom Valley, Gothic Moor, Middle Sea, Far Shores and Steamworks each have pictures of their own for
  an inn, a shop, a smithy, a temple, a library, a hall, a castle, barracks, a tower, a stable and a prison.
  Wasteland, Lost Jungle, Frontier, Front Line, City and Neon City have most of these buildings too, each in its own style.
  So do Storm Sky, Sky Isles, Skylands, Air Age, Cloud Colony and Skyline, and Overworld has all eleven.
  A high-rise never stands in front of the building of a room.
  A room's tall tower, such as Overworld's lighthouse, stands between two streets too.
  The plain houses of a town stand a little off the straight line, each its own way.
  Manor House draws a door for each exit, windows to the garden, and garden paths that lead to the doors, level with its hallways.
  Its rooms have each piece of furniture once, clear of the middle of the room and the ways out, and the floor that goes
  with what they are for. Other sets of rooms can have doors and windows too, with `door`, `side_door`, `front_door` and `windows` under `rooms:`.
  Station and Dungeon draw doors between rooms as well, and Station has portholes. Their walls and those of
  Manor House are thin: the floor runs up to them, doors to the north and south hang on the wall, and a way to the east or west
  is an opening in it. Nothing in a room is drawn over the top of a wall. In 2.5D and 3D each wall is a solid
  block with a top and four sides, and doors and windows lie flat on it. A tile set says how wide its walls are with `wall_width:`. Cavern rooms hold several crystals, mushrooms or stones.
  Rooms of the same type that an exit joins are one large room: two libraries are one long library, and three waters one lake.
  Two temple or castle rooms of a town share one building. Bedrooms, cells, shops and homes stay apart. A tile set lists the
  types that do this under `merge:`.
  Behind a slanted map of a cave, a dungeon or space it is dark. A tile set names that colour with `beyond:`.
  `mapimage()` draws these maps for softcode. While a builder's planned changes move rooms or change exits, the pictures
  are hidden until the changes are applied. See `help world tiles rooms`.
- A room on a World map has a terrain, such as `forest`, `snow` or `city`, and may have a landmark on it, such as `inn`,
  `smithy` or `kitchen`. The terrain is the room's `ENVIRONMENT`, and the landmark is the new attribute ``MAP`LANDMARK``. Tile
  sets draw the landmark on the terrain, and the `gmcp-mudforge` package sends both to MudForge. Edit map has a list for each.
- World maps have 78 standard words for terrains and landmarks: those the MUD client MudForge draws, and more for places it
  has no word for, such as a hospital, an office, a spaceport and a scrapyard. A tile set
  without a picture for one uses the nearest it has, so a smithy stays a shop when the map's tile set changes. Edit map lists
  them first, then the words of the map's own tile set, and says what a word is drawn as when the set has no picture for it.
  See `help world standard types`.
- Streets and paths of different widths on compass and coordinates maps drawn with a tile set: an exit's `ENVIRONMENT`
  makes it an `alley`, an `avenue` or another way the set draws. ``MAP`SPACING`` on a map puts its rooms 4, 6 or 8 tiles
  apart, and a room indoors can be smaller than its place, with ``MAP`SIZE`W`` and ``MAP`SIZE`H`` down to 0.25. With 6 or 8 tiles
  between rooms, streets and paths can bend: ``MAP`STREETS`` is `bending` or `straight`, on the map or on the rooms of one part
  of it. Edit map and the map's settings have choices for all of these. Houses have their front to the street they stand on, in the bundled sets that draw
  houses; a tile set names its pictures for this with `facing:` under `rooms:` (package format 1.34). See
  `help world tiles streets`, `help world tiles bends` and `help world tiles sizes`.
- Tile sets draw stairs and floors on maps of rooms. A room with an exit to another level has a picture of stairs up or down,
  with a button on the World map and the Map card that shows the other level and selects the room there. An upper floor is
  transparent where it has no rooms: the flat map, the Map card and `mapimage()` show the floor under it there, and the 3D
  view shows the levels below. Painted levels above 0 are transparent where nothing is painted. Rooms under the ground
  floor are in solid rock or wall. All the sets that come with the World map have stairs except Star Map, where the
  button is in the corner of the room. A tile set names the pictures with `stairs_up` and `stairs_down` under
  `rooms:` (package format 1.34). See `help world tiles stairs`.
- Each level of a map can have its own tile set, on painted maps and on maps of rooms: houses and streets above, a cave
  below. In Edit map, choose the level under Tile set for. It is stored in ``MAP`LEVEL`<level>`TILES`` on the map. See
  `help world tiles levels`.
- Towns can have walls. Places painted `wall` join into one wall, with towers at its corners and a gate where a road
  crosses it. `wall-tower` and `gatehouse` put a tower or a gate where you want one. On a map of rooms, a room with the
  type `gatehouse` puts a wall around the whole town, with the gate in it also when the room is at a corner or has no exit
  out of the town. Each town with a gate has its own wall, also in the sky, in the sea and on an upper floor. The sets for
  towns and land that come with the World map all have walls in their own style. A tile set draws them with `wall:` on a
  ground (package format 1.34). See `help world tile walls` and `help world tile gatehouse`.
- Town walls can run diagonally, with gates and towers, and water goes through them by a water gate. On a map of rooms the wall
  follows the slanting edge of the town and is open where a river leaves it. A tile set has the pictures under `diagonal:` and
  `water:` of its wall. In Edit map a wall drawn at a slant is one straight line.
  See `help world tile wall shapes`.
- Town walls are solid in the 2.5D and 3D views, with their towers and gates and the joined houses of Walled City. Turn the
  map and you see their sides and backs.
- Maps can show streets and the insides of buildings together. Rooms indoors that exits join share one roof, and it
  comes off the building a player is in, or one they click in the portal. Edit map shows every building open. It needs a
  tile set that draws roofs, such as Oak and Thatch in Fantasy Tiles, which draws the insides with Oak and Thatch
  Rooms. In the 2.5D and 3D views the roofs slope up to a ridge and the chimneys stand upright. The walls stay up when a
  roof comes off. In a tile set package, `roof:` gives a building drawn in one picture a sloping roof too. See
  `help world tile buildings`.
- Buildings can be solid in the 2.5D and 3D views of the World map: turn the map and you see their sides and backs. A tile
  set turns it on: `solid: true` on one picture or on the whole set makes solid buildings of pictures that
  have a depth, with no new art. Trees, people and signs stay flat pictures that face you, and so do hills and houses drawn
  at an angle. A picture that you upload in Edit map can be a flat picture, a block, a house or a shape from a depth
  picture. See `help world picture shapes`.
- The World map's 3D view draws tile pictures, with trees, houses and mountains standing on the ground. Its 2.5D button
  looks from the south at a fixed slant. Tile sets have three new settings for pictures of buildings, trees and other
  objects. `depth:` says how many tiles deep a building is, and the 2.5D and 3D views then draw it with side walls and a
  roof. The sides under a wide top, such as that of a watchtower, are only as deep as the stem below it. `shadow: cast` draws a shadow in the shape of the object, starting where it touches the ground. `float: 1.25`
  draws the object 1.25 tiles above the ground, with its shadow on the ground below. The 2.5D view names the places you
  can see: a place under the level on view is not named, and a "You are here" mark under it is not shown.
- The World map follows the time of day: orange at sunset, dark at night with windows and lamps lit, and bright after
  sunrise. This works for every map drawn with a tile set that has night colours, on the portal's flat and 3D maps and in
  `mapimage()`. The time is the real one, or the IC time that `+time` shows when the `time` package is installed. A map can
  leave it out, and the new `+config world-map` settings hold the hours of sunrise and sunset and turn it off. Builders can
  also add the new effect, Night, to a map by hand. See `help world tile time` and `help world tile night`.
- Maps with a tile set show how high the ground is. Where two places have different heights, the set draws a cliff between
  them and a shadow beside it, and the 3D view raises the ground with everything that stands on it. Roads slope from one
  height to the next, with a gap in the cliff, on square and hex maps. A place can have a height of its own, for a road on
  a hill or a single rock: set Ground height under Selection in Edit map, or `height` in the `render` data of the place.
  Copy and paste in Edit map keep it. It also counts for what people can see. See `help world tile heights`.
- A river that comes to a cliff on a World map falls down it, and a road over a valley at least 2 lower than the road runs on
  a high bridge, with the land, a river or another road under it. Every tile set draws both, on the flat map and in the
  2.5D and 3D views, from the heights of the places. See `help world tile high bridges` and `help world tile waterfalls`.
- Tile maps draw water under bridges, roads several places wide, and rivers that turn at a corner. Edit map has **Ground
  under it** for a place with a road, a bridge or a picture; it is the `ground` of the place's `render` data. A tile set
  can say which grounds meet without an edge between them (`joins:`), which edge a ground has towards another (`edges:`),
  that a liquid joins at corners (`diagonal:`), and for ways which ground lies under them (`on:`) and that they fill the
  space between neighbours (`wide:`), all in package format 1.34. The tile sets that come with the World map use them. See
  `help world tile bridges`.
- On tile maps a road goes straight through a gate, or any other picture it leads to from both sides, with no gap in the middle.
- A map can have palettes of its own, made with sliders and colour pickers in its settings or written as JSON in
  ``MAP`PALETTE`<name>``. A palette can add light: glow around lamps, cloud shadows, mist, and a blur of near and far.
  See `help world own palettes` and `help world light`.
- Effects over tile pictures: lights that reach over the ground and flicker, fog on terrain types or areas, darkness,
  weather (rain, thunderstorms, snow, hail, sand, ash, embers, fireflies and motes) with a wind of its own, and birds,
  bats or leaves in the air. Ground can go on past the map to a straight edge, on hex maps too, and a sky of two colours
  or a picture can show behind it. Each can keep to some levels, and softcode can give one for each player. The
  map's settings have an editor for them; they are kept in ``MAP`EFFECT`<name>``. A tile set can bring torches, glowing
  ground and creatures. See `help world tile effects`.
- One-off items on World maps: a castle, a wreck, a portal, from any installed tile set, whichever set draws the map. Edit
  map has a searchable list of every set's pictures; click to place one, then name, size, move or remove it. A map can have
  uploaded pictures of its own, in ``MAP`PICTURES`<name>``, and a terrain type can take a picture of another set. Items are
  the `tile` and `tile_size` of a place's `render` data. See `help world tile items` and `help world own pictures`.
  An uploaded picture can have a depth, for walls and a roof in the 2.5D and 3D views, a depth picture for another shape,
  and a height above the ground.
- A map inside another map is drawn on it as a town, or as the landmark or picture chosen in Edit map. A click on it opens
  the inner map. See `help world tile inner maps`.
- Every tile set says its scale, how much ground one place covers: Galactic, Planetary, Overworld, District or Room. Edit
  map lists tile sets and pictures by it, and the package library lists tile map packages by it. `scale:` is required in a
  tile map package. See `help world tile scale`.
- Pictures and terrain of tile sets have a category, such as Plants, Buildings or Vehicles, and tags such as `ruined` or
  `snow`. In the portal, the list of pictures can be narrowed by category, tags, tile set and words. It is used for items,
  your own marker, and what a type of the legend or a room is drawn as. Edit map also has a list of terrain pictures to
  paint with. Tile sets give both under `category:` and `tags:` (package format 1.34), and uploaded pictures of a map can
  have them too. See `help world tile items` and `help world own pictures`.
- Line of sight on World maps. Terrain types can block the view and have a ground height, and walls block the view by
  default. `@world/sight` makes a window or a curtain on one side of a place. Each reality can have its own settings.
  `worldsight()` lists the places that can be seen from a place, and `worldline()` checks whether one place can be seen from
  another. Edit map has all these settings and can show the view from a place. See `help world sight`.
- Explored land on World maps. With ``MAP`EXPLORE`` set on it, a map shows each character only the places they have seen, in
  the portal and in the world functions. Places are marked as seen as characters walk. `@world/reveal`, `@world/forget` and
  `@world/share` change the marks, for characters or for everyone, and `worldexplored()` tells what a character has seen. Edit
  map has all of this too. See `help world explored`.
- A World map can differ between realities (`@reality`): places, walls, names and data painted for one alone, and tile
  sets, colours, effects and legend of its own under ``MAP`REALITY`<reality>``. The World map draws one reality at a time
  with a switch between those the player sees, outlines places that differ in another, and fades people who are only
  there. Players walk in the realities they are present in. Map editing says which reality changes go to, `+map` and
  `mapdraw()` draw the one the player chose, and the world functions take `<map>/<reality>`. See `help world realities`.
- The portal's maps show the connected players you may locate as their character's picture, and a picture walks when its
  character moves to another room. Rooms can have a sign that says what they offer: ``MAP`MARK``, with ``MAP`MARK`ICON``
  and ``MAP`MARK`TONE``, set in Edit map or by command. Packages put up signs through the slot `engine/map-mark`, and the
  new `scene-map` package puts one on each room with a running scene, linked to it. A Map card on the Play page draws the
  rooms around the character. A game that saved a Play layout of its own adds the card in the layout editor. See
  `+help map people` and `+help map signs`.
- A turning crystal shows where your character is on every map in the portal, flat, in 2.5D and in 3D. You can use another
  marker: a picture from any installed tile set, or your own PNG, GIF or WebP image, which may be animated. On the World
  map, open the room you are in and choose Change your marker. Only you see your marker. With reduced motion it stands
  still. The attributes are ``PREF`PORTAL`MAP`MARKER`` and ``PREF`PORTAL`MAP`MARKER_SIZE``. See `help preferences map`.
- `mapimage()` draws part of a World map with the map's tile set and returns the address of the picture, for `image()`,
  `figure()` and other functions that show pictures. The picture shows only what the player may see. It can use any
  palette of the map, be up to 1024 by 1024 pixels, and be animated. An attribute can change what each place is drawn
  as. See `help mapimage()`.

#### Tile sets that come with the World map

- Thirty-nine tile sets come with the World map, in six packages:
  - Fantasy Tiles: Overworld, Painted Land, Walled City, Cavern, Dungeon, Blossom Valley, Far Shores, Skylands, Oak and
    Thatch, Oak and Thatch Rooms
  - Modern Tiles: City, Manor House, Skyline, Long Highway, Main Street, Main Street Rooms
  - Science Fiction Tiles: Star Map, Space Station, Frontier World, Neon City, Cloud Colony, From Orbit, Neon Row, Neon Row
    Rooms
  - Horror Tiles: Gothic Moor, Storm Sky, Candle Lane, Candle Lane Rooms
  - Historical Tiles: Middle Sea, Steamworks, Front Line, Air Age, Colonnade, Colonnade Rooms
  - Adventure Tiles: Lost Jungle, Wasteland, Sky Isles, Tin Town, Tin Town Rooms

  Together they cover every MSSP genre and subgenre, and a map's settings list the sets for the game's own genre first.
  Skylands, Skyline, Cloud Colony, Storm Sky, Air Age and Sky Isles are for maps in the sky: the types `sky` and `cloud` are
  open air and cloud, land painted over them hangs in the air, and roads across the air are bridges. The packages also bring
  fifteen kinds of effect, such as petals, sunbeams, neon rain, grave mist, smog and dust storms. See `help world tile list`.
- The tile set Walled City (`tiles-fantasy/walled-city`), for a map of a whole city where one place is a row of houses. Places
  painted `houses` join into rows and blocks, with market stalls, a fountain, a well, a statue, street lamps, gardens and a wall round it.
  On a map of rooms, rows of houses stand along cobbled streets. A tile set of your own can do the same with `rows:` (package format 1.34).
- Long Highway, a tile set in Modern Tiles, draws a present-day country at Overworld scale: cities, suburbs, highways,
  railways, farms, airports, power stations, mountains and desert. See `help world tile list`.
- Main Street, a tile set for present-day towns at Room scale, in Modern Tiles. It has houses, shops, offices, workshops
  and public buildings along paved streets with cars and lamps. Their roofs open, and Main Street Rooms draws the insides:
  28 kinds of room, such as a diner, a hospital ward, a classroom and a garage. A building in a tile set can have a level
  roof: write `flat: true` in its entry under `building:`.
- From Orbit, a tile set for whole planets, in Science Fiction Tiles. It is the only one at Planetary scale. One place is
  about a country: seas, 19 kinds of land, cities, spaceports, a space elevator, volcanoes and storms. The
  cities light up at night, and four more palettes make a red, a frozen or a poisoned world, or a tactical display.
- Neon Row, a tile set for the streets of a neon city at Room scale, in Science Fiction Tiles. It has stacked homes, noodle
  bars, towers, clinics and workshops along wet streets with hover cars. Their roofs open, and Neon Row Rooms draws the
  insides with furniture of its own, such as sleeping capsules, healing pods and hoverbikes on a stand.
- Colonnade, a tile set for a city of the ancient world, in Historical Tiles. It has tiled houses, blocks of flats,
  temples, baths, a theatre and an arena along paved streets, and a wall for a town with a gate. Their roofs open, and
  Colonnade Rooms draws the insides with mosaic floors and furniture of its own, such as dining couches, oil jars, a loom
  and a water clock.
- Candle Lane, a tile set for a town of horror stories, in Horror Tiles. It has crooked houses with slate roofs, a
  church, graves, a laboratory, an asylum and a circus along foggy streets with gas lamps, and a wall for a town with a
  gate. Their roofs open, and Candle Lane Rooms draws the insides with furniture of its own, such as an operating table,
  coffins, a séance table and an attic full of sheets.
- Tin Town, a tile set for a town built from scrap after the world ended, in Adventure Tiles. It has shacks, buses,
  containers and old concrete buildings along cracked streets, and a wall of scrap for a town with a gate. Their
  roofs open, and Tin Town Rooms draws the insides with furniture of its own, such as car seats, stoves made of drums and a
  bar behind the front of a car.
- Most buildings and furniture in the bundled tile sets are solid in the 2.5D and 3D views. Trees, round towers, boats and
  houses drawn at an angle still face you, and so do most buildings of the Overworld set. Front Line and Oak and Thatch also
  have alleys and avenues for the exits between rooms.
- Every tile set for towns and land that comes with the World map draws `boat`, and its streets, alleys and avenues run up to
  every building. Alleys and avenues in Walled City are cobbled where they cross the town's paving, and the farm fields of the
  Overworld set lie flat in the 2.5D and 3D views. Dungeon and Oak and Thatch Rooms have stairs up and stairs down to paint.
  Station and Cavern draw more types of room, such as a kitchen or a library on a station.
- The tile sets that come with the World map draw mountains, hills and grass, deserts with cactuses, bones and rocks, and
  ruins of many pieces. What stands on wild land does not stand in rows, large mountains included. The edge of a
  `patch:` in a pixel set bends within a tile, as it does in a smooth one.
- The tile sets that come with the World map have many kinds of tree, bush, flower, mushroom and house, and houses face
  different ways. Trees of one kind stand together, bushes grow in thickets, flowers in beds and mushrooms in clusters and rings.
  Most outdoor sets draw two more terrain types, `flowers` and `bushes`. A tile set of your own can do the same with
  `kinds:`, `clump:` and `scatter:`, and a pixel set can have 127 colours (package format 1.34).

#### Edit map

- Edit map makes towns and buildings on compass and coordinates maps. The **Make** tab digs the rooms of a town, with
  streets, shops, homes and special buildings, or the rooms inside one building, with up to 8 floors and a cellar. You draw
  the area on the map, and the new rooms are joined to the rooms beside it. You see the rooms before you apply them, and
  another seed gives a different town. There are 15 kinds of town, from a farming village to a neon district and a space
  colony, and 22 kinds of building, among them a hospital, a factory and a starship. Any landmark can be a special building,
  and each one looks for a place that suits it: a harbour by water, a hospital away from the factory. See
  `help world towns` and `help world town kinds`.
- The Make tab in Edit map can put a wall around the town it makes, with a named gate at the end of each main street, and
  make the main streets avenues and the side streets alleys. See `help world town streets`.
- Edit map can set the kind of street for exits that are still in the plan, too.
- Edit map has a form that makes land. It paints the whole map, or an area you choose, with sea, rivers, woods, mountains,
  villages and roads, or with a cave. You set how much there is of each and see the result on the map before you apply
  it. Another seed gives different land. New land connects to the land around the area, and named places, items and
  permanent rooms are kept. After you apply it, you can undo it. The map stores the settings in ``MAP`SEED`LAND``.
- World maps have details that are painted over many places at once, like terrain: the height of the ground, a picture from
  any tile set, the ground under a road or picture, and whether the tile set's trees and stones are drawn. In Edit map,
  the Land tab paints them with the brush, the box and the fill, raises or lowers the ground, and can put a picture on
  only some of the places. The commands are `@world/paint/height`, `/tile`, `/ground` and `/decor`, with `/rows` for
  places of different values, and `worldrows()` reads a detail back. See `help @world paint details`.
- `@world/paint/rows` paints many places with different terrain types in one step, and `worldrows()` returns the terrain
  of a rectangle of places in the same form. See `help @world paint rows` and `help worldrows()`.
- Edit map has drawing tools for World maps of joined places (`@world/create <map>=graph`). A drag adds a line or a block of
  places, each joined to the next, with names such as `Farm #`. Another drag joins places that are there. Places move by
  dragging, one or several together, and keep their ways. Several places chosen together can be named, given a terrain type,
  joined, hidden or erased in one step. The map shows place names under the places, on as many as fit.
- `@world/move` moves places of such a map with their terrain, names, data, ways and rooms, in every reality at once. See
  `help @world move`.
- Edit map can copy, cut and paste. On a painted map a copy has the places with their names, items and walls; on a map
  of joined places, the places and the ways between them; on a map of rooms, new rooms with the same names, terrain,
  signs and exits. A copied alley stays an alley, and an avenue an avenue. While you paste, the map shows where the copy will go, and
  buttons or the keys R, H and V turn and flip it: exits named for a direction, such as `North;n`, get the name of the
  direction they then lead in. A copy can be pasted on another map of the same kind. Ctrl+C, Ctrl+X and Ctrl+V work too.
  Rooms copied do not bring their descriptions.
- Edit map has a bar of icons over the World map for drawing walls, windows, locked doors, one-way doors and curtains, and for
  erasing them. They can be drawn along the lines between places, as a rectangle or an ellipse, or around all joined places
  of one terrain. Walls can be selected by a click or a box, then changed or erased together. Escape stops, Delete erases and
  Ctrl+Z undoes. Locked doors have a padlock on the map. `@world/wall`, `@world/lock` and `@world/sight` can set the same side
  of a whole box of places in one command.
- In Edit map, **Room type** is a list. It has the types in the map's legend, the types of rooms on the map and the types the
  map's tile set has pictures for, each with its picture. You can still type a type that is not in the list. The (?) beside the
  field says what a room's type does.

#### Package and plugin authors

- Packages can bring map effects. A softcode or tile map package lists kinds of effect of its own under `map_effects:`
  (package format 1.34), made of light, fog, tints and particles, which can be small moving pictures. An attribute in the
  slot `engine/map-effect` puts effects on every map, for each player. A plugin draws with a script of its own through
  `engine/map-effect-kind`. Map settings offers all of them, and a map can leave a package's effects out. See
  `help world tile effects packages`.
- A set in any tile map package can name its `genres`, give the small land on its card in the map settings (`sample:`), draw
  four places as one large picture (`landmark:`) and let smoke rise from its pictures (`smoke:`), all in package format 1.34.
- The furniture of a tile set can stand along the back wall of a room (`stands: wall`) or away from the walls and
  from each other (`stands: apart`), so that rooms keep open floor for people (package format 1.34).
- The game keeps everything a tile set package says about its sets, including settings the server does not know yet. After an
  update the server uses the ones it has learned, and the package need not be installed again.
- A tile set, and each of its grounds, ways and pictures, can have an `extensions` block with an entry for each package that has
  something to say about it, such as the cover a tabletop gives a wall. The server keeps it with the set, together with any
  picture from the package that it names, and does nothing else with it.
- C# plugins: map types that may still change are marked experimental. A plugin that uses one builds only when its project
  accepts the error `SHARPMAP001`. See `docs/guides/writing-a-plugin.md`.

### Changed

- World format 5, which keeps id sets, limits and tile sets.
- On a wide screen, the controls of Edit map are beside the map, so the map stays in view while you use them.
- The World map page gives the map more room. The details of a room or place open over the map, on the side away from what
  you chose, and close with a button or Escape. On a phone they are under the map. The zoom buttons are on the map.
- Edit map has one bar with the number of changes waiting, **Discard changes** and **Review and apply**. It stays in view as
  the page scrolls. The controls beside the map are in tabs: Selection, Items, Land, Explored and Map. A name, a position, a
  size or a side joins the plan when you leave its field, without a button for each one. The Map tab has the map's settings
  in sections that open and close, the rooms you can add, and what the checks found.
- Edit map builds and changes many rooms at once, on compass, coordinate and picture maps. Drag along a line or over a block
  to dig a room in each cell, joined by exits and numbered in their names. Drag from room to room to join them. Drag a box or
  Shift+click to choose several rooms, then name them one per line, give them a type, a description or a picture, move them
  together, join each to those beside it, or take them off the map. Terrain is painted by dragging with a brush or a box, or
  filled with one click. Undo and Redo go back and forth through every change (Ctrl+Z, Ctrl+Y), and a room's type can be set.
- **Review and apply** in Edit map lists changes by kind, with the commands of each in a section that opens. It sends
  many commands in one request, shows how far it is, and can be stopped. When a command fails, the changes that did not run
  stay in the plan.
- Edit map answers a press sooner on large maps. It drew the whole map again after every press, and now draws only the
  parts that changed. On a map of 14,400 places, choosing a drawing tool takes about a sixth of the time it took.
- Zooming a large World map takes less than half the time it took. Places with the same look are now drawn as one shape,
  where each place used to be a shape of its own.
- Editing a map of hundreds of rooms is quicker. Renaming a room or undoing a change draws only the rooms it touches,
  not the whole map.
- On a painted map drawn with pictures, a room is an outline, so the picture of its place stays visible.
- The World map fits a hex map to the land painted on it, and zooms out far enough to show a large map whole on a phone.
- The World map's 3D view is easier to read. What is chosen has a clean outline and a soft glow in the theme's accent,
  its name is marked and always shown, and what is under the pointer has a thin outline. Walls are lighter than an
  outline, exits are round and stop at a room's side, rooms have rounded corners and a shadow, and what joins
  transparent levels fades with them. A way is faint where something stands in front of it.
- In that view a room the map gives no colour takes one from its picture (its ``IMAGE`BANNER``, else its `IMAGE`), fitted
  to the theme. The tone of its kind in the map's legend, or of the place it stands on, comes first. A picture on another
  site gives its colour only where that site allows cross-origin reads.
- The World map gives every room on a compass map its own cell, by making exits longer where rooms would overlap. An
  exit that contradicts the others is a dashed curve, and goes over the rooms in the 3D view. A room dug on a compass map stores coordinates
  only when the map would otherwise draw it in another cell than the one chosen. **Clear place** removes the ones a room has.
- `+map` (world-map 1.5.0) places the rooms of a compass map as the World map does, so none is left out for want of a
  cell. A longer exit is a longer line, and on a hex map exits slant as the hexagons do. It draws up to 80 by 25 characters, fewer on a narrower client. Exits it cannot
  draw, and rooms a builder stored on one cell, are listed under it.
- Bulletin boards (bboards 1.14.0) keep what each reader has read, and what they follow, in id sets instead of an
  attribute per post, so `+bbread`, `+bblist` and `+bbnext` stay quick on boards with hundreds of posts. Updating the
  package moves everyone's marks over in the background, once.
- The Packages page shows when it is checking for updates: "Check for updates" and the Check button of each package still
  waiting carry a spinner until the answer is in.

### Fixed

- A server that has seen more than 1,024 different softcode patterns keeps each new one from its first use, instead of
  sometimes compiling it again on the next.
- A character in a reality of their own can talk and use the game's `+` commands: an object perceives whoever set off its
  code. A command object that did not transmit their reality answered them with nothing.
- Switching a World map from Flat to 3D right after opening it no longer shows "An unhandled error has occurred".
- A MUD client's mapper, such as Mudlet's, can draw Room Zero. GMCP sent it as room 0, which a mapper refuses; the `gmcp`
  package now sends 2147483647, as a room and as the room an exit leads to.
- The portal addresses the reader formally in German, Spanish, Romanian, Croatian, Hungarian, Chinese, Bulgarian, Russian
  and French. Some texts, many of them on the World map page and Edit map, used the informal form. The Polish map texts
  capitalise Ty and Twój, as most of the portal does.
- Registering an account through the API (`api/auth/account-register`) with an empty email creates the account without one
  instead of answering with a server error. An empty email sent to `api/account/email` removes the account's email.
- The package queue finds a dependency in the remote it comes from when that remote names no branch, as SharpMUSH Official
  does not. Updating Materia Epic offers Motion Pack instead of saying it has no available source.
- A theme and the style pack it uses can be installed in one queue. The theme no longer stays blocked until the pack is in.
- `+bbscan` puts commas between the numbers of the posts with new comments.
- A room that a World map has just given to a place is no longer destroyed by the cleanup of unused rooms, which runs
  every minute and could still count it as unused. Nor is it given to a second place when `@world/sweep` is used while
  that cleanup runs, or when `@world/room` places it to stay during one.

## [1.3.0] - 2026-12-22

### Added

- `when()` writes a moment in the reader's own time zone (their `TZ`, else their account's, from login; the browser's
  zone in the portal), as a date, a relative "in 3 days", a ticking countdown, a `timefmt()` pattern or a named form,
  with the words before a future and a past time of the author's choosing, all as plain arguments; a time of 12
  digits or more is milliseconds; its zone takes everything `timefmt()`'s does, an object's `TZ` included. `tip()`
  adds an explanation shown on hover in the portal and after the text elsewhere; `copy()` adds a copy button in the
  portal, which says it copied aloud and selects the text when the browser refuses the clipboard.
- `chart(<kind>, <values>[, <labels>[, <delimiter>[, <options>]]])` draws sparklines, bars and columns, its lists
  split on a delimiter as a list function's are; a table's filter box says how many rows it leaves; `graph()` draws a JSON graph or a Mermaid flowchart as boxes and
  arrows, and `mermaid_json()` reads a flowchart into JSON; `video()` plays a clip in the portal and shows its caption
  and address elsewhere; `areas()` and grid()'s `template` option place blocks in named regions, and areas()'s
  `joined` draws them in one box with shared edges.
- Every layout function takes `class` and `id`, names a portal stylesheet can find it by: `callout()`, `stat()`,
  `pager()`, `figure()` and `lcrumbs()` through a new last `<options>` argument, which also takes `width` and `theme`,
  and `image()` through a sixth. `datatable()` takes `sort`
  and `filter` (portal; a cell holding a moment sorts by the moment) and `sets` (a narrow table's rows side by side
  under repeated headings), `flex()` takes `wrap` and `tree()` takes
  `layout`.
- `gallery()` shows pictures side by side, each `image()` with its caption: a grid of tiles in the portal, as many
  tiles across as fit in a terminal that draws pictures, and each picture or description with its caption elsewhere. `lgallery()` takes the items in one list.
- `card()` and `box()` take a `picture` option, a picture the portal lays behind them under a veil; `box()` also takes
  `background`, the tone tint `card()` has. `image()` takes a fifth argument, `left`, `right`, `top`, `middle` or
  `bottom`, which the portal, MXP and Pueblo follow.
- `form(<options>, <command>, <button>, <field>…)` and `formtrigger()` draw a form a player fills in and sends, its
  fields from `field()` (text, number, choice, check or several lines). Sent, a form runs its command as the player typing it, or its attribute as
  `@trigger` does, with `%0`-`%9` the answers. The portal draws the form; everyone else gets the fields in words
  and `@fill <id>`, which asks for each answer in turn, or a fill command of the game's own. Forms are kept in the
  world, so an old copy still works, and the game checks every answer when one comes back.
  A field can carry a hint and a width, a choice can send values other than its words, and an answer can be checked
  by an attribute of the author's (`"check"`); a form can be locked to who may send it (`"lock"`), colour its button
  with a tone and put its labels beside their boxes.
  On Play a form is marked with its status for the theme to show: `incomplete` or `ready` as it is filled in,
  `sending`, then `sent` or `refused` as the game answers.
- A scene's story has its own text size: Scene text size in the story's Display menu (a smaller and a larger A, with the size between them putting it back to the theme's), and in Game preferences › Play, sets how large the poses are written in Play's story, watching a scene live and reading one, from 80% to 150% of the theme's size (100% by default). It is kept on the account, so it follows the player to every character and browser, and it changes only the poses: the terminal, the menus and the rest of the page keep their size. `+help scene types` describes it (scene 1.32.4).
- Right-click menus across the portal. A right-click (or the menu key, Shift+F10, or a long press where the browser sends one) opens a menu in place of the browser's own: a portrait or name in a channel or a conversation (Expand image, Go to character, Peek profile, Page); a row with a "More" button (installed, library and plugin packages, sign-in methods), which opens that row's menu; a character in Here (Look, Peek profile, Go to character, Page); an exit (Go, Look); a scene pose (Peek profile, Go to character, a package's pose buttons such as Highlight, and Edit on your own); a channel in the Play sidebar (Open, Who, Gag or Ungag, Leave); a conversation in the sidebar (Open, Peek profile, Archive or Move back to Pages); a message in the mail list (Open, Read full message, Delete); and a character on the client's rail (Switch to, Connect or Disconnect, Go to character). The menu opens at the pointer. The browser's own menu stays when Shift is held, when text is selected, in a text box, on a plain link, and on a channel message's words.
- `worldrow(<map>, <x>, <y>, <z>, <width>[, <fields>[, <osep>[, <fsep>[, <lsep>]]]])` gives the fields of each place in a row of a world map in one call, and `worlddraw()` takes fields and separators to give those of every place it would draw, so softcode that draws a map no longer calls `worldcell()` for each place. Both take a range of levels (`0:5`) for *<z>* and give the highest place painted in it, seen from above, or `0..5` for every level as a layer of its own, with a separator between layers (`help world layers`). `worldmap()`, `worldcell()`, `worldway()` and `worldplace()` take several fields too, with a separator of your choice between them, and `json` among the fields gives the result of any of the six as JSON (`help world output`). A place has eight more fields: `char`, `icon`, `tone`, `image`, `walls` (the sides that are not open, for first-person views), `level` (its height), `x` and `y`. `help drawing maps` shows a map drawn from above, from the side, as blocks and as picture tiles, and in the portal's terminal the rows of a map drawn with `image()` tiles meet, and new lines stay quick to draw however many such maps are above them. `+map` on a world map reads its key this way (world-map 1.4.6).
- A 3D view of the World map: `/map` has a Flat and 3D switch, and 3D draws every level of the open map at once, one
  above another, with a slider that spreads the levels apart or closes them up and one that makes the levels other than
  the chosen one transparent, which starts halfway. Drag to turn the map; click a room or a
  place to choose it; the arrow keys, Page Up and Page Down do the same from the keyboard. It draws square, hex and
  graph maps and maps of rooms, in the theme's colours, and comes with the server as a plugin (`map-3d`), so staff can
  turn it off.
- Plugin contract 4.2.0: a plugin can add its own view to the World map page through the `engine/map-view` slot
  (`IMapViewSource`). A view an installed plugin adds is offered while `allow_browser_code` is on.

### Changed

- World format 4, which keeps forms. The first start on 1.3.0 upgrades a world to it, and a 1.2 or older server then refuses that world, forms or not. Take a backup (`@backup`) before updating if you may want to go back.
- The softcode skill for AI coding agents is a short `SKILL.md` with a reference file for each kind of work, and covers `when()`, `tip()`, `copy()`, `chart()`, `graph()`, `areas()`, `video()`, world map reads, and package commands and slots. Tests check that every function, command and help topic it names exists. The copy SharpMUSH.Guide publishes comes from the help export.
- Play's terminal keeps a map of picture tiles, or any line drawn with a hundred elements or more, as plain text while it is more than two screens from the view, and draws it again before it is scrolled back to, so calling up large maps over and over no longer slows each new line. A line holding a form, tabs, a sortable table, a video or a floating picture stays drawn, as does every line in Screen reader mode.
- Here on the Play page takes less room: someone idle or away is shown by a dimmer name instead of a status line, and your own portrait is marked by its accent ring alone. Hovering a dimmed name gives the status, and screen readers still hear it and "you".

### Fixed

- A layout of one line in the middle of a sentence, such as `Trade [chart(spark,3 5 9 4 7 12 6)] this week`, keeps its
  shape for a client without UTF-8, and a screen reader hears its values; both got a plain row of `#` (MarkupString
  2.37.3).
- Portal tabs open on characters with different themes no longer mix them: a reloaded tab opens in its own theme, and
  nothing of another tab's theme (its borders, backgrounds or buttons) stays on the page.
- In Play and the web terminal, a character the terminal font lacks (an emoji, `⚔`, `⇒`) no longer shifts the rest of
  its row: it is drawn in a cell of the width the game counted for it, so maps, tables and ANSI art stay lined up.
- An MXP client that answers the game's question about what it renders now gets the link side of `iflink()`; the game
  never asked it about `SEND`, so it always got the text for clients without links.
- Listings in a panel or section (`@mail`, mail aliases, `@snapshot`, `@recover/list`, `@storage`, `@feed` members, `@package/list`, the queue report and others) give their spare width to the column of text that wraps, such as a message's subject, rather than to a date or number after it. In the portal a subject or sender no longer wraps while there is room beside it; columns that do not grow keep the width their text needs (MarkupString 2.36.0).
- In Play and the web terminal, a right-click on a command menu (such as a message's subject in `@mail`) opens the menu instead of the browser's own. A right-click or the menu key lists the menu even when it has one command, so it never runs a command by itself. A command menu now looks different from a command link: a solid underline and the menu pointer, where a link keeps its dotted underline.
- Joining Intermud-3 just as the server starts takes effect at once; it could go unnoticed until a restart or another join.

## [1.2.4] - 2026-12-21

### Added

- Style packs (`kind: theme_style`, package format 1.32) add choices to the theme editor's style settings: corners, texture, titles, imagery, selection, buttons, material, meters, motion, atmosphere and highlight. Each choice has a name, a label, an optional description and a stylesheet that applies only while a theme picks it; that stylesheet may not use `!important` or an at-rule that applies to the whole page, such as `@property` or `@font-face`, and its `@keyframes` are its own, each named with a plain word that is not one of the animation property's keywords. A theme names a pack's choice with the pack in front, such as `cursor-pack/star`, so two packs may each have a `star`. The theme editor's menus list the built-in choices first, then each pack's under its name, and the package review shows each choice and which themes use it. A theme package that names a choice no installed package adds is blocked until that package is installed. Uninstalling a style pack returns the themes that used its choices to the setting's default.
- New players are basic-locked to themselves (`@lock me==me`), so nobody else can pick them up with `get`. The `player_basic_lock` option (`help @config player lock`) sets the lock; empty sets none, and a key that is not a lock is refused. Imported players keep their own locks.
- Themes can colour the band across the top of every card (Card heading, in the theme editor's Complex and Custom modes, or `--card-head` in a stylesheet's `:root`). The portal works out the card's title, secondary text, links and buttons on the band so they read on it, and the editor shows the band with them. A stylesheet's button fill and ink (`--button-fill`, `--button-press-fill`, `--button-ink`) reach every primary filled button whatever the button style, and `--kicker-ink` colours the line above a page title.
- Themes can set their own status colours (danger, success, info, special, secret) in the theme editor or a stylesheet's `:root`; each is moved until it reads, and a reader's colour vision still wins. A stylesheet can also lay a picture behind the page (`--page-backdrop`), over the rail, phone top bar and phone sidebar (`--rail-fill`, `--topbar-fill`, `--sidebar-fill`, with glass and edge settings), frame every card (`--card-frame`), set an emblem beside page titles (`--page-emblem`) and draw dividers (`--divider`).
- A theme stylesheet that sets a colour where the contrast report cannot read it (outside a plain `:root` rule, or not as `#rrggbb`) saves with a warning instead of being refused.
- An unread mark on the browser tab for Play and the multi-character client: while you are away from the tab, what is new puts a dot at the bottom right of the tab's icon and a count in front of its title, such as "(3) Play", and an installed portal app shows the count on its icon. It clears when you come back to the tab. Tabs showing the same character count as one place: while one of them is in front, the others are not marked, and bringing one to the front clears the others. Game preferences › Play has an "Unread mark on the tab" card that turns it off and has a switch for each thing the count holds: pages, channel lines, mail, and each application that keeps an unread count, such as Boards. All but channel lines are on by default. Whatever is switched off still shows the dot. Mail and applications mark the tab when their count of unread items rises. A replay after a reconnect and lines an alert rule hides add nothing. Kept on the account, on by default. Safari keeps the tab's first icon, so there the title and the app icon carry the mark.
- Applications can keep an unread count (package format 1.31, `unread_url`): a route that answers `{ "count": n }` for the viewer. The portal shows the number beside the application's nav entry, as it does beside Mail, and a menu section or group adds up the counts of what it holds. The bundled Boards application (bboards 1.13.0, bboards-app 1.1.0) counts unread posts.
- The packages that ship with SharpMUSH show a logo and screenshots in their README, on the Packages page under Installed and Browse, and every main bundled package has a README: what it does, its commands, and its add-ons. A bundled package's README can name pictures in folders of the package, such as `shots/sheet.webp`.
- The Packages page checks every installed package for a newer release when it opens, so its updates count and Updates tab say what is out there; the tile says when checks are still running or could not reach a source. "Check for updates" at the top asks again, a row with a newer release has a "Queue update" button, and "Update all" queues every update found and opens the review. A row marks dev drift only when no newer release covers it.
- `@mail` and `@channel/list` output has links for clients that show them (the website, MXP, Pueblo). In a mail list a message's number reads it and its subject is a menu with Thread and Clear; a message being read has its subject as a menu with Thread and Clear (Restore when cleared); `@mail/folder`, the new-mail notice and the mail check at login link folders to their lists, and each line of `@mail/thread` opens its message, mail you sent with `@mail/review <id>`; `@mail/thread` ends with the message count only. A channel's name in `@channel/list` joins it, or recalls it when you are on it, with Who, About, Gag (Ungag when gagged) and Leave in its menu.
- More listings have links for clients that show them: a name in a room's contents opens Look and Get, a carried item (`inventory`, `look me`) Look and Drop; `page/conversations` names recall that conversation; `@theme/list` names set the theme; `@package/list` and `@role/list` names open the package or role; each `@search` result examines its object.
- A message list can name a message by its id (`@mail <id>`), which finds your copy wherever it is filed. Mail links name their message this way (`@mail/thread` links by thread id), so a link still reaches its message after other mail is filed or purged.
- `iflink(<content>[, <otherwise>])` shows its content only to clients that follow command links (the website, Pueblo, MXP with `SEND`), and *<otherwise>* or nothing to the rest; in a `box()` it is a section, as `ifpicture()` is.

### Changed

- The Nudge motion choice comes from the Motion Pack style pack instead of the engine. Materia Epic 1.2.0 depends on it, so install Motion Pack first; a theme picks it as `motion-pack/nudge`, and shows Calm while that package is not installed. Cursor Pack adds nine cursors for the current menu line.
- Tabs showing the same character share the reads the portal repeats: the browser's shared worker reads each application's unread count and who is online once, on its own timer, and every tab hears the answer.
- The portal's menus (row "More" menus, the language menu, Play's settings, the text format menu, the rail and masthead menus) open in the browser's own top layer, hung from their button: nothing on the page can clip or cover them, a click outside closes the menu and also reaches what was clicked, and a menu taller than the space beside its button stays on the screen. The tips in Play's settings menu open on a tap as well as on hover or focus.
- Play and the multi-character client draw no new output while their browser tab is behind another or the phone is in another app; what arrived meanwhile is drawn at once when you come back. The connection, sounds and reads go on as before.
- Package remotes read faster: the Remotes page shows the configured remotes without waiting for the community directory, one fetch of a remote answers the reads that follow it for 30 seconds (with the same access token), and Browse reads the remote's release tags once rather than once per package.

### Fixed

- The portal's "The game was updated" notice sits on a solid background in the theme's text colour, so the page behind it no longer shows through.
- SimpleMU no longer shows garbled text once compression (MCCP2) starts. The server now waits 150 ms after telling a client that compression is starting, for any client that has not yet named itself or names itself as SimpleMU (TelnetNegotiationCore 4.16.0).
- `@mail/list` with a message list that picks some messages (`unread`, `*Alice`, a range) numbers each message by its place in its folder, the number `@mail` reads it by, instead of counting the rows shown.
- Play and the portal's terminal connect on a phone without a reload. Chrome on Android can end the browser's shared worker, which holds the game connection for the tabs, while the browser is in the background; a page that came back went on asking it to connect and never heard back, and Try now asked it again. The page now checks the worker answers, and asks a new one, or opens the connection itself, when it does not.
- With the Hand selection style (Materia Epic), the current line in a sidebar no longer makes the sidebar scroll sideways. The line steps in by narrowing, so it stays inside the sidebar and a long name ends in an ellipsis. In a sidebar collapsed to its icon strip, the current line shows no hand and does not step in.
- Cyberpunk's neon rain no longer makes a phone flicker. The rain falls without the browser redrawing the window on every frame, and it looks the same as before. On a phone or tablet the multi-character client also stops drawing the page's own background, which Play covers completely.
- Under the Field guide card frame (Wild Tamer), the buttons in a card's coloured heading band, such as Refresh on the account page, take the band's ink and read on it.
- The installed portal app and its push notifications show the SharpMUSH logo; the portal no longer ships the Blazor template's icons.
- Several tabs showing one character play each sound, raise each notification and keep each line in the saved log once, not once per tab: one tab does it for all of them, the one in front if there is one. Opening another tab no longer sounds or logs again for the lines it catches up on.
- While the server restarts during an update, the portal says the server is not answering and may be restarting instead of printing the proxy's whole HTML error page (a Cloudflare 502, for one). Any 502, 503 or 504 that carries no reason from the game reads this way, and an HTML body is never shown as a reason.
- A time `+scene/schedule`, `/reschedule` or `/pause` can't read is refused in plain words (scene 1.32.2): the warning says what to change, such as a day given without a clock time or a time zone it doesn't know, instead of ending with `dateparse()`'s `#-1` error text.
- A long burst of game output, such as a big help page or a busy room, no longer freezes the portal while it arrives: Play draws the lines that arrive within a frame of each other together, instead of redrawing and scrolling once for every line. A burst of 2,000 lines took about a sixth of the browser's time it used to.
- The Heartbeat atmosphere costs the browser about a third of the time it did: its flowing lanes are drawn as 137 animated paths instead of 696, by grouping lanes that pulse together. It looks the same; a dash may start up to 0.05 s earlier or later.

## [1.2.3] - 2026-12-19

### Added

- Notification sounds on Play and the multi-character client: Game preferences › Play has a Notification sounds card that turns them on and picks the sound for pages, for channel messages and for everything else (Chime, Ping, Knock, Bell, Pop, Rise, the soft bird calls Chirp, Tweet and Warble, or none), with a play button beside each. Each sound opens a sound picker: a search box, a column of buttons that jumps to Favorites, Recently used, Built-in and each installed pack, and the sounds as tiles with an emoji and a name. Clicking a tile chooses its sound; its play button (or Space) plays it without choosing, and its star (or F) adds it to Favorites. The arrow keys move between tiles. Favorites and recently used sounds are kept on the account. A burst of lines plays one sound: each kind sounds again only once it has been quiet for the quiet time (5 seconds by default). A volume slider sets how loud they play, alert rule sounds included, and "Only while out of sight" (on by default) keeps them quiet while you are looking at the character, so they play when the tab is in the background or the client shows another character. Lines that come straight back after you send something, and lines an alert rule hides or gives its own sound, play no kind's sound. Kept on the account, off until turned on. Alert rules choose their sound in the same picker, so a rule can play any installed pack's sound too.
- Sound pack packages (`kind: sound_pack`, package format 1.30): staff install a package of audio files (mp3, ogg, opus, wav, m4a, webm or flac, up to 2 MB each) like a theme, and its sounds join the sound picker as a section of their own. Each sound can give an `emoji` for its tile and search words (`tags`). `GET api/sound-packs` lists the installed packs to anyone. A sound a player chose from a pack that is later removed plays the usual sound instead. Each file is checked to be the kind of audio its name says; a pack id another package already uses blocks the install, and these packages cannot be rolled back.
- A portal application section takes a `note`, a short line shown with its heading, such as the window a list covers ("Next 24 hours"): beside the heading in a Play sidebar panel, wrapping under it when the panel is narrow, and under it elsewhere. The app builder sets it as the section's Note, and the game's text view of an application shows it after the heading.
- Package READMEs show their pictures: an image a `README.md` names by its path in the package (`![The sound picker](shots/picker.png)`) is read from the package with the README and shown in the README dialog, under Installed, Browse, a remote's README and a community collection's. An installed package keeps its README's pictures with its revision, so they show with no network and follow upgrades and rollbacks. PNG, JPEG, GIF, WebP, AVIF and SVG are shown, up to 4 MB each, 8 MB and 32 pictures per README; a picture that is missing or not what its name says is named in the install review and the README shows its description instead.

### Changed

- Timelines in narrow places, such as an application's panel in Play's sidebar or a phone, draw each entry as a soft tile with the tag beside the title, the time under it and nothing indenting it; a code body drops its box, and an entry's action buttons read like its links, as accent words of the same size. An application panel in Play's sidebar heads its sections with small labels instead of nesting a card in the panel. Wide timelines, such as job messages and board comments, keep their layout.
- Text in a narrow application panel, such as one in Play's sidebar under a framed theme, stays inside the panel instead of running past its edge.

### Fixed

- Hovering an exit in Play's sidebar shows its whole preview beside the sidebar, over the game's output, in every theme. The preview and the guide's button tips open above the page, so no theme, frame or scrolling panel can cover or cut them.

## [1.2.2] - 2026-12-18

### Added

- The wall prefixes (`wall_prefix`, `rwall_prefix`, `wizwall_prefix`) and the backup messages (`dump_message`, `dump_complete`, `dump_warning_1min`, `dump_warning_5min`) keep the colours they are set with: `@config/set wall_prefix=[ansi(hr,Announcement:)]` shows a red prefix on every `@wall`, and `config()` returns it formatted. The portal's configuration page edits them with the format menu. See `help @config formatted`.
- The wall prefixes default to `[ANNOUNCEMENT]` (`@wall`), `[ADMIN]` (`@rwall`) and `[BROADCAST]` (`@wizwall`), bold in each reader's info colour, so a wall reads like a `[GAME]` notice. New games start with them; a game whose configuration has been saved keeps the prefixes it has.
- Layout styles for the portal: where it puts its menus, pages and game, under any theme. Rail is the icon rail the portal has always had; Masthead puts the site menu across the top, Codex lists the menu down the left with "On this page" on the right, and Console keeps the site menu in a thin top strip; there the background terminal, once a player shows it, docks along the bottom and takes input. Every style shows the menu staff arranged and adds no buttons of its own. On a phone they keep the usual touch header, drawer and tab bar. Staff pick the default and which ones players may choose in Admin › Portal › Layout styles, and can make their own from a shell, page width, front page, section menu, footer and an optional stylesheet. Players choose in Settings › Theme, kept on their account for every device. The multi-character client keeps the rail.
- Themes with top and bottom bars (Directive) draw them as a faint band behind the page, which scrolls over them, instead of taking room from it.
- Extra attribute tree separators: the `attribute_tree_separators` setting lists characters that separate the levels of an attribute tree as `` ` `` does, so with `.` added, `DATA.NAME` is the attribute `` DATA`NAME `` in every command, function and wildcard pattern (regular expressions keep their `.`). The characters it takes are `.` `-` `_` `~` and `'`, the punctuation in attribute names that the parser, locks and wildcards give no other meaning. It is off by default. Because it renames stored data it is a database setting: `@dbconfig/preview` shows what a change would rename, `@dbconfig/set` puts it in force and renames existing attributes in the background (skipping any whose new name is taken), `@dbconfig/status` shows progress, and Admin › Configuration › Database settings does the same in the portal, where each character is a tile to switch on or off and the preview follows each pick. Whenever a change renames attributes, the preview, `@dbconfig/set` and the portal warn that renaming can break code on those objects, installed packages included. `@config/set` and the configuration editor refuse it. `attribute_tree_display` makes listings show trees with one of those characters instead.
- Every option on the portal's configuration pages, and the Database settings page, links to the help topic that explains it, opening in a new tab so unsaved changes stay. Options that had no help line now have one.
- `@config` says what options do: a listing shows each option's description under its value, and an option that alone matches is shown with its description, value, default, the values it takes and its help topic.
- A Nudge motion choice for portal themes: cards rise, and the marker on the current menu line nudges back and forth toward it, like a pointing hand showing what it points at. It stops under reduced motion.
- A line that starts with a curly double quote, as phone keyboards type for `"`, is the say shortcut too. The `smart_quote_say` option turns it off; it is on by default (#3119).
- Making a name rule, a limit or the page log's retention tighter says what is already in the game that breaks it: players whose names have a space or are too long, objects with too many attributes, attribute values that are too long, or how many logged pages the next purge deletes. `@config/set` lists them after setting, `@config/preview <option>=<value>` lists them without setting, and the portal's configuration page shows them under the option before saving.
- Layout style packages (`kind: layout_style`, listed under `layout_styles:`, package format 1.29) install layout styles the same way theme packages install themes.

### Changed

- The Lightning storage provider reads and writes its JSON rows, id counters and migration marks through one helper each, and `docs/design/lightning-storage.md` describes its layers. What it stores and what the server does are unchanged.
- The Lightning storage provider reads a missing record as `NotFound` and maps it in one step, reads ranges of records and rewrites a record in place through shared helpers instead of repeating the steps in each area.
- Every time the Lightning provider and the Scene plugin's storage stamp comes from the server's clock service, so tests can fix it.
- Each Lightning table declares the record type its rows hold, so reading or writing a row as the wrong type no longer compiles, and records decode through their generated metadata without a lookup per row.
- A listing the Lightning storage provider streams (all objects, a room's contents, mail, attributes, channel members) now reads the world as it was when the listing began, the same as a single read: a change made while it runs no longer shows up partway through.
- The Lightning storage provider uses Lightning.NET 0.25.0 and LMDB 1.0.4. This fixes a native handle leak each time a world was closed.
- The Lightning storage provider reads fixed-size duplicate lists (locations, owners, attribute and name indexes) a page at a time, decodes records straight from the database file instead of copying them first, and appends audit, roll and feed rows at the end of their tables. What it stores is unchanged.
- Every game-wide notice is a `[GAME]` notice, as `notice(GAME, ...)` writes it: the lead in the reader's theme info colour and bold, read as "GAME:" by a screen reader. That covers shutdown and reboot, the restart and ready notices, backups (a failed backup is an error notice: `[GAME] Error: Database backup failed.`), HEAR_CONNECT and SUSPECT connection notices, and connection server updates. They used to be plain `GAME:` lines, apart from the restart notices.
- The backup notices say what happens: `dump_message` defaults to "Backing up the database." and `dump_complete` to "Backup complete.", each shown after the `[GAME]` lead. The five- and one-minute warnings before a scheduled backup (`dump_warning_5min`, `dump_warning_1min`) are empty by default, so they are off; their events are still raised. A PennMUSH `mush.cnf` import leaves out the `GAME:` its dump messages start with. These are new defaults: a game keeps the texts it has stored (one that still starts with `GAME:` shows it twice), and `@config/set` or the portal's Database Maintenance options change them.
- `@shutdown/paranoid` tells everyone the game is shutting down, as `@shutdown` does, instead of telling staff the database is being saved, which it never was.
- The engine's remaining plain warnings are warning notices, as `notice(<source>, ..., warn)` writes them: the lead bold in the reader's theme warning colour. That covers `@chzone` and the zone-lock advice (`[ZONE] Warning:`), `@clone/preserve` (`[CLONE]`), `@nuke` of a SAFE object (`[DESTROY]`), joining or disabling a channel past its permissions (`[CHAT]`), the inbox limit at login (`[MAIL]`), `@command/noeval` (`[COMMAND]`), `@livewire`'s out-of-range values (`[LIVEWIRE]`) and each `@wcheck` finding, now one line (`[WCHECK] Warning: Foo(#12), exit-desc: Exit has no description.`). `@mail` given too many switches, and the `Error:` line a refused attribute write sends to the connection that asked, are error notices (`[MAIL] Error:`, `[ATTRIBUTE] Error:`). The Info Files help shows `+journal/write`'s `[INFO] Done:` lead (info 1.8.1).
- Channel and mail messages are `[CHAT]` and `[MAIL]` notices instead of PennMUSH's plain `CHAT:` and `MAIL:` lines, with the kind's word and colour: `[CHAT] Done: You join channel <Public>.`, `[CHAT] Warning: I don't recognize that channel.`, `[MAIL] Error: Bob's mailbox is full. Can't send.` News stays without a word: `[MAIL] You have a new message (3) from Ann.`, the folder counts at login, and the `@channel/recall` header and footer. A screen reader hears the lead without brackets, such as `MAIL:` or `CHAT warning:`.

### Fixed

- Busy channels no longer stall typing in Play. Channel panes, badges and unread counts refresh at most once every 150 ms while lines arrive, instead of once a line; pages still show at once (#3118).
- `@config/preview` with a value outside the option's range says what `@config/set` would use instead of saying it was already used, and names an option that does not exist instead of answering "Couldn't set that option."
- Typing on an iPad no longer stalls under the Gaslight Occult, Wasteland and Gothic Punk themes. Their mottled background is a pre-drawn image instead of a noise filter the browser redrew, so every theme that uses it looks as it did and draws faster (#3118).
- `@boot/me` keeps the connection you are using, as PennMUSH does: it closes only your other connections idle for more than a minute, and says how many it closed, or that none were idle (#3136).
- A package that names its attribute trees with an extra separator, such as `FN.ROLL`, is installed and updated the way a typed name is read: while `.` separates trees, an update finds and changes the `` FN`ROLL `` the game renamed it to instead of treating it as deleted, and an install writes trees rather than names with dots in them. Taking a separator away warns about the code that still names attributes with it: `@dbconfig/preview` and the portal's Database settings list those attributes, the portal asks before applying, and `@dbconfig/set` gives their count.
- The game's `port` and `ssl_port` are read-only and set by the connection server, to the telnet ports players reach it on: ConnectionServer:TelnetPort and TelnetSslPort, or the new TelnetPublicPort and TelnetSslPublicPort behind a port mapping. MSSP, the directory listings and Intermud-3 report those ports, and a game without a TLS listener reports no TLS port instead of 4203. `@config/set`, the configuration page and a `mush.cnf` import leave them alone, and the page and help name where they are set. On Railway the TCP proxy's port is reported.
- `@config` and the portal show `reverse_shs`, `chan_cost`, `money_singular`, `money_plural`, `queue_loss`, `queue_chunk`, `chunk_migrate`, `colors_file`, `safer_ufun`, `enable_markdown_rendering` and `ssl_require_client_cert` as not used, with the reason, since nothing reads them. `log_commands` and `log_forces` can be set in the portal again: they do take effect.
- `@channel/add <channel>` with no privileges gives the channel the privileges `channel_flags` lists, which is none by default. `comma_exit_list` off lists a room's exits two spaces apart instead of as `North, East, and West`. `ansi_names` off shows names beside their dbref without the hilight. `json_unsafe_unescape` shows as not used.
- `max_dbref` stops building once the next object would take a number above it ("Sorry, there is no more room in the database."), and `max_logins` lets only wizards and Login power holders log in once that many connections have a player, showing `@motd/full` to the rest. `max_logins` is 0 (no limit) unless a game sets it. Turning `only_ascii_in_names` off lets names use letters outside ASCII.
- Typing in the multi-character client no longer stalls while characters behind the one in front hear a lot. A line one of them hears no longer redraws every character's Play page or saves the list of connected characters again, and output out of sight redraws at most every 300 ms (#3118).
- The Softcode Editor shows an attribute the character can read but not change, such as a wizard-only attribute on their own character, as read-only: the tab says so, the text cannot be edited, and Save and Delete are off, in the toolbar and the command palette (#3117).
- God's `say`, `pose`, semipose and `@emit` reach the room on a game with the scene package (1.32.1). Its Scene Logger sends each line with the speaker's `FORMAT` attribute, which a wizard object may not run for God, so every line God spoke was refused and nobody heard it. The Logger now uses the plain line when it may not run the speaker's format.

## [1.2.1] - 2026-12-12

### Added

- Four portal theme choices any theme can use, after console role-playing game menus: the `gradient` card material (a window lit from its four corners), the `bevel` frame (a turned rim with a black line round it), the `hand` current line (a white pointing glove beside the line, which steps in) and `orbs` meters (ten round sockets that glow as they fill). The fill and rim follow materia-ui (MIT).
- scene 1.32.0 declares the `scene/pose-actions` slot for the buttons other packages put beside each pose in the portal's scene stories. A contribution is an ``ACTION`<KEY>`` attribute holding JSON: the button's label when off and when on, a Material icon for each, and two of the package's own HTTP routes, one answering which of a scene's poses the action is on for the viewer and one turning it on or off for a pose. `GET api/scenes/pose-actions` lists the actions in the slot's order, with any that do not read. highlights 1.7.0 fills the slot with its favourite star, and its routes answer `on` in place of `favourites` and `favourite`.

### Changed

- The portal draws a pose's buttons from the `scene/pose-actions` slot and no longer asks for `http/highlights/scene` itself, so a game without the highlights package sends no request for it.

### Fixed

- Reverse video on `tone()` text in the portal draws a block in the tone's theme colour, with the text in the terminal's background colour, as telnet does. It no longer draws a pale block with coloured text. This works whichever of `ansi(i,...)` and `tone()` is outside.
- A pose button a package refuses without giving a reason now says the game did not allow it, instead of showing an empty warning or nothing. Moving to another scene while the last one's buttons are still loading no longer leaves the last scene's buttons in place.

[Unreleased]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.4.2...HEAD
[1.4.2]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.4.1...v1.4.2
[1.4.1]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.4.0...v1.4.1
[1.4.0]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.3.1...v1.4.0
[1.3.1]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.3.0...v1.3.1
[1.3.0]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.2.4...v1.3.0
[1.2.4]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.2.3...v1.2.4
[1.2.3]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.2.2...v1.2.3
[1.2.2]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.2.1...v1.2.2
[1.2.1]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.2.0...v1.2.1

## [1.2.0] - 2026-12-10

### Added

- The sort type `keep` leaves a list in its own order (`-keep` reverses it), in `sort()`, `sortkey()`, `unique()` and the set functions. In `unique()` and the set functions, a dbref and an objid of one object, alone or before `/<attribute>`, are the same item, and `unique()` drops every repeat, not only neighbours.
- Package format 1.28: a package declares slots (`slots:`), named in full as `<package>/<slot>` such as `scene/card`, where other packages' code runs inside its work, and fills slots with `contributes:`, as an attribute on one of a softcode package's objects or a plugin's class. Filling a package's slot makes it a dependency, and an install, update, batch or rollback is refused when a slot is missing, takes the other form, already has its one owner, or would be dropped while another package fills it. The package manager writes each attribute slot's contributions, in order, into the attribute the slot names, for `chain()`. The order is the admin's: a contribution always runs after those of the packages it needs, a new one goes last, and `@package/slot/order` or the arrows on the portal's Slots tab move the rest. `@package/slots` and `@package/slot`, and the Slots tab on the portal's Packages page, show the slots and who fills them.
- Package format 1.28: `styles:` lists a package's CSS files for its own portal content. The portal applies each package's CSS only inside that package's applications and widgets (`@scope`), stopping at another package's content placed inside it, and reads all of them from `/api/package-styles.css`, again after each package change. An install refuses CSS that would end that scope early (brackets that do not balance, or a comment, string or escape a browser would read differently), and the review warns of CSS that reaches past the package's content: at-rules other than `@media`, `@supports`, `@container` and `@starting-style`, `!important`, and `url()` and the other functions that load files. A hosted application's page gets the theme's tokens, and their changes, as a `:root` rule. `global_styles:` lists CSS files that apply to the whole portal instead; the review warns of each one, and they come before the scoped sheets.
- Bundled packages that let another package change their output declare slots, and the packages that change it fill them with a `TRANSFORM` attribute instead of attaching a `FILTER` attribute to the host's object: availability 1.9.0, finger 1.10.0, health 1.7.0, profile-handler 1.4.0, scene 1.31.0, staff 1.1.0, summary 1.5.0, time 1.10.0 and who-where 1.11.0 declare them; availability-alts 1.1.0, casefiles-scene 1.1.0, finger-picture 1.1.0, finger-profile 1.1.0, health-jobs 1.2.0, highlights 1.6.0, scene-availability 2.1.0, scene-help 1.1.0, scene-rooms 1.2.0, scene-safety 1.9.0, staff-status 1.1.0 and status 1.8.0 fill them. `@package/slots` lists them. Each host then runs any ``TRANSFORM`<point>`<name>`` a game sets on its object by hand, in name order. A game that set ``FILTER`<point>`<name>`` on one of these objects by hand renames it to ``TRANSFORM`<point>`<name>``: the hosts no longer read `FILTER` attributes.
- plus-config 1.6.0 declares the `plus-config/systems` slot, and the 32 bundled `-config` packages fill it with their ``SYSTEM`<NAME>`` attribute (each a minor version up). `+config` lists the systems in the slot first, then any ``SYSTEM`<NAME>`` set on the registry by hand or with `+config/register`.
- plus-help 1.10.0 declares the `plus-help/sources` slot, and the 38 bundled packages that add `+help` topics, and plus-config, fill it with their ``SRC`<NAME>`` attribute (each a minor version up). `+help` reads the sources in the slot, then any ``SRC`<NAME>`` set on the librarian with `+help/source`.
- Thirteen bundled packages declare a `<package>/hints` slot for the line another package adds to one of their messages (alts, availability, bboards, chargen, finger, info, jobs, relationships, roster, scene-safety, status, time and watch), and the `-help` and `-config` packages that add one fill it with ``HINT`<MESSAGE>``, or with a branch ``HINT`<PACKAGE>`` holding one ``HINT`<PACKAGE>`<MESSAGE>`` leaf for each message.
- More bundled registries are slots, each a minor version up with the packages that fill them: `finger/profile-fields` (a field's worked-out value is a `SHOW` leaf under it; achievements-finger), `census/kinds` (census-finger), `onboarding/steps` and `onboarding/notes` (onboarding-help, onboarding-chargen), `chargen/on-<step>` and `roster/on-<step>` listeners (chargen-jobs, roster-jobs), the exclusive `chargen/settings` (chargen-config), `relationships/lines` (relationships-scene, with `SHOW` and `LINK` leaves under the line) and `scene/details` (scene-safety, timeline), which the portal and `scenedetail()` read too. Each host also reads the entries set on it by hand.
- Ten bundled packages declare a `<package>/topics` slot for `+help` topics another package adds to theirs (achievements, autoset, availability, casefiles, census, finger, health, onboarding, relationships and scene), and their `-help` packages read the source from the help object and the objects the slot names. The 15 packages that add topics keep them, with their `SEE` and `LOCK` leaves, on an object of their own.
- Lore, the bundled `lore` package: who knows what. Staff define circles of knowledge with `+lore/circle`; each is a role and a wiki category, and `+lore/seal` makes the category's pages private wiki pages read by that role. `+lore` lists and reads in the game the pages a character may read, by the wiki's own `wikiaccess()`. Characters share what they know with `+lore/share` where the game allows it: who shares (staff, the circle's holders, or nobody), whether what you were told can be passed on, and whether sharing is done in person are `+config lore` settings, and each circle can set its own with `+lore/set`. A circle can carry an oath that whoever learns it must `+lore/swear` to first. `+lore/publish` makes a page or a circle public knowledge (with `@wiki/public`), and every grant, share, oath, release and publish is in a ledger staff read with `+lore/log`, along a timeline a screenful at a time. `+lore` shows its counts as tiles and each offer waiting on an oath as a callout, `+lore <page>` reads a page in a card under where it sits, with its callouts boxed and `+lore <page>=<number>` opening a spoiler, a circle can set a picture its pages open with (an `https://` address or a path on the game's own site), `+lore/circles` lists the circles one line each a screenful at a time and `+lore/circles <circle>` opens one with the pages in it, and `+lore/who` draws who shared a page with whom. `lore-help` and `lore-config` put it in `+help` and `+config`.
- The finger-picture package shows a character's picture in the top right of their `+finger` and `+oocfinger` card, fitted inside an area 14 characters wide and 6 lines tall and keeping its own shape, with the fields beside it: their portrait (`IMAGE`, described by ``IMAGE`ALT``), which the portal gallery's avatar sets. It is an `ifpicture()` section, so the web portal, terminals that draw pictures and MXP clients that draw `IMAGE` show it, and every other reader (Pueblo clients such as BeipMU, plain terminals, screen readers) gets the card without it. Finger 1.9.0 adds two filter points for packages like it: ``FILTER`FIELDS`<NAME>`` for the fields at the top of the card and ``FILTER`CARD`<NAME>`` for the whole card.
- A private wiki page can be listed, so players see that it exists without reading it. Its title shows to everyone who can read the wiki, in category listings, page lists and title search, as `(locked)` in game and with a lock on the web, and a link to it is drawn locked instead of red; opening it says it is restricted to its members, and its text, facts and history stay members-only. A lead of the page or a `wiki.admin` holder lists it with `@wiki/listed <page>=on` or the Listed switch on the page's members card in the portal; `@wiki/public` unlists it. A package lists a page with `listed: true` in its `private:` block (package format 1.27).
- A wiki link can name a heading: `[[Dragons#Where they live]]` opens the page at that heading, and `[[#Diet]]` jumps within the same page. `@wiki <page>#<heading>` and `+wiki <page>#<heading>` show only that section, from the heading to the next heading of the same or a higher level, and `wiki(<page>#<heading>, markdown)` returns it, or `#-1 NO SUCH WIKI SECTION`. A heading is matched by its text or its id (`{#id}` pins one), and `wiki(<page>#<heading>, section)` answers the heading as the page writes it. In `+wiki` (wiki-reader 1.10.0) the section's heading follows the page title.
- A wiki page can show another page, or one section of it, with `::: embed <page>[#<heading>]`. Each reader sees the embedded text only if they may open that page themselves, on the portal, in `@wiki` and in the link preview a visitor or a search engine gets; everyone else sees "Part of this page is hidden from you.", the text written inside the block, or nothing with `quiet`. A missing page, a missing heading and a hidden page look the same. The text inside the block may be any Markdown, such as a `::: warning` callout. Options add a linked line naming the page it is from (`source`), choose the heading line (`heading`), its level (`level=<n>`) and where the section ends (`until=any`), and `<name>="<value>"` fills the embedded page's `{{name}}` or `{{name|default}}` blanks as plain text. Embeds nest three levels deep, a page shows at most 16, and a loop ends in a line saying so. `+wiki` and `rendermarkdown()` answer an embed for whoever runs them, as `wiki()` reads, never showing a draft. `+wiki` (wiki-reader 1.11.0) puts a breadcrumb trail above an article, such as `Wiki > Articles > Dragons > Diet`, each place above the last a link back to it. The page's stored text, search, history and `wiki()` never hold the embedded text.
- Packages and themes name who made them. The package manager's installed list, the library and the install review show each package's authors, license and homepage as its manifest gives them, the batch review shows them for each step, the theme admin page shows them for a theme a package installed, and a player choosing a theme sees who made each packaged one. `@package/list` lists the installed packages with their versions, authors and licenses, and `@package/info <package-id>` shows one with its homepage, where it came from and when it was installed.
- Every function and command help topic names the release that introduced it (`since`), and the help export's `articles.json` carries it, so the documentation site can show "Since 1.0.3" under a topic. Topics that were in the 0.9.0 release say 0.9.0; the rest were dated by the release whose source first registered them. A new function or command must say `unreleased` (a test fails otherwise), and the release preflight refuses a release while any topic still does.

### Changed

- The .NET runtime packages move to 11.0.1, and Microsoft.Bcl.Cryptography, which Microsoft.Data.SqlClient brings in at 10.0.15, is held at 10.0.16 for a high-severity advisory (GHSA-jhxf-6qff-p2jg).
- The `help-export` branch carries this changelog as well as the help, so sharpmush.com shows it as a page and Sharpie can read it there.
- The bundled packages draw with the page forms: `+health` shows its figures as tiles (`stat()`), with each change since the days before in the success or warning colour, and health-jobs adds the staff load the same way; scene-safety's content warning and the note about a player's own lines and veils on joining a scene are callouts; an application in `+app` shows where it stands as steps (Write, Staff review, Approved) and what to do next in a callout; `+timeline` lists scenes along a timeline; `+info` and `+journal` listings and achievement plaques are cards; a job's staff-only notes and log entries carry badges; and the long lists of jobs, roster, timeline and info end in a pager whose previous and next pages are links.

### Fixed

- The portal's terminal connects when the game is published on localhost, as an all-in-one container on `http://localhost:28000` or `http://localhost:8080` is. It reaches the connection server through the portal's own `/ws`; only a development run, which names its separate connection server in `appsettings.Development.json`, goes elsewhere.
- jobs 1.22.1: `+job <#>` tells staff how to tick a checklist step (`+job/check <#>=<step>`) and untick it (`/uncheck`) under the job's checklist, and `+help jobs` says so too.
- Closing a character's sheet on Play no longer crashes the page. On a game without the highlights package, the portal asks for pose favourites once per page load instead of once for every scene it shows.

[1.2.0]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.6...v1.2.0

## [1.1.6] - 2026-12-08

### Added

- `callout(<kind>, <body>[, <title>])` draws a note beside a bar in its kind's colour, titled with the kind's icon and word: `note`, `tip`, `important`, `warning`, `danger` or `secret`, the kinds a wiki page's callout boxes take. A client without UTF-8 gets `|` and a letter for the icon, and a screen reader hears the title and body without the bar.
- `details(<summary>, <content>[, <otherwise>[, <options>]])` is a summary the web portal opens to show its content. A telnet client is sent `<otherwise>`, or the summary line alone. `{"open":true}` shows it open from the start.
- `card(<body>[, <title>[, <footer>[, <options>]]])` is a panel with a title in its top edge and a footer under a divider; the web portal draws it rounded, a picture at the start of the body across its full width. `{"background":"<tone>"}` tints it in a `tone()` colour, mixed into each reader's theme; a telnet client with 256 colours or more gets the tint with or without UTF-8, and a client with 16 colours or none and a screen reader get it untinted.
- `stat(<value>, <label>[, <note>[, <tone>]])` is one figure, bold, with what it counts under it and a note in a tone's colour.
- `steps(<current>, <list>[, <delimiter>[, <options>]])` shows the stages of a process, those before the current one done. The current one is its number or its name. A line too narrow for every stage reads "Step 2 of 4: Concept".
- `timeline(<options>, <when>, <entry>, ...)` and `ltimeline(<options>, <list>[, <delimiter>])` list dated entries along a line, one line to an entry; `{"layout":"spaced"}` puts a line between them, `{"layout":"across"}` lays them side by side where they fit, and `{"dates":"above"}` puts each date over its entry.
- `crumbs(<item>, ...)` and `lcrumbs(<list>[, <delimiter>])` show where a reader is as the path to it, its middle left out when the line is too narrow.
- `pager(<page>, <pages>[, <previous>[, <next>[, <output delimiter>]]])` shows "Page 3 of 7" between what leads to the pages either side, as the softcode writes them; given an output delimiter it returns the three parts as a list instead.
- `tabs(<options>, <label>, <content>, ...[, <otherwise>])` and `ltabs(<options>, <labels>, <contents>[, <delimiter>[, <otherwise>]])` are panes the web portal shows one at a time under their labels. Other clients get `<otherwise>`, or every pane under its label. `{"selected":2}` opens on the second.
- `decompose()` writes each of these back as the call that builds it.
- The web portal draws a `badge()` as a rounded pill in its colour, without the brackets, and a screen reader on telnet hears it without them too.
- Wiki pages draw boxes with `:::note[Title]`, `:::tip`, `:::important`, `:::warning`, `:::danger` and `:::secret` (`info` and `caution` are other names for note and warning): an icon and title in the kind's colour on the web, and a coloured bar in-game. Themes have a `secret` colour, chosen for each colour vision. `:::spoiler[Title]` stays closed until the reader opens it: a browser (the portal, Play) gets a show/hide in place, from `@wiki` and from softcode such as `rendermarkdown()`; other clients get one line naming it, which `@wiki` numbers and links to the new `@wiki/spoiler <page>=<number>` where the client shows links. A spoiler's text is left out of search results and of the page sent to link previews and crawlers.
- `+wiki <page>=<number>` opens a wiki page's spoiler, and in `+wiki` a spoiler's line is a link to it (wiki-reader 1.9.0). `rendermarkdowncustom()` takes a spoiler's number, which draws that spoiler alone, opened, and a ``RENDERMARKUP`SPOILER`` template that numbers the closed lines and draws them.
- A game can keep its own wiki in a repository as a wiki package (`kind: wiki`, package format 1.26). Its pages are the game's pages rather than a collection of their own, its pinned categories sit on the wiki home in the order `pin_order` gives, and a game has at most one. Any package page can be private with `private:`, naming a lead and members by character or role, and an upgrade keeps the members staff added. Two new options, `wiki_home_title` and `wiki_home_tagline`, set the wiki home's heading, by hand or from a package's `settings:`.
- A wiki package or a content pack can carry the pictures its pages show (`images:`, package format 1.26). Installing stores them with the game's media and points the pages at them; an upgrade keeps a picture that did not change. A new option, `wiki_home_image`, sets the picture behind the wiki home's heading, by hand or from a package's `settings:`.
- `ifpicture(<content>[, <otherwise>])` shows its content only to a reader whose client can draw its pictures where they are: the web portal, a terminal that draws pictures, and an MXP client that draws `IMAGE`. A Pueblo client, a terminal without pictures and a screen reader get `<otherwise>`, or nothing. On its own line in a `box()`, it is a section of the box: a `rule()` in it divides the box, and a reader who doesn't see it gets the box without it, with no empty line or broken sides.
- `@wiki/public <page>` makes a private wiki page public again, taking every member out at once. `@wiki/member` keeps a private page's last character lead, so a page could become private but never public again. A lead of the page or a `wiki.admin` holder runs it.
- In Play, a portrait in a channel or a page conversation, and a person in a channel's member list, opens a small menu: **Expand image** shows their picture full size, **Go to character** opens their profile page, **Peek profile** opens their sheet over the conversation, and **Page** opens a conversation with them. The menu finds the character by the line's object ID, so a display name such as `Name (alias)` still opens the right profile. Expand image is offered only when they have a picture (#3066).

### Changed

- The help file holding the HTML and media function topics (`html()`, `cmdlink()`, `sound()`, `image()`, `pane()` and the rest) is `sharpmedia.md`, named for what it covers rather than for Pueblo. Every topic in it keeps its name, so `help image()` finds the same text.
- Help "See also" lists link back: when one topic names a closely related one, such as `image()` and `figure()`, `if()` and `@if`, or `zone()` and `lzone()`, the other topic now names it too. Broad topics that many pages point to do not list every page that points to them.

### Fixed

- A `notice()` or `badge()` inside a laid-out table or box no longer reaches Pueblo and MXP clients as raw `<span>` tags when the layout is drawn again for the client.
- A screen reader hears a callout's kind and title without its icon, and a table holding a `badge()` or `notice()` as labelled values rather than drawn with its underline.
- A wiki page a reader may not read, such as a private page they are not a member of, opened from a link or its address says it is restricted to its members, instead of saying it does not exist and offering to create it. Lists, categories and search still leave it out.
- The MCP endpoint's replies match the output schemas its tools declare. `validate` and `complete` keep members that are empty (`"code": null`) instead of leaving them out, and `hover` and `signature_help` declare no output schema, so finding nothing is an empty reply rather than one an MCP client rejects. `document_symbols` and the language server's outline name an attribute tree by its whole name, ``FUN`X`` rather than `FUN` (#3039).
- A character who turned image filters off sees pictures without the theme's picture tone in Play, in the client's per-character area too, while another character on the same page keeps theirs (#3051).
- Play's terminal Settings menu scrolls when it is taller than the space left below it, and with the on-screen keyboard up (an iPad in landscape, after tapping **Input lines**) it fits above the keyboard, so **Input shortcuts**, **Clear terminal** and **Focus mode** stay in reach (#3053).
- Play's portrait menu reads the character's row again when it opens, so a picture changed elsewhere or a directory that could not be read earlier is up to date; **Go to character** waits for that read rather than opening a display name. **Page** from a sheet opened by a portrait keeps the character's object ID when they are not in the room, and a typed page with no object ID puts a name with spaces in quotes (#3066).

[1.1.6]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.5...v1.1.6

## [1.1.5] - 2026-12-07

### Added

- Play's Pages list shows the ten conversations heard from most recently; the rest are under Older conversations, one click away. A conversation can be archived from its header: it moves under Archived, keeping its pages, until a newer page brings it back to Pages. Opened from Archived, the same button moves it back. Kept with Play's settings (`portal.play` `archived_pages`), so an archived conversation stays archived after a reload and on another computer; each character's conversations are its own (#3018).
- `+scene/relocate [<id>]` moves a paused scene to the room you stand in, keeping its id, log, cast, invitations, cap and settings; nobody is moved, so walk everyone over as usual and `+scene/start` resumes it there. Only the scene's owner (or `scene.manage` staff) can, and only while it is paused. A scene's page in the portal has the same as **Move the scene to where you are** on a paused scene. A scene that leaves its room copy takes the copy with it at once (scene 1.30.0, scene-rooms 1.1.0) (#3024).
- A star beside each pose's time favourites it, reading a scene, watching it live or playing in it, with the highlights package's rules and the same favourites `+scene/fav` and the Highlights page use; pressed again it takes the favourite back. It shows only where the highlights package is installed and the character may favourite (highlights 1.5.0) (#3028).
- Tabs of one browser showing the same character share its game connection (#3019). A scene page or an application opened in another tab joins the session the first tab has open, with its recent output, instead of logging the character in again, and leaving that character in one tab no longer logs it out of the others. A shared worker holds the connection; a browser without one keeps a connection per tab, as before.
- A scene's story can leave out each pose's portrait, author's name or time, in Play, reading a scene and watching one live. The story's Show menu has them as three icons, lit while shown and dimmed while left out, and Game preferences › Play has the same under Scenes and conversations (`portal.play` `story_portraits`, `story_names`, `story_times`). The choice changes only how that reader sees the scene; a screen reader still hears who wrote each pose (#3020).
- A channel's or a conversation's view can hide each line's time (Conversation times), or read as the terminal does with Classic conversation lines: one line each, the name in it (`Name says, "hello"`, `Name waves.`, `Name pages: hello`), no portraits or headings. Both are icons in the view's header, lit while on, and in Game preferences › Play (`portal.play` `comm_times`, `comm_classic`) (#3021).
- In the client (Play several characters), only the character in front connects when it opens; the others wait on the rail until picked, or until **Connect all**. A reload connects again the characters the tab had connected and leaves out the ones logged out (#3016).
- A star beside each character on the account page (Account › Characters) picks the one the account signs in as; with none starred, its first (`portal.signin`). It decides a new tab and signing in again; a tab already playing a character keeps it (#3017).
- A package remote can read a private repository with an access token, such as a GitHub fine-grained token with read-only Contents access. **Admin › Packages › Remotes** takes the token when a remote is added, or from the key button beside one; the server reads the repository with it straight away and says how many packages it found, or why it could not: the repository asks to sign in, the token was refused (wrong, expired or revoked), or the token may not read the repository. Under each remote's name the list says whether it uses a token. The token is the secret `packages.remote.<name>`, stored encrypted and never shown again, sent only to the remote's own host over HTTPS; moving the remote to another URL or removing it removes the stored token. A token given from outside the game, as an environment variable or a file, stays until the operator removes it, and its remote cannot move to another URL or be removed while it does. A URL with a user name or token in it is refused.
- A browser tab that was away longer than the server holds its session (30 minutes) gets back what it missed. The game still disconnects the character when the hold runs out; the socket server keeps what the session was sent, and when the tab returns it shows it under **While this tab was away**, then **Away too long: disconnected at** with the time, then logs the character in again without the connect screen in between. Only that tab can, once, while the character could log in from where the tab is (its account may sign in, logins are open to it, the site is not locked out); a guest, the portal's background session, a logout, `QUIT`, `@boot` or a ban keep nothing. The tab can come back for at least half of `Replay:RetentionHours` after it lost its connection (12 of the default 24 hours; its resume token is renewed every half period while it is connected) and at most the whole of it. What is kept is at most `Replay:MaxFrames` (10,000) frames per session; when some of it is gone the tab is told so. A tab back within the hold keeps its session the same way: it gets the newest lines still kept under **Some lines from while this tab was away are no longer kept**, and stays logged in. Recalled lines play no sounds and raise no notifications.
- A character whose browser tab drops is said to have partially disconnected while the server holds the session, wherever connections are announced and to the character's other connections, once the tab has been gone ten seconds (a reload or a moment without signal says nothing). When the tab comes back the character has reconnected; when the hold runs out the partial disconnect is not said again, and a character with no other connection has disconnected.
- The browser client notices a connection that died while the page was in the background (a phone in another app, a network change) and makes it again by itself. It asks the server whether a quiet connection still works, at once when the page comes back to the front; one that does not answer is dropped and the session resumed, or logged in again when the server has let it go. A line typed meanwhile waits and is sent once the connection is back, never into the dead one. Play and the terminal say what is happening: checking the connection, reconnecting with the time to the next try and **Try now**, waiting for the network, how many lines wait, and **Reconnected.** for a moment after. The input stays usable throughout. Opening the terminal or Play while the server cannot be reached (it is restarting, say) goes the same way: it keeps trying, and logs the character in once it gets through, instead of stopping with an error. The socket server answers the browser's new `ping` frame (listed in what it reads, so an older socket server is never sent one).

### Changed

- The MarkupString packages move to 2.31.10, which reads stored values faster (plain text without a full parse, colour in one pass) and writes them with less memory; what is stored and read back is unchanged (#3061).
- Reading an attribute parses its stored value once, straight from the bytes, and writing one makes its stored JSON without a string between; what is stored and what is read back are unchanged. Measured on the bundled packages' attributes, decompression included: a read takes 10-15% less time and a quarter less memory, and a write 25-35% less time and 70-85% less memory (#3060).
- A browser tab that drops is held for 30 minutes before the game disconnects its character (`Session:GraceSeconds`, 1800; it was 120 seconds). A tab back within that time carries on in the same session, with nothing missed; the character is said to have partially disconnected after ten seconds and to have reconnected when it returns.
- LightningDB 0.24.0. It carries the same LMDB 1.0.1 library as 0.23.1, so worlds on disk are unchanged. `LightningEngineBenchmarks` measures the binding on its own (point reads, cursor and duplicate scans, single and group commits).
- Updated NuGet dependencies to their latest minor and patch releases: TelnetNegotiationCore 4.15.0, TUnit 1.90.3, FusionCache 2.10.0, MudBlazor 9.14.0, NATS.Net 3.4.1, OpenTelemetry 1.21.0, ModelContextProtocol 2.4.0, Scriban 7.6.1, Serilog 4.4.1, SkiaSharp 4.159.0, Testcontainers 4.17.0, plus patch releases of JsonPatch.Net, Microsoft.Build.Utilities.Core, Microsoft.IdentityModel.Validators and StbImageSharp.
- Updated NuGet dependencies to their latest major releases: Quartz 4.9.2, MailKit 5.0.0, Npgsql 11.0.0, Microsoft.Data.SqlClient 8.0.0, MySqlConnector 3.0.0, YamlDotNet 18.1.0, NSubstitute 6.2.0, Serilog.Extensions.Logging and Serilog.Settings.Configuration 11.0.0, System.Linq.Async 7.0.1, System.Security.Cryptography.Pkcs 11.0.0, OmniSharp.Extensions.LanguageServer 0.19.11 and Microsoft.CodeAnalysis.CSharp 5.12.0. Building SharpMUSH's source generators now needs a compiler at least as new as the one in the .NET 11.0.100 SDK.

### Fixed

- `objmem()`, `playermem()`, `playmem()` and `size()` count what objects hold: the bytes of the name, of each attribute's name and value (colour as the ANSI codes that draw it) and of each lock's name and key. They answered 0 for everything. `playermem()` adds up every object the player owns, as `size()` type 0 and `playmem()` do; `size()` type 1 counts names only. A name that is no player's makes `playermem()` return `#-1 NO MATCH` without a message, as in PennMUSH (#3059).
- A time zone hidden with `+timezone/hide` stays hidden from the time package's Clock and the other objects of the package's owner: the player now owns their `TZ` attribute. A zone hidden before this version is covered the next time it is set
- `entrances()` and `@entrances` list the rooms whose drop-to is the place, as PennMUSH's do. `@entrances` draws the entrances as a titled table in the game's look: each one's kind (exit, home or drop-to) in its theme colour, the room an exit is in, and the totals by type. It says "Nothing found." when there are none.
- `visible(<object>, <victim>)` asks whether `<object>` can examine `<victim>`, as PennMUSH's does; it answered whether `<victim>` was hidden from it.
- `entrances()` and `@entrances` list the things and players whose home is the place as well as the exits that lead there, and someone who neither oversees the place nor holds See_All or Search sees only the entrances they can examine.
- `conn()` answers whole seconds. `lwho()`, `lwhoid()`, `lports()`, `xwho()` and the rest of the WHO functions list the newest connection first, as `WHO` does.
- `rnum()` searches the caller's own location and the enactor without needing to examine them, and `lsearch()` and `lsearchr()` say "Nothing found." when they find nothing.
- `@cpattr` and `@mvattr` from an attribute you may not read say `Permission denied. You cannot read the <attribute> attribute on <object>.` instead of saying it is not there.
- `@chown object/attribute=player` changes that attribute's owner, as `@atrchown` does, and `@atrchown` finds the new owner by player name wherever they are.
- Refusals say why in four more places: `@desc` and the other attribute commands on an object you do not control say `Permission denied. You do not control <object>.`, as `@set <object>=<flag>` and `@name` now do; setting an attribute flag only staff may set names who may set it; writing an attribute you may not change on an object you control (one locked by another player, say) says `Permission denied. You cannot change the <attribute> attribute on <object>.`; and `@tel` to a place it cannot find says so once instead of twice (#3050).
- `default()`, `edefault()`, `udefault()`, `message()`, `@message` and `mapsql()` no longer read or run an attribute the caller may not read. They return `#-1 NO PERMISSION TO GET ATTRIBUTE` instead (`@message` says `Permission denied. You cannot read the <attribute> attribute on <object>.` and sends nothing); PennMUSH gives the default there. Before, a player could read or run any attribute on another player's object through them.
- An object reads an attribute that its owner created on someone else's object, as in PennMUSH: `u()`, `get()`, `lattr()`, `indexed()` and the rest no longer refuse it with `#-1 NO PERMISSION TO GET ATTRIBUTE`. Every branch above the attribute must be readable too. A MISTRUST object, and a viewer that NOEXAMINE keeps out under `protection_flags`, do not get this.
- Royalty and holders of the See_All power read `mortal_dark` attributes on objects, as in PennMUSH: `get()`, `lattr()`, `examine`, `grep()`, `indexed()` and the rest no longer hide them. An account's `mortal_dark` attributes stay for `game.wizard` holders only.
- After an update, the portal's stylesheets are fetched again even by a browser that keeps them without checking, as Safari's installed web apps (Add to Dock, Add to Home Screen) can. The portal links them under a path that names the build, so a new build's pages no longer show with an old build's styling (#3027).
- Escape closes an open portal menu (the format menu, a row's menu, the language picker, Play's terminal settings and the like) even when focus is still in a text field or the terminal, as it is after opening the format menu or clicking a button in Safari. Before, the key went to the field and the menu stayed open. With one menu open over another, Escape closes only the one on top (#3026).
- A command recalled from the history with Up or Down in Play (the terminal's input box, and the composer in Command mode) has the caret at its end, ready to edit or send. Up used to leave it at the start.
- `schemacheck()` says when a `rows_field` or `src_field` is not text (a list, an object, a number), instead of reporting it missing. It names a key in the data answer; the portal cannot load a schema that puts anything else there.

[1.1.5]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.4...v1.1.5

## [1.1.4] - 2026-12-02

### Added

- An application's traffic can be logged to the browser's developer console, one browser at a time. Admin › Applications › Debugging › "Log traffic in this browser" turns it on for an application (or `SharpMUSH.appTraffic.on('slug')` in the console, for anyone); the application's page says it is on and offers Stop logging. Each HTTP request is shown with what was sent, what came back and how long it took, and a request to a softcode route also carries its softcode trace (`dbg/verbose` lines for the objects the character controls). Play packages are shown with whether the application received them, and if not, why. A hosted page's bridge messages are shown, with refusals explained. A schema field marked `"private": true` has its value masked, in the trace too.
- In an application's traffic log, the softcode trace shows each line's output in colour: the `3` of `#5! add(1,2) => 3` in blue, an error (`#-1 …`) in red, both in bold. The rest of each line keeps the console's own look.
- The command palette (Ctrl+K, or the search button) offers Show the background terminal to a signed-in player. It docks a read-only terminal along the bottom of the window showing what the portal's own connection for the character receives, such as the output of a command an application runs. Hide the background terminal, or the close button on its bar, hides it.
- New-mail pop-ups in the portal close by themselves after 10 seconds, held open while the pointer rests on one. A player who wants them to stay turns off Game preferences, Notices, "New mail pop-ups close by themselves" (`portal.notices`). The unread count on the Mail icon stays (#3004).
- Play's terminal settings have Show input examples, on unless turned off. Off, the empty main input box shows no example commands and a channel's or conversation's box no "Message …" hint; the boxes keep their labels for screen readers. Kept on the account (Game preferences › Play), or in the browser for a guest.

### Changed

- The C# plugin template builds against the 4.1.0 plugin contract packages, now on nuget.org. The Scene, World and Discord plugin interface packages carry the AGPL licence and the repository link (1.0.1).

### Fixed

- The portal's mail list and message page open and delete a message by its id. When an earlier message was deleted since the list was read (in another tab, or with `@mail` in the game), the message's number names another message, and opening or deleting it says the message has moved instead of acting on that other message. `GET` and `DELETE api/mail/{folder}/{number}` take the id as `?message=`; `DELETE` requires it.
- The all-in-one image (Fly.io, Railway) runs the game's processes with the `app` user's own home directory instead of root's, so browsing a Git package remote such as SharpMUSH Official no longer fails with `failed to stat '/root/.gitconfig'`.
- `help/query <query>` and `help/query/brief <query>` search the help text by words and phrases, as PennMUSH's do, and `news/query` and `ahelp/query` (`anews/query`) search their own files the same way. The query syntax is PennMUSH's (SQLite FTS5): words and quoted phrases, a `*` prefix, `AND`, `OR`, `NOT`, parentheses and `NEAR()`. Without `/brief` each match is listed with a few words of its text around the matches, underlined. See `help query`.
- A schema application in Play's sidebar, or in its tab of the phone Room sheet, shows its title once. Its section headings keep their usual padding inside the sidebar card.

[1.1.4]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.3...v1.1.4

## [1.1.3] - 2026-12-01

### Added

- Admin › Config › Listings lists the game on mu*index and on the Intermud-3 network. It submits the game's address to mu*index, follows the listing from queued to listed, links to mu*index's claim page, and can ask mu*index not to crawl. Joining Intermud-3 registers the game's `mud_name` with the `*i4` router for good (a game still under the default name is not joined) and answers `who` from other games; the router's password is kept as the secret `intermud.password`. `SHARPMUSH_MUINDEX_URL` points the server at another mu*index.
- MSSP reports `CREATED` as the year the world was created (an imported PennMUSH database keeps its own), `WIKI` as the portal's wiki, and `I3` in `INTERMUD` once the game has joined Intermud-3. The MSSP page has a `DESCRIPTION` field for a sentence or two about the game, and a value set for `CREATED` or `WIKI` there is reported instead of the server's. Empty fields show an example in grey.
- Play's terminal settings have a Max picture size, for pictures the game sends without a size (as a Discord image arrives): no side of one in the game output or a channel view is longer than that many times the output's font size (20 unless changed, up to 100), and none is wider than the output. A picture given a size keeps it, and a box's picture its place in the box. Kept in the browser. A picture sits on its line of text, standing up from the baseline, in channel views as in the game output.
- The mu*index card on Admin › Config › Listings takes the claim token from mu*index's claim page and publishes it in MSSP as `MUINDEX CLAIM`, where mu*index looks for it; Remove takes it out again once the game is claimed.
- The Discord bridge brings stickers into the game as pictures (`Sticker: <name>` for a client that shows none), shows a member's custom server emoji as the emoji's picture (`:name:` for a client that shows none), and shows an attached image as that picture, linked to the file.

### Changed

- The engine version is 1.1.3.
- The web portal's out-of-band packages are GMCP: a portal connection that sends one shows `gmcp` in `terminfo()`, can list modules with `Core.Supports.Set`/`Add`/`Remove` (read by `gmcpsupports()` and honoured by `oob(…,supported)` and `@oob/supported`), and has its `Core.Ping` answered, as a telnet client does.
- A line from Discord keeps a member's custom server emoji when it replaces their message, and a picture from the game (`image()`) reaches Discord as its address, which Discord shows, instead of Markdown it does not draw. A message with files attached stays in the channel instead of being replaced, since Discord deletes a message's files with it.
- Web links in the portal's terminal and channel lines are underlined in the accent colour, and a picture in a channel line fits the column.
- The update agent is published on Docker Hub as `sharpmush/sharpmush-update-agent`, under the same tags as the other images (`dev` from main; the version, `latest` and its minor and major tags from a release). One-click installs and `docker-compose.update-agent.yml` pull it instead of building it, so `docker compose pull` no longer fails on it, and watchtower keeps it up to date.

### Fixed

- MUSHclient keeps its line breaks. It accepts MXP and answers the Pueblo hello by default; the MXP offer now goes out before the hello, so MUSHclient accepts MXP first, and a client already in MXP is not sent the Pueblo start sequence, whose `xch_mode=purehtml` made MUSHclient start a line only at `<BR>` and ran every MXP line into one. It stays in MXP (TelnetNegotiationCore 4.13.9).
- A theme chosen for the character being played shows on every page after the tab has been on `/client`. Only Play, once it has shown several characters, keeps the page in one character's theme; every other page follows the character being played, including one opened straight from the address bar.

[1.1.3]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.2...v1.1.3

## [1.1.2] - 2026-11-30

### Changed

- The engine version is 1.1.2. The bundled packages that name a staff level with `privilege:` require SharpMUSH 1.1.2 or newer (`requires_server: ">=1.1.2"`), since 1.1.1 installs them without the level's role.
- The bundled packages' portal routes (achievements, bboards, casefiles, chargen, highlights, jobs, multidescer and notifications) run their package's routines with `@trigger/inline/quiet` in place of `@force`. Their answers are unchanged.
- `help puppets` shows how to send what an object hears to other players with AUDIBLE, `@forwardlist` and `@prefix`.
- `@forwardlist`, `@debugforwardlist` and `@mailforwardlist` accept `me`, `here` and names as well as dbrefs, and store the objid each one finds (`help compatibility commands`).
- The softcode skill tells package authors to give an object that needs staff reach `privilege: admin` (or `staff`, `builder`) in place of `flags: [WIZARD]`.
- The softcode skill gives `requires_server: ">=1.1.2"` as the server floor for a package that uses `privilege:`.

### Fixed

- The wiki category decoder's allocation tests no longer fail now and then in CI: each measures several decodes and keeps the least, since the runtime sometimes charges a thread an extra 8 KB block while other threads allocate.
- A PUPPET relays what the server tells it, such as command output, `Huh?` and refusals, to its owner as `Name> ...`, as PennMUSH does, unless the two share a room and the puppet is not VERBOSE. A whisper to a puppet always reaches its owner, even in the same room.

### Added

- Package objects can say the staff level they work at with `privilege: admin`, `staff` or `builder` (package format 1.25). The installer gives the object the role that level is on the game (Wizard, Royalty or Builder, or Immortal, Wizard or Architect under RhostMUSH's levels), the review screen shows it, and switching staff roles in setup moves every installed object to its new role. A WIZARD HTTP or event handler moves with them, so it can still `@force` the package objects built on it. The bundled packages use `privilege: admin` in place of the WIZARD flag, so their objects keep working for immortals.
- The setup wizard's staff roles step labels SharpMUSH's roles Recommended and PennMUSH compatible, and notes that RhostMUSH's levels are for administrators who already know them.
- `dbg[/verbose][/puppet] <command>` runs a command and shows the player the DEBUG output of every object they control that it reaches, through `@dolist`, `@wait`, `@trigger` and `$`-commands, with no flag set; `/verbose` adds each command they run, `/puppet` what they hear. The trace ends when nothing it queued is left, after 5 minutes, or at `dbg/stop`, and its output goes only to the connection that typed it (`help dbg`). Staff who manage packages can run it from the portal with **Capture debug output** on an installed package, which runs it on the background terminal and shows the output to copy (`help debug`).
- DEBUG and VERBOSE lines come in the reader's theme colours: the `#dbref!` or `#dbref]` marker and `:`/`=>` dimmed, function names, commands and substitutions coloured as in a `sharp` code example, matching brackets coloured by depth and in bold, and the result in bold, or in the error colour when it is an error. The text is unchanged, so a reader without colour sees PennMUSH's lines (`help debug colours`).
- `cmdmenu(<string>, <command>[, <label>, <command>, <label>...])` makes a menu of commands, each followed by its label (`help cmdmenu()`); `lcmdmenu(<string>, <commands>[, <labels>[, <hint>]])` takes them as two `|`-separated lists, with a tooltip. Mudlet and MUSHclient run the first on a click and list them all on a right-click; the portal lists them all on a click; Pueblo gets a link to the first, and BeipMU also lists them all on a right-click. It is open to everyone, as `cmdlink()` is. MXP and Pueblo output comes from MarkupString 2.31.9.
- ``PLAYER`CONTEXT`` (*objid*, *cause*, *contexts*) is raised when a connected player's context stack changes: `@context/push` or `/drop`, or a typed `$`-command or `@input` line that put a system on top. A handler can send the player's client what `context()` now puts first (`help player events context`).
- The gmcp package (1.1.0) has a Commands module: `Char.Commands.List` is what `context()` puts first (label, line, ready, urgent, system, info), sent on connect and on ``PLAYER`CONTEXT``; `Char.Commands.Words` is the commands the player may run plus the master room's `$`-command words, for Tab completion; a client asks for both again with `Char.Commands.Get` (`+help gmcp commands`).
- The Mudlet interface the server ships (1.1.0, offered by gmcp-mudlet 1.1.0) shows those commands in its panel, sends a ready one on a click, puts one that still needs a slot filled on the command line, and adds the words to Mudlet's Tab completion.
- `@sockset <descriptor>=speakergmcp,<package>` makes the engine send that GMCP package, with the speaker's objid as its body, just before each line someone said, posed or emitted, and each channel line and page (`help @sockset connection options`).
- The gmcp-beip package (bundled, not installed) adds what is BeipMU's own: the speaker's portrait beside each line they speak (`beip.line.id` through `speakergmcp`, answered with `beip.ids` from the gallery's portrait), gmcp's vitals and status as a stat pane (`Beip.Stats`), and a portal page docked in the client (`WebView.Open`) (`+help beipmu`). gmcp calls a `` HOOK`GMCP`CHAR`<NAME> `` on the event handler whenever it sends Char, which the stat pane uses.
- After a connection is sent Mudlet's editor (`IRE.Composer.Edit`), the lines the editor types (`*s`, or `*q` and its answer) run no command; the saved text arrives as `IRE.Composer.SetBuffer` on ``SOCKET`GMCP``, and ``SOCKET`EDITOR`` (*descriptor*, *action*, *player*) is raised when the editor closes, `saved` or `cancelled` (`help oob editor`).
- `+edit <object>/<attribute>` (gmcp-mudlet 1.2.0) opens an attribute in Mudlet's own editor and stores what is saved there as written, never evaluated. A wizard object, the Mudlet Editor, reads and writes it as the player who typed +edit (`objeval()`), so it opens only what they could read and saves only what they could set (`help edit`). One attribute is open at a time on a connection; closing the editor without saving, `+edit/cancel` or the connection closing lets it go, and an empty save stores an empty value.
- Scenes (scene 1.29.2): say, pose, semipose and @emit typed in a room reach the room as speech from the speaker, so a client that shows who spoke a line (BeipMU's portraits) shows it for them, and the room's Speech lock refuses them as it does without the scene package; a refused line is not recorded.
- Typing indicators (bundled packages `typing`, `typing-help`, `typing-config` and the `typing-scene` bridge, installed at first boot). A client says over GMCP when its player starts and stops typing (`Client.Typing {"is":true,"since":<ms>}`, repeated every 10 seconds, and `{"is":false}` on send, on clearing the line and after 10 seconds idle), and each connected player in the room who can see the typer is sent `Client.Typing.Local`: a list of entries with the name, objid, an opaque `session` per connection, `is`, `since` and `ttl`. With the Scene plugin, the members focused on the typer's scene are sent `Client.Typing.CurrentScene`, each entry with the scene's id. Nothing is stored; the handler is ``SOCKET`GMCP`TYPING``, so other packages can hear the same message beside it. Two account preferences turn sharing and seeing off. The portal's Play page sends typing from its terminal and composer and shows who is typing above each. That line keeps its height while empty, so a typer coming and going never moves the input or the scroll; a player who turned off seeing typing gets no line. **Game preferences** lists each group of preferences, and each opens on a page of its own (`/settings/preferences/<package>/<group>`). The portal's WebSocket accepts `{"type":"oob","package":"Client.Typing","data":{"is":false}}` frames from the browser and hands them to softcode as ``SOCKET`GMCP``.
- An application's data reply can answer `"shown": false`, and its widget then draws nothing for that character: no card, no empty state, no gap. The Application builder's widgets take **Who sees it** on the values step: every character, characters with a role, characters without a role, characters with a permission, characters without a permission, or characters who pass a lock key. It is checked against the character a profile or name card shows (on other layouts, the viewer), so a character sheet on profiles can skip staff with "Characters without a role: wizard". It is kept as the user lock ``APP`<SLUG>`` on the app's holder (#2937).
- The graph functions also walk JSON graphs (`help graph functions json graphs`): an object with a key for each node holding its links, or holding an object of links with fields of their own. `graph_json()` writes the graph a link attribute describes as one, `json_graph_reach()`, `json_graph_path()` (costs from a link field), `json_graph_fold()` and `json_graph_components()` walk it with the same orders and loop rules, and `json_tree_graph()` makes a JSON graph from a JSON tree, each node named by its JSONPath. Arguments after a graph function's last one reach its attributes after their own, %1 onward for the link attribute (`help graph functions extra arguments`).
- `graph_components()` splits a graph into the groups its links join, whichever way the links point, so softcode can find separate clusters and nodes nothing links to (`help graph_components()`). `help graph_reach()` shows how to list every node, isolated ones included, by passing all of them as starts.
- Graph functions walk trees and graphs kept in attributes (`help graph functions`). Each takes a link function that returns what a node links to, and the engine keeps the visited set, the order and any loop. `graph_reach()` lists everything the starts lead to in `bfs`, `dfs`, `post` or `layers` order, with or without the starts, to a depth, one level per line or through a format function. `graph_path()` finds the way with the fewest links or, given a cost function, the lowest total, to the nearest of several targets. `graph_fold()` builds a result for each node from its children's (or, with `down`, its parents'), with an optional second value carried beside it, so one walk gives `tree()` a drawing with totals in it. `json_walk()` visits every node of a JSON tree under whatever key holds its children, with each node's level, place and JSONPath. A loop in a walk that cannot have one is named: `#-1 CYCLE A B A`.
- Avatars cross the Discord bridge. A line posted in Discord carries its speaker's portrait (the character's visual `IMAGE`, served from `mud_url`) as the webhook post's avatar; a member's line from Discord carries their Discord avatar when the character has no portrait. In the game, the portal shows a line from Discord with the character's portrait, else the member's Discord avatar (discord-channels 1.4.3). A picture Discord could not fetch (no `mud_url`, a private or local address) is left out. `FeedSend.Picture` gives a line the picture it came with from outside, which taps get as `%<picture>`.
- Staff set the order of the category cards on the portal's wiki home with **Wiki home order** on the wiki admin page (`/admin/wiki`): drag a pinned category or move it with its arrows, then **Save order**. A newly pinned category goes last, and `@wiki/pin` lists the pins in that order. The API is `PUT api/wiki/categories/pin-order` (wiki.admin), and `api/wiki/navigation` carries the order as `pinnedOrder`.
- `+compose` writes a mail message a line at a time from any client (bundled package `mail-composer` 1.0.0, offered ticked at setup). It asks who it is to and the subject, or takes them as `+compose <players>[=<subject>]`, then takes the message line by line, nothing in it evaluated, with `.proof`, `.edit`, `.insert`, `.delete`, `.to`, `.subject`, `.urgent`, `.send`, `.quit` and `.abort`. It sends as the player with `@mail`, so signatures and mail locks apply. The draft is kept on the character through `.quit`, a disconnect or the end of the session, and `+compose` goes on with it (#2553).
- Mail conversations. Every message has an id that all its copies share, however many players it went to, and belongs to a thread: a new message starts one and a reply joins the thread of the message it answers. `@mail/reply <msg>=<text>` answers the sender and `@mail/replyall <msg>=<text>` the sender and everyone they addressed (an alias stays an alias), under `Re: <subject>`; `/quote` adds the original below; both take a message's id in place of its number. A message number in `@mail`'s player list (`@mail 3=<text>`) replies as PennMUSH's does. `@mail/thread <msg>` or `@mail/thread <id>` lists a thread, each message in it you sent or received with each reply under the message it answers, and `mailthread()` returns a message's thread id. ``MAIL`RECEIVED`` passes the thread id as `thread`, and a reply reaches `MAILFILTER` with `R` in its flags. The portal's Reply and Reply all send in the thread, and a message's page shows its conversation laid out the same way. World format 3: mail already stored gets its ids when the server first opens the world, the copies of one send sharing one, and a 1.1 server then refuses the world.
- The portal's **client** (`/client`) is Play for several of your characters at once, opened from **Play several characters** at the end of Play's sidebar (shown to an account with more than one character). The client connects every one of the account's characters (up to 8) and the rail lists them, each with its unread count; a click brings one to the front, connecting it first when it is not, and the others stay logged in with their own output, channels, pages and unsent line. Another click can follow at once: a click made while a character is still coming to the front is played next, and of several only the last. A theme's entrance (cards rising in) plays when the page opens, not on each switch, and Play keeps its layout across a switch (a collapsed Here and Exits column stays collapsed instead of sliding shut again). Switching characters does not count against the sign-in rate limit. The page keeps the theme of the character the tab started with; the character in front shows its own theme on Play's card and widget column. `api/comm` takes `?character=<objid>` for any of the account's characters.
- Gallery moderation options, all off by default (`@config gallery`, #2879): `gallery_consent_text` asks every uploader to accept the game's terms and keeps who accepted them, when and the text with the image; `max_gallery_megabytes` limits the space a character's images take; `gallery_limit_skips_official` leaves official art out of both limits; `gallery_portrait_approval` makes a player's new portrait wait for staff, who approve, decline or clear portraits at `/admin/portraits` or in the image viewer (events ``GALLERY`SUBMIT`` and ``GALLERY`PORTRAIT``); `gallery_staff_only` leaves every gallery change to staff who hold `media.admin`. Staff can mark any image official art.
- A softcode package lists the commands it adds under `commands:` (package format 1.24): each names the command, the object and the attribute it runs. The installer adds and hooks them, the server adds them again on every start, and uninstalling removes them, so a package needs no `STARTUP` `@command/add` and `@hook`. The review screen lists them, and an apply naming a built-in command or another package's command is refused. The bundled packages with commands use it: achievements 1.1.0, alts 1.6.0, autoset 1.2.0, availability 1.8.0, bboards 1.11.0, casefiles 1.1.0, chargen 2.11.0, finger 1.8.0, health 1.5.0, info 1.6.0, jobs 1.21.0, multidescer 1.2.0, onboarding 1.4.0, plus-config 1.5.0, relationships 1.6.0, roster 1.7.0, scene-safety 1.7.0, softcode-editor 1.3.0, status 1.7.0, summary 1.4.0, time 1.9.0 and watch 1.7.0.
- Portal applications can follow the tab's play connection (plugin contract 4.1.0). A compiled component gets a cascading `IPlaySession` with who is playing, the connection, the room and the out-of-band packages the server sends that character, limited to the packages its application declares in `Subscribes`; a hosted page declares `subscribes` in its `ui.json` and gets the same events over its bridge (`play-subscribe`, `play-event`). `PlayPackage.Read<T>` reads a payload by its `"v"` version and never throws on extra, missing or mistyped fields. See `docs/design/play-events.md`.
- The `SharpMUSH.Implementation.Generated` analyzer package warns (`SHARPMUSH001`) when a compiled application names one of the engine's `sharp.*` packages in the play packages it reads, and points it to `IPlaySession.State` and the `PlayStateChanged` and `PlayReset` events, which carry the same data.
- The engine sends portal connections `sharp.play` with the character, its name and its room on login, on resume and on every move.
- `@message` and `message()` take `/say`, `/pose`, `/semipose` or `/emit` (in `message()`, `say`, `pose`, `semipose` or `emit` among its switches): the message is that kind of speech. The speaker, the enactor with `/spoof`, must pass the Speech lock of where they speak, which LOUD passes, and recipients hear it as a say, pose, semipose or emit rather than a `@pemit`, so `@listen`, ^-patterns and AUDIBLE objects treat it as speech.
- The Scene System's interfaces and models (`ISceneService`, `ISceneServiceBehavior`, `ISceneSystemBuilder`, the scene models) are in their own assembly, `SharpMUSH.Plugins.Scene.Abstractions`, shipped in `plugins/scene/` and packed as a NuGet package. A plugin that builds on the Scene plugin references that alone, not the plugin; `examples/plugins/scene-behavior` does. The plugin template describes the same split for a plugin of your own.
- The World and Discord plugins have interface assemblies too. `SharpMUSH.Plugins.World.Abstractions` carries `IWorldMaps`, which reads stored maps, places and where a room stands. `SharpMUSH.Plugins.Discord.Abstractions` carries `IDiscordClientHandler` for attaching to the bot's gateway client, `IDiscordMessages` and `IDiscordLinkedAccounts`. Each ships in its plugin's folder and is packed as a NuGet package.
- A plugin that names another under `dependencies` in its `plugin.json` resolves that plugin's assemblies from the other plugin's own load context, so it can use the other plugin's types: a plugin can add a Scene System behavior with `ISceneSystemBuilder.AddBehavior<T>()` (`examples/plugins/scene-behavior`). A plugin another loaded plugin depends on is not unloaded or reloaded under it, and a plugin whose declared dependency is present but did not load is not loaded either, with a reason naming that dependency (#2880).
- Play's terminal settings offer **Export log…**: it saves the last hour, day or week, everything saved, or two times you choose, as plain text or as a web page with the game's colours, with or without each line's time. With the saved log off it exports what the terminal holds now, and a warning mark says so.
- Preferences a player chooses for themselves follow them to every computer. A package declares preference groups in its manifest (`preferences:`, format 1.21): each group is kept on the account, shared by all its characters, or on each character, and each key has a type (text, number, integer, boolean, choice or json), a default and limits. The values are attributes, ``PREF`<PACKAGE>`<GROUP>`<KEY>``, that softcode reads and sets like any other. `api/preferences/{group}` reads, sets and resets the signed-in player's values for portal applications, and the portal's Settings has a Game preferences page.
- A `json` preference is stored with the version of its shape, `{"version":<n>,"value":<the JSON>}`, so a package (or the portal) that changes the shape can tell an older value and move it on. A json key declares its version with `version:` (format 1.23, 1 unless given); a value stored without one counts as version 1. `api/preferences` reports each json value's `version` and the key's `declaredVersion`, and a write may name `versions` to keep a value in its older shape. Play's channel groups are stored this way.
- `default()` reads an account's attributes, `#acct:<key>`, as `get()` does.
- An account's characters set and clear its attributes. An attribute staff lock with a write key or a `wizard` or `locked` flag (`@attribute/access/retroactive <attribute>=wizard` flags every copy) stays theirs.
- A write key (`@attribute/lock/write`) now decides who writes its attribute: failing it refuses the write, clear or flag change even to whoever controls the object. Only God and `game.override` pass every key.
- Theme packages (`kind: theme`, package format 1.22) ship portal themes: colours, style choices, a stylesheet and the pictures it shows. Installing one from Admin → Packages adds its themes for players to choose and staff to make the default, a new version replaces them, and uninstalling removes them. The review screen shows each theme with a swatch. Packaged themes are read-only in the Themes editor; duplicate one to change it.
- Play's echo and its Hide pages and Hide channel messages settings are kept on the account, as the preference group `portal.play`, so they follow the player to every computer and character; a tab open elsewhere picks up a change when it comes back into view. Values a browser kept before move to the account the first time it has none. The width, the input box's height and the panels stay per browser. No package may use the id `portal`.
- Play's **Alerts…** (terminal settings) keeps rules on the account that colour or style a line, or only each place a rule matched or one group of it, play a sound or raise a browser notification when a new line from the game matches whole words, contained text, a line start, a wildcard pattern or a regular expression, in every line or only pages, channel lines or the rest. Bold, italic, underline and strike-through are buttons beside the colour. Under Advanced, a rule can paint the text instead of tinting behind it, show other text in place of what it matched (`$1`, `${name}`), hide the line, or skip the rules after it. A frame alerts once: the page keeps the number of the last frame that alerted beside its resume point, so a reload or a reconnect that replays frames never alerts twice, and a restored screen is coloured but quiet.
- Alerts' **Try a line** reads the sample as other output, a page or a channel message, so a rule kept to pages or channels can be tried before it is saved.
- Channel groups on the portal's Play page: sidebar categories that fold their channels away and open as one view of all their lines, each run led by its channel's name and edged in its colour (picked per channel, or Auto), with a picker for the channel to talk on. Made, renamed and removed from the sidebar's Browse mode or the view's header; a folded group shows its channels' unread lines added together; kept on the account.
- Play's terminal settings menu has **Input shortcuts**: a function key or number pad key runs a command line, a short lead the player picks sends the rest of a typed line to a channel (never `:`, `;` or `"`), and a line starting with the escape character (`/` unless changed) skips the leads and goes as typed. They are kept on the account with Play's other settings (`portal.play`: `shortcuts`, `channel_leads`, `escape`), in the browser for a visitor not signed in.
- Play's channel, channel group and conversation views take several lines: the input box grows to Play's **Input lines** setting, Enter sends, Shift+Enter starts a new line, and each line goes to the view's channel or person as typed (#2893).
- scene 1.28.0: `+scene/invite <id>=<player>[,<player>...]` invites several players at once, answers for each, and tells each one they were invited, with the scene's title and time. `+scene/uninvite <id>=<player>[,<player>...]` withdraws invitations, and `+scene <id>` lists who is invited. Only invited players may RSVP to an invite-only scene. `scene(<id>,invited)` lists the invited players and `sceneuninvite()` withdraws one.
- scene 1.28.0: `+scene/schedule/private`, `/invite-only` or both make a scheduled scene private, invite-only or both in the command that creates it, so it is never readable or joinable by others first. The portal's Schedule form uses them.
- scene 1.28.0: `+scene/go` to an invite-only scene takes only its members, the players invited to it, staff who manage scenes and wizards, the same lock as joining it.
- `scenecreate()` takes `<public>` and `<joinpolicy>` arguments, stored with the new scene in the same write, so `+scene/schedule/private/invite-only` never shows the scene to anyone first.
- Apps can ask for a new scope, `scenes.read` ("Read your scenes" on the Allow an app page): with it, an app such as a desktop client reads the scenes its character can read through `api/scenes` (the lists, a scene's card and its log) and follows them live on `/hubs/scene`, by the same visibility rules as the portal. It cannot join, pose, move or edit, and an app acting for a wizard sees hidden scenes only when it was allowed `game` too. A token without the scope is refused with `insufficient_scope`.
- The live scene hub takes an app's token as `access_token` in the query too, as SignalR sends it from a browser. An app's connection closes when its token expires, and within a minute of the player revoking the app, the account being banned or the character being unlinked from it; such an app joins no further scene.
- Apps need not be registered by staff first: an app can name itself by an https address, its `client_id`, that serves a JSON description of it (OAuth Client ID Metadata Documents). The game reads it the first time a player is sent its way, only from a public internet address, and again at most once an hour. `oauth_app_policy` chooses what happens next: `open` (Allow all, the default) lets it ask at once, with "Not reviewed by staff" on the consent page; `review` (Approval process) holds it until staff allow it; `registered` (Whitelist & blacklist) accepts only apps staff register or allow. The portal's Apps page lists every app players have used in one list, says in plain words what each may do, and lets staff allow, block or forget it; registering an app is a button there, needed only for an app that keeps a secret. The page also sets the policy and `oauth_blocked_domains`; blocking an app or its domain stops its tokens at once. Under `review`, an allowed app whose description later asks for more, or renames itself, waits for staff again. At most 100 apps are not reviewed at once, 5 from one host. Such an app is always public (PKCE, no secret), sends codes only to its own host, a loopback address or its reversed-host scheme, and players still allow it only what they hold. The server's metadata says `client_id_metadata_document_supported` unless the policy is `registered`.
- The portal has an Upcoming Scenes widget (`UpcomingScenes`): the next scheduled scenes the reader may see, with when each starts and a link to the full schedule. Staff place it from Admin → Layout, on the home page, beside Live now or in Play's aside; `count` and `days` set how many scenes and how far ahead (#2881).
- The portal's Schedule scene form and a scene's Edit form choose "Only invited players may join" and invite players by name; the Edit form withdraws an invitation by closing its chip. A scene's page lists who is invited.
- `@oob[/supported][/noeval][/silent|/noisy] <players>=<package>[,<message>]` sends an out-of-band (GMCP or portal) message as a command, so softcode no longer wraps `oob()` in `think`. It takes `oob()`'s arguments, permission and delivery, with `/supported` for its fourth argument. It confirms as `@pemit` does, unless `/silent` or `silent_pemit`, and its output (`%>`) is the number of connections reached.
- `portal_logo_full` sets a full logo for the portal's Home, sign-in and setup pages and the page shown while the game starts; `portal_logo` stays the compact mark in the menu bar and tab. Empty uses `portal_logo`.
- `onboarding_guide_name` and `onboarding_guide_art` give the portal's guide the game's own name and picture in place of Sharpie: in its lessons, the welcome page, Home's side picture and the guide's labels. The identity step of Prepare for players edits both, with a preview.
- The portal's `index.html` carries the game's name, logos and guide as the server sends it, so a reload shows the game's own title, logo and guide from the first render rather than SharpMUSH's until the server answers. `/index.html` redirects to `/`.
- scene 1.29.0: a scene's poses underline the names of its members every time one is written, a name, an alias or the first word of a name with a space in it, live, in `+scene/recall` and in `+scene/log`. `+config scene/name-marks` chooses `underline` (the default), `bold` or `off`.

### Changed

- Play's Terminal settings menu links to Game preferences, where a signed-in player sets echo, screen reader mode and saving the log in this browser; a guest still finds echo and screen reader mode in the menu. Echo starts off. The Play page of Game preferences uses switches and the Alerts, Input shortcuts and Channel groups editors instead of JSON; advanced editing shows every package's stored values, JSON included. In the menu, Wrap at this width is an icon button beside the width; pages and channel messages are two icons, lit while the output shows them and struck through while it hides them; the actions below are left aligned, in two columns where the menu has room.
- `/client` keeps a Play page for each character in the tab, with the ones not in front hidden: switching shows a character's page as it was left (output and where it was scrolled, the unsent line, open panels and sheets), and a character behind goes on telling the room it is typing until its line is sent, cleared or left for 10 seconds. Only the page in front takes the shortcut keys, the sidebar and the palette.
- The MarkupString packages move to 2.31.9, which writes `cmdmenu()` for MXP and Pueblo clients, gives BeipMU its right-click menu, and makes command links with a tooltip clickable in BeipMU.
- The compatibility help (`help compatibility parser`, `commands`, `names`, `mail`, `arguments` and `identity`) splits its longest sentences and drops bold and italics used for emphasis. The **PennMUSH**/**SharpMUSH**/**Why.** labels stay.
- The help for dialect switches, the world map functions, `rendermarkdowncustom()`, `timecalc()`, the HTTP examples, the event handler and `@command/add` is reworded in plain sentences, with less bold and no filler.
- The help for preferences, `@oob` and `oob()`, gallery moderation and portrait approval, `@config oauth`, package-added commands in `@command`, `@message` speech, `@search` classes and the portrait events is reworded in plain sentences.
- The help for the graph functions, `json_walk()`, the JSON graph functions, mail replies and threads, `+compose` and `#lambda` escapes is rewritten in plain sentences. Each function page opens by saying what the function returns, the faction data the examples use is listed in `help graph functions keeping a graph`, and `help anonymous attributes` lists the graph functions that take a `#lambda`.
- A lexed token takes 48 bytes instead of 64: it keeps no line, column or channel, and works out its line and column from where it starts when asked, so a long argument costs less to lex and a cached parse tree less to keep.
- `oob()` envelopes to portal connections name the sender's objid in `"from"`, and `oob()` and `@oob` send packages under `sharp.` only for holders of the new `oob.engine` permission, which the wizard role allows, so staff code can correct what the engine sent.
- Play's longer log is now the saved log, **Save log in this browser**, and is on until the player turns it off.
- An uploaded SVG is read as XML before it is stored: one that is not well-formed, declares a DTD, or holds script, `foreignObject`, an event handler or a link to another site is refused. SVG files are served with a Content-Security-Policy that keeps them from running script when opened on their own.
- The help and the softcode skill write an account's reference as `account(<player>)`, since `ref` is the default field; `account(<player>, ref)` still works.
- The portal's Play page reads its play connection, comm feed and channel member lists through one per-character session (`CharacterSession`, held by the tab's `CharacterSessionRegistry`), the groundwork for keeping several characters connected in one tab. Nothing a player, admin or plugin sees changes.
- A private scene that is invite-only is hidden from the start, not only once it ends: only its owner, its members and the players invited to it see it, in-game, in the portal and in its room. An invited player sees a hidden scene as its members do. room-contents 1.4.1 and highlights 1.4.3 show it to the players invited to it.
- A player whose invitation to an invite-only scene is withdrawn loses their RSVP to it too; a seat they already took stays. Staff holding `scene.manage` see every scene in the game, as wizards do. Wizards see hidden scenes in the portal too: lists, a scene's page, its log and the calendar. discord-scenes 1.2.3 takes no Discord event for a hidden scene and removes one when a scene becomes hidden, running or not. A wizard watching a hidden scene in the portal gets its live poses.
- Unused `using` directives and redundant casts are removed across the C# projects. Nothing a player, admin or plugin sees changes.
- Unused `using` directives are removed from the web portal and its tests too, along with unused private parameters, dead assignments and `== true` comparisons. Nothing a player, admin or plugin sees changes.
- Five unused parameters are removed after checking each was not a missing feature: the Discord relay keeps a new webhook whatever happens to the caller, the wiki prerender's `x-default` is the bare page URL, the portal guide's local key already names the journey, `@lset` parses the wizard flag for everyone so the refusal can say why, and `@chzone` strips privileges without the flag service. Nothing a player, admin or plugin sees changes.
- Unused C# code is removed: the `SharpMUSH.Database.Models` records, unused helpers in the engine, server, portal, Lightning provider and language server, the portal's unused configuration-row view, and unused private members in product and test code. Nothing a player, admin or plugin sees changes.
- The filter points in the availability, health, profile-handler, scene, staff, summary, time and who-where packages pass `lattr()` straight to `chain()`, which already finds a bare attribute name on the calling object. Each package's patch version goes up; what they show is unchanged.

### Fixed

- `+welcome/done`, `/undo`, `/hide` and `/show` (onboarding 1.4.1) check that the change was saved on the character, and say so when it was not (as for an immortal, whom a wizard object does not control), instead of reporting it done.
- `sharp` code examples colour the command, not only the functions inside it: after a `> ` prompt, or on a line starting with `&` or `@`, the first word is a command and the functions in its arguments are coloured as functions (`> think discordlink(123)`), as are each command of an attribute's action list and the pattern of a `$`-command. The same reading colours the game's help, news and ahelp, the portal's help pages, and now also the `sharp` blocks of wiki pages, the help drawer and the welcome text. The syntax grammar the documentation site and the VS Code extension use reads a line the same way and colours `##`, `#@`, `#$`, `%i0`, `%q<name>` and `$1`. Each matched `()`, `[]` and `{}` pair takes the colour of its nesting depth, as `@examine` shows it, so a call's closing `)` is coloured like its `(`.
- The portal's help pages colour code as the game's help does: inline code in the info colour, and `sharp` examples highlighted token by token (functions, numbers, substitutions and the rest) in the theme's syntax colours, on the theme's code background.
- Turning on portal notifications no longer fails in a browser whose push service the server did not list (Vivaldi): a device may name any https push service, and the server sends pushes only to public addresses. `WebPush:PrivateHosts` names a push service the server may reach on a private address; it replaces `WebPush:AdditionalHosts`.
- A portal newer than its socket server no longer has its control frames run as commands (the typing indicator showed as "You say, ..." on one built before typing). The socket server lists the browser frames it reads (`reads` on its resume token frame), and the portal sends a frame only when the list has its type; from a socket server that lists none, only `naws`, `ttype` and `environ`. Typed lines go as `{"type":"line","text":"..."}` to a socket server that reads them, so a line is never taken for a control frame, and a socket server drops any JSON object with a string `type` it does not read instead of running it. Bare text stays game input for other WebSocket clients.

- The `#lambda` help (`help anonymous attributes`) and `help lockfilter()` show code that runs with `paren_groups` off: the call inside the lambda escapes its parentheses and commas, as `map(#lambda/name\(\%0\), #3 #12)`. Written unescaped, the lambda's first `)` closed the outer function.
- Hovering the open channel, page or scene in a sidebar keeps its highlight. The plain hover fill replaced it, so on themes that mark the current line with a solid block (Isekai, Real Robot and others) its name turned the colour of the row behind it.
- The Claude Code Stop hook's test runs turn TUnit's HTML report off, as CI does, so a full `SharpMUSH.Tests` run no longer builds a 776 MB JSON report after the last test, which got it OOM-killed in a 10 GB container though every test passed.
- A full `SharpMUSH.Tests` run no longer fails requests with NATS no-reply errors (#2785). The test hosts' notifier and options are plain classes instead of NSubstitute substitutes, which kept every call of the run (millions) and made blocking garbage collections take 4-9 s, longer than the 5 s request timeout; the test project uses server GC, as the server does, and raises the thread pool's floor as `SharpMUSH.Tests.Integration` does.
- The wiki home's category cards show the image of the category's own page when it has one, and the image of one of its newest pages only when it has none.
- A portal application section with set columns places every element by its span, side by side, as it does short fields: tables, labelled values, stat tiles and other display elements, and coloured-text and graph fields, no longer take a whole row each. Those columns fold to one in a widget too narrow for them, such as one in a profile's side column, as well as on a phone (#2932).
- Play's saved log keeps each line once across a reload: the frames the server replays after a reload that the page before had saved already are left out, and Play tries to write the lines still waiting as the page is hidden or closed (#2894).
- In the client (`/client`), the page theme's letterbox bars (Directive, Directive Light) stay out of the play area, so Play takes the full height whichever character is in front.
- The channel picker in a Play channel group opens a list in the theme's colours, light or dark, instead of the browser's own, which could leave its names unreadable.
- A package behaviour test waits for a `@wait 0` follow-up that reached the queue just after the runner's queue barrier, until it finishes, before the next step runs, and fails a step whose near-term `@wait`s have not settled within 10 seconds (#2775).
- The portal draws `rule()` with `"border":"heavy"` 2px thick, as a heavy box's border is, and thicker than a single rule (MarkupString 2.31.7, #2912).
- `lsearch()`, `nsearch()` and `@search` take a search class by any prefix PennMUSH takes, so `eobjects`, `ethings`, `eplayers`, `erooms` and `eexits` filter as their singular forms do instead of being ignored, and `type` takes `things`, `objects` and the other plurals. A class they do not know is refused with "Unknown search class." and a type with "Unknown type.", as in PennMUSH (#2919).
- An app registered at a loopback address (`http://127.0.0.1/…` or `http://[::1]/…`) may come back on any port, as RFC 8252 asks, so a desktop app listening on a port the system picks gets its code. `localhost` and every other address still has to match exactly. On a port the app did not register, the player is asked every time, even for an app allowed before.
- An HTML line in Play is matched by Alerts, searched and read to screen readers as the words it shows, not its tags.
- The portal's Play terminal tells the game what it is when it was connected before Play opened, as it is right after creating a character. `terminfo()` read `unknown ssl websocket 16color` there until the next login.
- A connect hook run by a portal login (Guest or a character) reads `terminfo()` as `SHARPMUSH-PORTAL` with its capabilities. The portal's terminal names itself on its first frame, so the connection has its terminal types before the login runs (#2896).
- `help` and `rendermarkdown()` write headings, bold text and inline code in theme colours (`tone()`'s `strong` and `info`) instead of fixed white and pale blue, so they read on a light portal theme and in each player's `@theme` (#2875).
- `help cmdlink()` says to pad a link outside it, `ljust(cmdlink(Look,look),20)`, so only the label is clickable (#2873).
- room-contents 1.4.2: a player a wizard `@tel`'d into the wizard's own room gets the new room's `room.info`, so the portal's Play page shows the room and its scenes; it went to the wizard instead. ``ROOM`CONTENTS`` names what moved as `<mover>` on move-in and move-out.
- The package batch page keeps a run's results on screen after a package change makes the tab read its permissions again; it cleared them, so a refused step vanished without a word. A refused uninstall says why, in the installer's words.
- The portal's theme chooser lists the game's own themes as soon as they load, not only after its card is reopened.
- A command's restrictions and lock are checked before any `@hook` runs, as PennMUSH does: a GAGGED player can no longer `say`, `pose`, `;` or `@emit` through an `/override` hook (the scene package hooks all four), and `@command/restrict` holds for a hooked command.
- `WHO <pattern>` lists only the players it names, as `DOING` and `SESSION` do: a prefix of the name, or with `*` or `?` a wildcard over names and aliases (at the connect screen, a prefix of the name only). The footer still counts everyone. `DOING` is laid out as `WHO` is, with the same footer (`There are 2 players connected.`), which also counts the players its pattern skips.
- `WHO`, `DOING` and `SESSION` list the newest connection first, as PennMUSH does.
- A line break, tab or other control character in `@doing` is shown as a space in `WHO` and `DOING`, so each player stays on one line. The attribute keeps it.
- A browser component from an installed plugin package is served again: `api/plugins/<id>/ui/<assembly>` read the shipped plugins' folder instead of the installed one (`SHARPMUSH_PLUGINS_PATH`, or the world path plus `.plugins`), so it answered 404 (#2874).
- With `NATS_URL` unset, the socket server starts NATS in Docker itself, built or published, and shares one container with the main server whichever starts first; without Docker it stops at startup saying to set `NATS_URL` (#2729).
- Play's focus mode takes the shell's rail, header and side zones away again, and on a phone Play's card header is the one bar again, on `/play` and in the client (`/client`).
- In the client (`/client`), a character theme whose background drifts (Jovian) stays inside the play area, so the page no longer scrolls sideways and down when that character is in front.

[1.1.2]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.1...v1.1.2

## [1.1.1] - 2026-11-23

### Added

- A player without a `TZ` of their own is in their account's: `time()`, `timefmt()`, `convsecs()` and `convtime()` given a player read its `TZ`, then `#acct:<key>/TZ`, and `dateparse()` with no zone reads the caller's the same way. `timefmt()`, `convsecs()` and `convtime()` now take an object, a player or `#acct:<key>` as their zone, as `time()` does. The new `timezone(<object>)` names the zone in use, reading `TZ` as `get()` does (`#-1 NO PERMISSION TO GET ATTRIBUTE` when it may not), and `hasflag(#acct:<key>/<attribute>, <flag>)` reads an account attribute's flags. See `help timezones`.
- time 1.8.1: `+timezone` keeps a player's zone on their account, shared by every character on it, and a character may have its own, which comes first (`+timezone/account`, `+timezone/character`). `+config time/zone-store` chooses `both` (the default), `account` or `character`. A player on no account keeps it on the character. jobs 1.20.1, scene 1.26.1, health 1.4.1, info 1.5.1 and availability 1.7.1 read a zone with `timezone()`, so they find one kept on the account.
- bboards 1.10.2: what each player has read, left, follows and chose is kept on their account, so every character on it shares them. Where a character is reading and its drafts stay on the character, and a player on no account keeps them on the character. `+config bboards/read-store=character` keeps them per character instead. An update from an earlier bboards copies each character's marks to its account once, keeping the furthest any of its characters read.

### Changed

- The bundled packages that call `timezone()` require SharpMUSH 1.1.1 (`requires_server: ">=1.1.1"`), the first release that has it: time 1.8.1, bboards 1.10.2, jobs 1.20.1, scene 1.26.1, health 1.4.1, info 1.5.1 and availability 1.7.1.

[1.1.1]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.1.0...v1.1.1

## [1.1.0] - 2026-11-23

Plugin contract 4.0.0. World format 2: a 1.0.x world is moved to format 2 when 1.1.0 first opens it, and a 1.0.x server then refuses it, so take a `@backup` before upgrading if you may want to go back.

### Added

- The `multidescer-app` package, bundled and not installed by default: a portal page at `/apps/descs` where a player sees what they wear now, lists their pieces by slot and their outfits, writes, changes, wears and deletes them, and sets a short description. It runs the same routines as `+desc`, `+wear` and `+remove` (multidescer 1.1.0, which serves its routes). Text written there is kept as written unless the player ticks that it is code. A board shows each of the game's slots with what is worn in it, a slot that hides another drawn on top of it, and a four-step guide at `/apps/descs/guide` explains pieces, slots, hiding and limits with the player's own slots. A slots page at `/apps/descs/slots` moves, adds, renames and takes away the player's slots and sets what each hides and holds.
- Portal stat tiles take a `stack`: neighbouring tiles sharing one are drawn one above the other in one place.
- `renderplayers(<obj>/<attr>, <text>[, <count>[, <players>[, <prefix>[, <options>]]]])` replaces the player names in a text with what an attribute returns for each (`%0` the dbref, `%1` the name as written, `%2` the whole match), keeping the text's markup. Names match as whole words, ignoring case, by full name and alias. `<count>` is how many times each unique match (a name or an alias, in any case) is replaced (1 by default, 0 for every time, -1 to return the text unchanged); `<players>` limits it to a list of dbrefs; `<prefix>` (such as `@`) makes a name match only right after it; the options `noalias` and `first` (first names) change what matches. See `help renderplayers()`.
- Dynamic application forms have a `textart` field type, a text box in a fixed-width font whose lines do not wrap, for text art.
- Dynamic application forms have an `image` field type: a picture's address with a preview, and the media library's picker and upload for readers who may use them.
- The `achievements` package (1.0.0, with `achievements-help`, `achievements-config`, `achievements-finger`, `achievements-app` and `achievements-profile`), bundled and not installed by default. Staff holding the new `softcode.achievements.admin` permission make plaques with `+achievements/create <name>=<description>`, give them a text and background colour with `+achievements/colour <plaque>=<text>/<background>` (a pair needs a 4.5:1 contrast, so it reads in every colour vision) a style (bold, italic, underline) with `+achievements/style <plaque>=<styles>`, a typeface on the website with `+achievements/typeface <plaque>=<typeface>` (the theme's title or monospace face, or serif, sans or script), optional CSS of its own with `+achievements/css <plaque>=<declarations>`, and award them with `+achievements/award <player>=<plaque>[/<citation>]`; nothing is awarded automatically. An award, who gave it, its citation and the plaques a character features are kept on the character in `ACHIEVEMENT` attributes only wizards write; the plaques themselves are on a store object. `+achievements [<player>]` shows a character's plaques. `+achievements/feature <plaque>` picks up to three held plaques (`+config achievements/featured`), which `achievements-finger` shows as the Plaques field on `+oocfinger`. `achievements-app` is the Achievements page at `/apps/achievements`, a row of plaque pills with each description on hover, where staff make, change, award, take back and destroy plaques, and `achievements-profile` shows a character's plaques as pills at the bottom of their profile page.
- A portal chips element's entry can be a pill with its own look: `{ text, background, foreground, style, typeface, css, hint, link }`. The two colours are `#rrggbb` and go together, `style` is any of bold, italic and underline, `typeface` is the theme's title or monospace face or serif, sans or script, `css` is optional declarations the portal filters (no colour, face, position or anything loaded), `hint` shows on hover and focus and is the pill's accessible description, and `link` opens a portal page.
- The `multidescer` package (1.0.0, with `multidescer-help` and `multidescer-config`), bundled and not installed by default. `+desc/save <name>=<text>` saves a description and `+desc <name>` wears it, as on RhostMUSH and PennMUSH multi-descers; `+desc/save <slot>/<name>=<text>` saves a piece in a slot (body, hair, top, feet, outer and so on), and `+wear` and `+remove` change one piece and keep the rest. Pieces are put together in slot order into `DESCRIBE`; a slot can cover others and limit how many are worn. `+desc/outfit` saves what is worn as an outfit. A character's existing description is saved as `original` the first time. `+shortdesc` sets a one-line `SHORTDESC`. `+config multidescer` sets the slots and limits.
- multidescer 1.1.0: players own their slots. `+desc/addslot`, `+desc/slot <slot>/<setting>=<value>` (name, after, paragraph, hides, max) and `+desc/delslot` change them, and the first change copies the game's list onto the character; `+desc/resetslots` goes back to it. `+config multidescer` sets the list players start with and `max-slots`. A whole description can hold a slot's place with a `<slot>` marker, where the pieces worn in that slot are read. A slot cannot hide one that already hides it, and a slot taken away, by a player or from the game's list, hands what it hid to the slots that hid it.
- plus-config 1.4.0: a system's `ACONFIG` gets `%<removed>` when a table entry is removed, the entry's other fields as they were, as a JSON object of strings.
- The `scene-rooms` package (1.0.0, with `scene-rooms-config`; scene 1.25.0) runs a scene in a temporary copy of the room you stand in. `+scene/create/copy <title>` and `+scene/start/copy [<id>]` make the copy, bind the scene to it and take you there; others follow with `+scene/go`, and those left in the room are told. The copy takes the room's `DESCRIBE`, `DESCFORMAT`, `CONFORMAT` and `EXITFORMAT` and its parent, never map data (`MAP`, ``MAP`**``, `ENVIRONMENT`, `AREA`, the zone), and has one `out` exit back. It belongs to the Scene Logger's owner, is MISTRUST, and is removed when the scene ends, has been paused a week, or is 30 days old. `+config scene-rooms` sets what is copied (include and exclude patterns), the exit, the caps, the day limit and the paused time. In the portal, the Scenes start form has **Run it in a copy of the room I'm in**, a scene's page has **Start in a copy of the room I'm in**, and Play's empty Scenes group links to the form.
- `finger-profile` (1.0.0), a bundled add-on joining finger and profile-handler: once installed, a character's portal profile is their `+finger`: the in-character fields, read as `+finger` shows them to whoever is looking, in place of the Identity section (created date and objid). A field the player hid shows only to them and staff, and the `+oocfinger` fields stay in the game. `+config finger/portalhide` leaves fields off the portal. profile-handler 1.3.0 adds the filter points it uses, ``FILTER`PROFILE`SCHEMA`<NAME>`` and ``FILTER`PROFILE`DATA`<NAME>`` on the HTTP handler, and finger 1.7.0 shows a reader who is not signed in what everyone may read: a field that is visual and not kept from mortals.
- Private wiki pages: a page whose members, characters or roles, each a reader, contributor or lead, are the only ones besides `wiki.admin` who see it, in every listing, search, function and portal page. `@wiki/create/private` makes one, `@wiki/member` lists and sets its members, `wikimembers()` and `wikimember()` read them, and `@wiki/access` marks one. `@wiki/insert` puts text first under a heading, and `/quiet` leaves out the line saying a `@wiki` change was done. The world format moves to 2, so an older server refuses a world with private pages instead of showing them to everyone.
- Case files, the bundled `casefiles` package: `+casefile` opens a private wiki page per plot in the Case Files category, lets characters and roles in, and posts dated developments to it, running `@wiki` as the player. `casefiles-scene` files scenes into a case file and names it on the scene's card to its members; `casefiles-app` is the portal page at /apps/casefiles; `casefiles-help` puts the topics in `+help`.
- Account attributes: each account keeps attributes on `#acct:<key>`, which `account(<player>, ref)` returns. It is no object and runs no code; `&`, `@set`, `@atrlock`, `@wipe`, `@cpattr`, `@mvattr`, `@edit`, `@atrchown`, `examine`, `get()`, `xget()`, `lattr()`, `nattr()`, `hasattr()`, `lflags()`, `set()`, `attrib_set()` and `wipe()` reach it. `players.moderate` writes them; `players.view` and the account's characters read them; attribute flags and `@attribute` apply as on an object. `examine #acct:<key>` shows the account's username (to `players.view`), characters and attributes, and `@decompile #acct:<key>` writes its attributes back by reference. The portal's Softcode Editor opens one from a search for `account(*<name>, ref)`. A database import keeps them with the accounts. A world from a `dev` build that stored account buckets moves each bucket to the account attribute of the same name when it opens (world format 2); a bucket whose name is not a valid attribute name, or whose attribute already exists, stays where it was and the server logs a warning.
- Attribute keys: staff with `config.admin` give a standard attribute a read key and a write key in the attribute table, with `@attribute/lock/read` and `/write <attrib>=<key>` (without `=` it shows the key; an empty key takes it off). Whoever passes the read key may read that attribute on every object, and whoever passes the write key may set or create it, without controlling the object; a key never takes access away, and attribute flags still apply. The nearest key up the attribute tree applies. A write key never clears the attribute or changes its flags; clearing and `@wipe` still need control. `@attribute <attrib>` shows the keys to `config.admin` and `@attribute/decompile` writes them. On an account a `role^<role>` key lets a role write that attribute, and an evaluation key never passes. The portal's Configuration has an Attribute keys page under Security.

### Changed

- `account(<player>)` returns the account's `#acct:<key>`, the one way softcode names an account: the `id` field is gone (`ref` and `name` remain), and the ``player`link``, ``player`unlink``, ``role`assign`` and ``role`unassign`` events pass the `#acct:<key>` as `<account>`. alts 1.5.1, roster 1.6.1, roster-jobs 1.4.1 and scene-safety 1.6.1 read it, and alts and scene-safety file each account's choices under the same names as before.
- `wipe()` on an object you do not control tells you why ("Permission denied. ..."), as `@wipe` and PennMUSH's `wipe()` do, instead of returning `#-1 PERMISSION DENIED` silently.
- The attribute write path (`AttributeWriter`) is one method that runs `do_set_atr`'s gates in order and then writes, instead of thirteen methods passing a write plan between them. Behaviour is unchanged.
- `@wipe` and `@set obj/attr=` each have one method in `AttributeWriter` instead of sharing one that branched on which of them it was. Behaviour is unchanged.
- Attribute flag changes (`@set obj/attr=<flags>`) parse the flag list into one list in flag table order, checked against privileged names as it is read, instead of a parse step, three privileged-flag checks and a batch record carrying the flag table to the report. Behaviour is unchanged.
- A single-attribute read returns a found, not-found or error union instead of a record with two nullable fields, and `AttributeService.CheckReadAsync` has one overload instead of four, so the permission checks it bounds no longer allocate a closure. Behaviour is unchanged.
- `page` (and `page/reply`, `lpage`, `mrpage`) runs in three steps: pick the targets, check each one, then deliver. It used to be one 350-line method that read `LASTPAGED` in two places. Behaviour is unchanged.
- Evaluating an attribute without permission checks looks up God in one place. A commented-out plan for `#apply` is gone. Behaviour is unchanged.
- The portal's Here card on Play lists your own character too, first, ringed in the accent colour and labelled "you".
- On the Play page, the chosen view in the Story | Terminal switch shows its icon in the theme's accent colour on a tinted pill, so it is plain which one is on.
- On the Play page, switching between Story and Terminal no longer moves the switch. The Story view puts a **Scene page** link to the scene's page where the Terminal has its settings, and Leave scene (or Go inactive) shows in both views while you are in the scene.
- The Play page's composer, a scene's live compose box and the pose editor have a text/softcode icon switch beside the format menu, in the look of the Story | Terminal switch. Both icons are always shown, the chosen one in the accent, and either can be picked at any time. When text you are writing looks like softcode, a dot appears on the softcode icon and its tooltip names what it found. It replaces the "looks like softcode" notice, which went away once dismissed, and the switch inside the format menu. On Command, softcode is chosen and the text icon is unavailable. All three keep the format menu and the switch above the field on the right and Send (or Cancel and Save) below it on the right, drawn as the portal's capsule buttons with an icon; on a phone, Send in the Play composer is a round icon as in the live compose box.

### Removed

- The `Claude Code` and `Copilot Setup Steps` GitHub workflows. The first never ran past its `@claude` filter, and the second served a Copilot agent no longer used.

### Fixed

- `@attribute/access <attrib>=none` says `<ATTRIB> -- Attribute permissions now: none` instead of ending the line after the colon.
- Dynamic application forms draw a `computed` field read-only, as the authoring guide describes, and `schemacheck()` accepts the type. It was drawn as a text box the reader could change, and reported as an unknown type.
- `help attribute trees` says an attribute name takes no `/`, the messages package's README says its `Send_OOB` power is for the picture, since `cmdlink()` needs none, and the softcode skill copies in `.claude/skills` and `.agents/skills` match SharpMUSH.Guide's, which covers account attributes, attribute keys, `renderplayers()` and `cmdlink()` without a power.
- `tagwrap(pre,...)` over text with more than one colour writes one `<pre>` element instead of one per colour run, and MXP clients get `ClearScreen` as the terminal's erase (MarkupString 2.31.6).
- A PennMUSH `mush.cnf` with `call_limit 0`, which PennMUSH reads as no limit, imports as SharpMUSH's highest call limit, 10000, instead of its lowest, 10. The import note says a high number is safer than no limit.
- Attribute names take no `/`, which separates an object from its attribute: `&POSE/BEFORE me=x` is refused, while an attribute a world already holds under such a name still reads, changes and clears. A database import renames such an attribute to a tree (`POSE/BEFORE` to ``POSE`BEFORE``), rewrites the code and lock keys that name it as an attribute (after `&`, `(`, `,` or `/`; a `$`-command pattern or a typed command line keeps it), and reports each rename. A `/` that would start, end or double a tree separator becomes `_`.
- `@wipe` and `wipe()` on a SAFE object wipe an exact attribute name, as PennMUSH's do; only an empty pattern, a wildcard or a regular expression is refused.
- `sql()`, `mapsql()` and `@sql` give a binary column (BLOB, BINARY) as the text its bytes spell, UTF-8 or else Latin-1, instead of `System.Byte[]`. MySQL and MariaDB session variables (`@rank := @rank + 1`) are allowed. mapsql() takes `#lambda`. `help sql connections` says what lasts between calls.
- A picture in the portal terminal shrinks to the terminal's width. A select, field or editable region inside a control marked `data-keeps-input` takes its mouse press again.
- The import's code scan reads calls only from code: commands, action and standard attributes, attributes that `u()`, `edefault()`, `@trigger`, `map()` and the like, an `@function`, `@hook`, `@verb`, `@mapsql` or an `@dolist lattr(...)` run (a name built at run time counts by its written start), events, http_handler request methods, and any other attribute written as code (holding `[ ]`, or one call from start to end). Help and other text is left alone. It skips the query text of sql() and mapsql(), except calls in `[ ]` there, and an attribute holding a SQL statement, and counts the words of `@dolist <list>={@function ##=...}` as registered functions.
- `+` talks on a channel when `chat_token_alias` is another character, as in PennMUSH; the alias works as well as `+`, not in its place.
- A bulleted or numbered list in a portal application's markdown keeps its indent, so its markers sit inside the card.
- A portal application page whose button leads to another page (a delete that returns to the list) now shows the reply's message there; it was dropped when the page changed.
- multidescer: `+desc/view` shows the description put together again; it showed nothing. A saved piece reads "Saved the outer piece" instead of "Saved a outer piece".
- A hidden field in a dynamic application form section with columns no longer leaves an empty cell before the fields after it.
- A dynamic application form's `multiselect` field shows the chosen options by their labels, not their values.
- A PennMUSH import keeps each attribute's flags as the dump stores them, and an attribute with a flag SharpMUSH does not know keeps its other flags. It used to add the flags of the attribute's `@attribute` entry, so an attribute whose game had taken `no_command` or `wizard` off it came over with them again; a branch the import creates has `branch` only.
- A PennMUSH import rewrites objids in attribute text (`#3:972377319`, creation time in seconds) to SharpMUSH's millisecond form, and the report lists where. An object reference also reads a stamp from 100000000 to 99999999999 as seconds, so a PennMUSH objid kept outside the game, such as in SQL, still names its object.
- The import report warns about attributes that do not parse (a `]` inside a function's argument closes the enclosing `[ ]`), objids built as `[num(x)]:[csecs(x)]`, and `beep()` given as the delimiter of a function that takes colour off its arguments, saying what to use instead.
- `beep()` works as a list delimiter, as in PennMUSH, for list functions that keep colour (`extract()`, `iter()` and the like).
- `@message` is heard by listeners (`@listen`, `^`-patterns, puppets) as `@pemit` and `@remit` are, and confirms like them: `You pemit "<default>" to <name>.` unless given `/silent` or `silent_pemit` is on, and `/remit` names each room you are not in. It used to send an announcement that listeners skipped, and said "Message sent to N recipient(s)."
- A player with `wiki.edit` could create, edit or delete another character's biography, in the portal and with `@wiki`. Writing a biography now also needs a character on the account that owns it, or control of the character (staff); `wiki.admin` holders still change any. The profile no longer offers **Write a biography** to anyone else.
- `Me`, `HERE` and other capitalisations of `me`, `here` and `home` are refused as object names, as the lowercase spellings were; a search reads them all the same way. A new game also bans `me`, `here` and `the` as player names (`@sitelock/name`); an existing game keeps its own list.
- A character whose name has a space opens on the portal from its slug (`/character/the_devil`), so reloading a character page and following a character link from the wiki work. Both showed "No character is named ...".
- `@atrlock` and `atrlock()` print one line, `Attribute locked.` or `Attribute unlocked.`, as PennMUSH does. They also printed `@set`'s `<object>/<attribute> - LOCKED set.` line, and checked write permission twice.
- The nightly benchmarks finish again: `SearchSpecEngineBenchmarks` (128 cases) gets 90 minutes instead of 45, which cut it off every night and marked the run cancelled.
- A client that leaves while its telnet connection is still registering no longer makes the socket server log an unhandled cancellation. The cleanup close that follows was counted as the server's own close (TelnetNegotiationCore 4.13.8).
- The backup notices (`dump_message`, `dump_complete`, `dump_warning_5min`, `dump_warning_1min`) and `@shutdown/paranoid`'s save notice go to connected wizards and royalty only, never to other players. The default `dump_message` is now "GAME: Saving database.", since a backup runs while the game keeps going.
- A page sent from a conversation in Play's Pages that reaches nobody, such as one to a player who is not connected, now shows the game's answer ("Wren is not connected." and "Unable to page: Wren") in the conversation at once, where the sent text used to vanish without a word. Anything else the page told you, such as an idle message, shows there too. When the answer to a page is lost or unreadable, the text is not put back in the box, since the page may have gone out. Each page row's portrait has a ring in the success colour while that person is connected and is dimmed while they are not, and an open conversation says "online" or "offline" under its title. A portal command's answer (`api/commands`) no longer includes page and channel lines, which the comm feed carries.
- On a wiki page's History, "View this revision" shows that revision, at `/wiki/<namespace>/<page>/revision/<number>`, with when and by whom it was saved, a link to the current page and, for an old revision, Compare with current. It used to open the current page.
- `@decompile` takes off a default flag the object or attribute no longer has: a thing that lost `NO_COMMAND` gets `@set <thing>=!NO_COMMAND` after its `@create` line, and an attribute that lost one of the attribute table's defaults gets `@set <obj>/<attr>=!<flag>`. Replayed, the output used to give them back.

[1.1.0]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.0.3...v1.1.0

## [1.0.3] - 2026-11-18

The 1.0.2 release published no images, because its tagged source had no 1.0.2 section in this changelog. 1.0.3 is the first release whose images carry 1.0.2's changes as well as these. Plugin contract 4.0.0. World format 1: a 1.0.0, 1.0.1 or 1.0.2 world opens as it is.

### Added

- The wiki editor says under the source box, and `help wiki line breaks` explains, that lines next to each other join into one paragraph and how to keep a line on its own (end it with `\` or two spaces).
- `+scene/go <id>` (scene 1.23.0) takes you to the room a running scene is in. A scheduled, paused, finished or cancelled scene is refused, and so is a FIXED character; it needs `scene.join`. In `+scene` a running scene's room is a link to it, and in the portal the room name on a running scene's card, page and live view is a button that goes there and opens Play.
- `wsjson(<json>[, <default>])`, PennMUSH's: a WebSocket connection such as the web portal is sent the JSON as `{"type":"json","data":…}` after the line, on the path `oob()` uses, and every other reader sees `<default>` in its place. Only the server changes.
- The play terminal's input box takes several lines: it grows with what you type, for code and long poses, up to the **Input lines** setting in its settings menu (5 by default), then scrolls. Enter still sends and Shift+Enter starts a new line; each line is sent as its own command, as a MUD client sends a paste. Up and Down move between the box's lines and walk the command history once the caret is at the start or the end. Kept per browser.
- The World map's builder mode asks before throwing away changes not yet applied: leaving the page, opening another map, Back, **Discard changes**, and closing or reloading the tab (the browser's own prompt). While changes wait, the page header shows **Review and apply** beside **Discard changes**, so the review is no longer only at the foot of the builder panel.
- The portal's **Your scenes** list has **Start now** on a scheduled scene (and **Resume scene** on a paused one) for its owner or a holder of `scene.manage`, so a scene starts without opening it first. It runs `+scene/start` as the acting character.

### Changed

- `scene` 1.21.0: `+scene/leave` makes a player inactive. They stay on the scene's cast while it has a pose of theirs, and come off it only with none, or only deleted ones; before, a deleted pose still kept them on. The owner can't leave their own scene: `+scene/leave` only makes them inactive, as `+scene/deactivate` does, and the Play page shows them **Go inactive** in place of **Leave scene**.
- A private scene runs like any other: it shows in its room, anyone there may join it, and its owner and cast pose in it. Once it is finished or cancelled, only those who took part (and wizards) see it, in `+scene/mine` and their own lists. `scene(<id>,hidden)` is 1 for such a scene. Scene package 1.22.0, room-contents 1.3.3, highlights 1.4.2.
- A room running several scenes shows each on its own row under **In scene** on the Play page, and each row opens that scene's Story; before, the page showed only the most recent. A pose made in the room goes to the scene there you are focused on, whichever is most recent. `scenelist(room[, <room>])` lists every active scene in a room, and `scenewhere(<room>, <player>)` answers the one there that player is focused on first. Each row marks whether you are active in that scene, with a green check and **Active**, or a grey circle and **Inactive** or **Not joined**. room-contents 1.4.0 sends them all as `scenes` in `room.info`.
- An ordinary `pose`, `say` or `@emit` is refused while the scene you are active in runs in another room, so it is neither said here nor recorded there; `+scene/pose <id>=<text>` still poses into it from anywhere. A pose into your scene while another active scene in the room had a pose more recently still goes to yours, and warns you which one, in case you are in the wrong scene. Scene package 1.24.0.
- `cmdlink()` needs no power: any room, object or player can make a command link. `tagwrap()`'s SEND and XCH_CMD parameters, `sound()`, `image()` and the other client-control functions still need a Wizard or Send_OOB. `@function/restrict cmdlink=game.wizard game.send_oob` puts the old gate back.
- The Play page's Story composer offers Emit, OOC, Pose and Command, with Emit first and chosen by default. Say is gone; a draft kept as Say opens on Emit with its text.
- `messages` 1.4.2: the connect screen's text logo is drawn with `tone(primary,...)` instead of a fixed `ansi(#00f5b7,...)`, so it takes the reader's `@theme` or the game's `layout_theme` colour. Under the default `sharpmush` theme that is its primary teal, `#00bf8f`. A blank line now separates the welcome from the commands under it, in the object and in the stored connect text.

### Fixed

- Wiki headings keep their levels on a saved page: `#`, `##` and `###` were all drawn at about the same size, because the page turned an `h1` into an `h2` beside the real `h2`s and gave `h3` the browser's default. When a page uses `#` below its title every heading now moves down one level, each level has its own size in the editor's preview and on the page, and the preview hides a leading `#` that repeats the title as the saved page does.
- A portal application whose schema fails to load shows the address it actually asked (`http/chargen/schema?at=`, not the `{path}` template) and the server's answer, such as `Not found.`, so the cause is visible without the browser console.
- The scene functions hid a private scene from its owner when they were not in its cast, so the portal showed them the scene but its compose box and Finish button answered "No such scene". An owner now always reads their own scene, as the portal already did.
- A character created in the web portal raises `` PLAYER`CREATE ``, with `portal` as its `how`, as one made at the connect screen or with `@pcreate` does. It raised only `` PLAYER`LINK ``, so `autoset` rules that run on `create` (giving every new character `approved`, say) never ran for it. `autoset` 1.1.1's help says so.
- **Page**, on a character's profile and on their sheet in Play, opens your conversation with them in Play's pages area, ready to type, whether or not you have paged them before. It went to Play with nothing open from the profile, and from the sheet put `page Name=` in the input line. A game without the `comm-feed` package still gets `page Name=` in the input line from the sheet.

[1.0.3]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.0.2...v1.0.3

## [1.0.2] - 2026-11-16

GitHub release source: `481f0e57bdd6e3d1aa2d90aee9d3a1d491bf2a6e`. Docker publication was blocked by the missing version section in that tagged source; this history entry does not repair the published tag (see [recovery guidance](https://github.com/SharpMUSH/SharpMUSH/blob/main/docs/DOCKERHUB_SETUP.md#recovering-a-release-with-invalid-source-metadata)).

### Added

- MSSP reports `WEBSOCKET` (the mudstandards.org variable), the address MUD clients reach telnet over WebSocket at: `/telnet` at the website's address, so `wss://mush.example.com/telnet` for a `mud_url` of `https://mush.example.com`. It is left out while `mud_url` is unset.
- The play terminal's settings menu has **Wrap at this width**: lines wrap at the Width (cols) setting however wide the window is, and the game is told that width, so its layouts stop there too. Off (the default), a window wider than the largest font fills shows more columns, as before. Kept per browser.

### Changed

- Bundled packages add their commands without `/noparse/rsnoparse` (`alts`, `autoset`, `availability`, `bboards`, `chargen`, `finger`, `health`, `info`, `jobs`, `onboarding`, `plus-config`, `relationships`, `roster`, `scene-safety`, `softcode-editor`, `status`, `summary`, `time`, `watch`), so what a player types after `+autoset`, `+bb` and the rest is evaluated as that player, as a built-in command's argument is: `+autoset/apply %#=approved` names the player who typed it, and a bracket to keep is escaped. Their hooks run with `/localize/clearregs`, so a register set while the argument is evaluated never reaches the package's code. Typed /mush board text, `+bbwrite` lines included, is not evaluated a second time: the board keeps `decompose()` of it as the post's source, and a partial `+bbedit` changes the text as shown and evaluates nothing. `+info/get`, `+pinfo/get` and `+journal/get` print the text decomposed, so the printed command pasted back stores the same text.
- TelnetNegotiationCore 4.13.6. A telnet connection waits for its input to be processed on a signal instead of checking every timer tick, so a line reaches the game in microseconds rather than up to 15 ms. Input is queued in chunks rather than a byte at a time, and MCCP compression costs less on both sides.

### Fixed

- `deploy/docker-compose.prod.yml` and the Fly Dockerfile run the `latest` images, as the one-click files do, unless `SHARPMUSH_IMAGE_TAG` names another. They pinned an exact release, which the 1.0.1 release left on 1.0.0, so a game that pulled its images without setting the tag stayed on 1.0.0.
- The connect screen's logo, and any picture a terminal client draws as half blocks, is solid where it should be in clients that draw `█` from their font, BeipMU among them. A solid cell was sent as `█`, which those clients draw shorter than the line, so the picture came out striped; it is now a space on that colour, which fills the cell (MarkupString 2.31.4).
- A Pueblo client that answers the hello after its connection is registered (SharpMUTerm, or MUSHclient on a slow link) is shown the connect screen once. It was shown it again after the handshake, for a client that clears its screen at `<xch_page clear=text>`, which MUSHclient, BeipMU and SharpMUTerm do not.

[1.0.2]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.0.1...v1.0.2

## [1.0.1] - 2026-11-15

Plugin contract 4.0.0. World format 1: a 1.0.0 world opens as it is.

### Added

- The portal's page is sent with a `Link` header naming the stylesheets, fonts and Blazor boot script it loads first, read from the published `index.html`. Behind Cloudflare with Early Hints on, a browser gets them as a `103 Early Hints` response and starts fetching them while the page itself is still on its way.
- Staff with `config.admin` change character applications in the portal: `/apps/chargen/settings` holds the settings `+config chargen` changes, checked the same way (with `chargen-config` installed), and `/apps/chargen/form` the form's sections and fields as rows to edit, in order. Both appear in the app's sidebar under Setup, and on the portal's configuration page as the Character applications tile, whose options site search finds (chargen 2.8.0, chargen-app 2.1.0, chargen-config 1.1.0).
- `chargen-jobs` follows each character application with a job in the Applications bucket: the first `+app/submit` files it in the applicant's name, submitting again writes on it (opening it again if it was closed), withdrawing and returning write on it, and approving closes it. Applications are still decided in `+app` or the portal. Packages that add to chargen's hooks set `` ON`<hook>`<NAME> ``, which runs after the game's own hook, and `` ON`WITHDRAW `` is a new hook (chargen 2.9.0, chargen-jobs 1.0.0, chargen-jobs-help 1.0.0).
- The jobs API's `` INC`API`REPLY `` takes `quiet,1`, which tells only staff, and `keep,1`, which leaves whose turn it is; `` INC`API`CLOSE `` takes `quiet,1`; and `` INC`API`STAFF `` hands a job back to staff, opening it again when it is closed (jobs 1.18.0).
- A portal form field may name a `placeholder`: an example value shown in grey while a text, textarea or number input is empty.
- `help`, `news`, `ahelp` and the portal's help find a command's topic without its `@`: `help feed examples` shows `@feed examples`. The @-name is tried after the topic's own exact and prefix matches, so `help if` still shows `if()`, and before its fuzzy match; the @-name's prefix and fuzzy matches come last.
- `/metrics` reports `sharpmush.messaging.subscription.dropped`, by subscribed subject: portal output (`game.output.*`, `game.room.*`, `game.scene.*`) the server's bridge dropped because it fell behind. Those drops were silent.
- `@function/restrict` and `@command/restrict` take `role^<role>`, `power^<power>`, `flag^<flag>` and `perm^<permission>`, any one of which lets its holder in, `!` in front of one to turn its holders away, and `everyone`. On a built-in function they change its own restriction instead of adding to it, so `@function/restrict cmdlink=everyone` lets anyone use `cmdlink()`, and `!wizard` opens a wizard-only function as in PennMUSH. `cmdlink()`, `sound()`, `music()`, `stopsound()`, `image()`, `pane()`, `clearscreen()`, `prefetch()` and `expirelinks()` declare their Send_OOB requirement this way. See `help restrict`.
- A scene's members, wherever they are, and the others in its room are told when it starts, pauses, resumes or ends: who did it, the scene's number and title, and for a public scene the command that joins it (`[SCENE] Mira started scene 12: The Docks · +scene/join 12 to join`). While a scene runs, they are also told when a pose in it is edited, or an edit is undone or redone (`[SCENE] Mira undid an edit to their pose 34 in scene 12.`). A private scene is announced only to its members. `+config scene/announce=no` turns it off (scene package 1.20.0).
- A scene's page in the portal has Finish and Cancel buttons, each asking once before it runs. Whoever holds `scene.manage` gets every control on any scene (edit, pause, start, finish, cancel), and whoever holds `scene.close` gets Finish.
- The play terminal's settings menu has an "Echo my commands" checkbox. Off hides the commands you send from the output; on (the default) shows them. The choice is kept per browser.
- The play terminal's settings menu has "Hide pages" and "Hide channel messages" checkboxes. On, pages stay in the sidebar's Pages list and channel messages (connect and disconnect lines included) in their channel's view, out of the main output, the ones already there included. Both are off by default and kept per browser, and are offered only while the game sends channels and pages to the sidebar. A portal connection's output now marks each channel line and page as one.
- A visitor playing as a guest on the portal's Play page sees a line above the terminal saying so, with a link to create an account.
- The play terminal's settings menu lists each option by name only; an (i) beside it shows the details on hover, focus or a tap.
- `help markdown` explains the Markdown that help, +help, the wiki and `rendermarkdown()` read: text and code spans, escaping backticks and bars, help and wiki links, blocks, and Markdown inside softcode.
- The portal's Mail page has a Sent list: each message the character sent, newest first, with its recipients and how many of them have read it. A message sent to several people is one row.
- The Mail link in the portal's navigation shows how many inbox messages are unread, and a notice appears when new mail arrives, with a button to read it. comm-feed 1.5.0 pushes each new message to the recipient as the `mail.new` OOB package.
- Boards (bboards 1.8.0): a new comment or reply is announced to the board's readers as a new post is, as `(New BB comment (5/1/1/3) posted to 'General' by Seliana: Test Post)`.
- A world comes with the official package library, SharpMUSH Official (`https://github.com/SharpMUSH/SharpMUSH.Packages`), as a remote, and Admin → Packages → Browse starts with it selected. A world that already has the library, or a remote under that name, keeps what it has. It is added once: a library the administrator removes stays removed, unless a later release moves a package the game has installed out of the server and into the library.
- The `autoset` package (available, not installed, with the `autoset-help` and `autoset-config` bridges): rules kept as a `+config autoset/rules` table give a character roles, and take roles away, when it is created, logs in (every time or the first time), is linked to an account, or gains or loses a role, so `gain` of `approved` runs when a character is approved. A rule can also `@trigger` an attribute of the game's choosing after its roles. `+autoset` lists the rules and `+autoset/apply <player>=<rule>` runs one now. Changing or running the rules needs `game.wizard`, and a rule gives only roles below wizard and below its setter's highest role.
- The ``role`assign`` and ``role`unassign`` events, raised when an object or an account is given a role it did not hold or loses one it held, by `@role/assign`, `@set`, `@power` or the portal's Roles page. Arguments: *objid*, *role*, *account*.

### Changed

- NATS.Net 3.3.2, from 2.7.3. A core subscription now buffers 16,384 messages before it drops one, where it buffered 1,024, so the portal loses less output in a burst, and a ping that cannot be written counts as a missed pong, so a dead broker connection is noticed. A C# plugin that uses the `NatsConnection` its bridge source is handed builds against NATS.Net 3.
- `help sharpmush features` lists what SharpMUSH has that PennMUSH does not, by area: the portal and accounts, roles, the wiki, feeds and dice, plugins (Discord, scenes, world maps, MCP and LSP), packages, softcode, functions, new commands and switches, clients, TinyMUX and RhostMUSH support, and running the game. Each line points to its own help topic.

### Fixed

- In `@function/restrict`, a `!` in front of `wizard`, `admin`, `god`, `noguest`, `nogagged`, `nofixed` or `nobody` takes that restriction off, as in PennMUSH; it turned away whoever met it. A permission or `royalty` in a built-in's restriction replaces what the built-in asks for instead of adding to it, so a restriction already set may now let more in; check `@function <name>`. Restricting a built-in function needs `config.admin` (the Functions power is still enough for `@function`s). A function refused for lacking a permission names it: `#-1 PERMISSION DENIED: NEEDS CHAT.ADMIN`.
- The package library's behaviour tests wait for a step's `@wait 0` follow-up even when its timer has already fired and it is not on the queue yet, so the next step no longer runs ahead of it. The integration test step in CI may take 15 minutes instead of 10; the suite takes 8 to 10 on a hosted runner.
- In MUSHclient and other Pueblo clients, tables, headers, the room description and the connect screen keep their line breaks. Preformatted text went to Pueblo as `<xch_mudtext>` with bare newlines, which MUSHclient ignores; each line now ends in `<BR>` (MarkupString 2.31.2).
- A Pueblo client that answers the hello before its connection is registered (MUSHclient) is shown the connect screen once. It was shown it again after the handshake, as for a client that answered later.
- `connect <character> <password>` takes the password of the account the character is linked to as well as the character's own, so a character made on the web portal, which gets no password of its own, can connect from a MU* client.
- The portal's Mail page shows times in the character's `TZ` zone when it names a known one, where it showed the browser's.
- Boards and Jobs say why they refuse a post, comment or request, such as "Permission denied. Posting on 5 Public needs the approved role." The portal shows it on the board's page and in place of the new-post or new-request form, and a draft (`+bbpost <board>/<title>`, `+request/draft new`) is refused before it starts.
- Boards: reading the conversation that holds a post's new comments (`+bbread 5/1/1/3`, or opening it in the portal) marks the post read, so it no longer shows as new.
- Boards and Jobs show times in the reader's time zone (their `TZ` attribute, set with `+timezone`), in the terminal and the portal, where they showed the game's.
- A reply in a board's conversation view sits just right of the comment it answers in the portal terminal, where it was pushed half the row across (MarkupString 2.31.1).
- An empty list's button (Who is online and Go home on Play's Here and Exits cards, Add a passkey) sits on its own line under the sentence instead of squeezing it into a narrow column.
- Play's Here card shows each character's full name, wrapping to a second line, where it showed only the first word ("The" for "The Foo").
- Coming back to the play output from a channel or a conversation keeps it where it was: on the newest line if you were following it, or on the line you were reading. It landed a screen or more higher, further the longer the scrollback.
- An open portal tab follows a change to its account's permissions without a page reload: a character approved, set WIZARD or given a power sees the new pages and controls at once, and one that loses them stops seeing them. The same holds when a role's permissions are edited.
- Help shows attribute paths such as ``LOG`RADIO`` whole in code examples (`help @feed taps`, `help palette`, `help event list` and others), where a backtick in the path cut the example short and left stray markup. A `\|` in a table's code span shows as `|`, as on the Docs site (`help named arguments`). Census help is version 1.0.3.
- `Metrics:Port=0` (game server) and `ConnectionServer:MetricsPort=0` (connection server) turn metrics off: no port answers `/metrics`, where they moved the scrape onto the main web port, which a reverse proxy publishes.

[1.0.1]: https://github.com/SharpMUSH/SharpMUSH/compare/v1.0.0...v1.0.1

## [1.0.0] - 2026-11-14

The first release. Plugin contract 4.0.0. World format 1.

### The server

- A MUSH server on .NET 11 that aims at PennMUSH compatibility: the softcode parser, commands, functions, flags, locks, attributes, zones, parents, the queue, `@mail` and channels.
- Imports a PennMUSH database and its `mush.cnf` from the setup wizard. Colour codes that cannot be converted safely are removed, with a warning. Differences from PennMUSH are listed in `help pennmush compatibility`.
- Stores the world in an embedded LMDB database (the `lightning` provider): one directory per world, no database server to run. `@backup` copies a live world without stopping it; `@storage` reports space and history retention.
- Three processes: the game server, a socket server that owns client connections and keeps them across game server restarts, and a rendering worker. NATS connects them. The socket server and the rendering worker are native binaries, compiled ahead of time. The Compose files in `deploy/` run the set.
- Telnet with TTYPE, CHARSET, MSSP, GMCP, MXP and Pueblo; WebSocket clients; ASCII output for clients without UTF-8, and a screen-reader mode.
- Styled text is MarkupString, rendered for each client's protocol and width. Listings and panels follow the game's `layout_border` and `layout_theme`.
- Roles and permissions in place of fixed wizard and royalty bits, managed with `@role`. Secrets are stored encrypted and never readable from softcode.
- Softcode packages (`package.yaml`) installed, upgraded and rolled back from the portal. 110 packages are bundled with the server, counting each system's help, configuration and portal packages. Among them are jobs, bulletin boards, scenes, chargen, a wiki reader, `+who`/`+where` and the onboarding tutorial.
- C# plugins built against the plugin contract: Discord, Scene, World (grid maps), a language server for softcode and an MCP server are bundled.

### The portal

- A web portal served by the game server: account sign-in, characters, a terminal, scenes, mail, a wiki with semantic facts, a softcode editor, and administration for configuration, roles, packages, backups and moderation.
- A setup wizard on first boot: claim the admin account, import a PennMUSH world, choose handlers and the bundled packages.
- Themes, including built-in genre, anime, console and tabletop role-playing game, fan-game setting, game-menu, creature-game and Chinese history themes, and staff stylesheets. Any theme can mix how menus mark the current line, button shapes, card materials, meters, motion and atmosphere.

### Upgrading

- There is nothing to upgrade from. Worlds written by development builds from before 6 October 2026 cannot be opened.
- A world is stamped with its format. A server refuses a world stamped newer than its own.
- Requires the .NET 11 runtime. The Docker images carry it.

[1.0.0]: https://github.com/SharpMUSH/SharpMUSH/releases/tag/v1.0.0

## [0.9.0] - Intial Commit
A semi-pre-release before 1.0.0 to help shift Latest.
