The wiki holds this game's longer-form writing — setting, theme, policy — and `+wiki` reads
it without leaving the game. Staff edit it with `@wiki` or through the portal.

- `+wiki` — what is there, by namespace
- `+wiki <page>` — read one, rendered
- `+wiki <page>=<n>` — open the page's spoiler `<n>`
- `+wiki/list [<namespace>]` — every published page, or one namespace's
- `+wiki/search <text>` — pages matching the text; `*` and `?` are wildcards
- `+wiki/recent [<n>]` — what changed lately, 1 to 50 pages
- `+wiki/category [<name>]` — the pages in a category, or every category
- `+wiki/info <page>` — a page's title, categories and revision

The namespaces are `main`, `help`, `character`, `system` and `category`. A page is named
`<namespace>:<slug>` (`help:markdown_guide`); a main page by its slug alone. A slug main has
no page for is looked for in the others, so `+wiki god` opens `character:god`. Its categories
are not part of its name: they are listed under the article, the same in every language,
and staff set them with `@wiki/category <page>=<name>, <name>`. A long listing comes in
pages, and the page is a last switch: `+wiki/list/2 main`.

A spoiler is a closed line in an article, `Spoiler 1: Title`. `+wiki <page>=1` shows what
it hides; in a client that can click, the line itself does.

A switch can be cut short to any beginning no other switch has: `+wiki/c` is `+wiki/category`.

Drafts are invisible here — a page appears once it is published.
