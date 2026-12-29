`+help` is this game's own help: the topics its installed packages carry, and the ones its
staff have written. The engine's built-in commands are documented separately, under `help`.

## Reading

- `+help` — a compact grid of source links
- `+help <topic>` — a topic; `*` and `?` wildcard, so `+help scene*` works
- `+help <source>` — its topic list when no topic matches the name
- `+help <source>/<topic>` — when two sources claim the same name
- `+help/list [<source>]` — every topic, or one source's
- `+help/search <text>` — topic names and bodies containing the text
- `+help/sources` — source descriptions, registry objects and topic counts

A topic can have subtopics, named after a `/`: `+help scene/join` is the subtopic `join` of
`scene`. A name can be several words, as in `+help house rules/pets`.

A command finds the topic that
shows it, so `+help +scene/join`, `+help event` and `+help +events` all work. A word that
is no topic's name finds the topics whose names start with it or hold it: `+help join`.
When several match, they are listed, and `+help/2 <topic>` shows the next page.

A long listing comes in pages, and the page is a last switch: `+help/list/2`,
`+help/search/3 combat`. Without one, you get the first.

A switch can be cut short to any beginning no other switch has: `+help/l` is `+help/list`.

**See also:** [[search|help:plus-help.search]] · [[sources|help:plus-help.sources]]
