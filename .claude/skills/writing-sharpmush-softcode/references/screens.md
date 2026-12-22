# Screens

Drawing output with the layout functions, and panels with command links. Pictures, forms, charts, moments and named regions are in [web.md](web.md).

**Contents:** Layout functions · Chat cards: panels with command links

## Layout functions

**Draw screens with the layout functions.** `help layout functions`. Describe the shape once; a telnet client gets box art at its own width, a client without UTF-8 gets ASCII, the web portal gets a card, a table and a definition list, a screen reader the content alone. Hand-padded `align()`/`center()` output is one fixed text for all of them; a titled divider is `rule(<title>)`.

| Want | Use |
|---|---|
| Titled frame | `box(<body>, <title>)` |
| Divider / footer | `rule(<title>)` on its own line inside the box; footer = `[rule()]%r<text>` |
| `Label: value` sheet | `fields(, <label>, <value>, …)`; `{{"cols":2}}` for two columns |
| Sheet from computed lists | `lfields(<opts>, <labels>, <values>, <delim>)`, the labels and values as two lists; `%*<\|>` as the delimiter when a value may hold anything, each typed value through `unmark()` |
| Table, rows written out | `datatable(<opts>, <h1>\|<h2>, <c1>\|<c2>, …)` |
| Table, a row per record | `ldatatable(<opts>, <h1>\|<h2>, iter(<list>,<c1>\|<c2>,,%*<^>), %*<^>)`, one `iter()` for all rows |
| Table from computed lists | `datacolumns(<opts>, <heading>\|<cells…>, …)`, one `iter()` per column |
| A variadic layout from a computed list | the l-form: `ldatatable()`, `lflex()`, `ltree()`, `lnode()` take the items as one list, then a delimiter; `lfields()` takes the labels and values as two lists and one delimiter for both; a list of layouts or of player text needs a marked delimiter, such as `%*<^>`, which splits only where it is marked |
| Names in columns / a list / a tree | `grid()` / `bullets()` / `tree()` + `node()` |
| Blocks in named regions, a whole sheet | `areas()`, see [web.md](web.md) |
| Side by side | `flex(<opts>, item(<content>, <width>), …)` |
| Panes in a box, lines joined to its edges | `box(flex({{"join":true}}, item(<a>%r[rule()]%r<b>, <width>), <c>), <title>)`; see `help flex() panes` |
| Bar / status tag | `gauge(<v>, <max>, <label>)` / `badge(<text>, ok\|warn\|error\|info\|muted)` |
| A panel for one thing (a character, an item, a post) | `card(<body>, <title>, <footer>, <options>)`; options `{{"background":"info"}}` tint it in a `tone()` colour |
| One figure / a row of figures | `stat(<value>, <label>, <note>, <tone>)`; a row is a `flex()` of them |
| Progress through stages | `steps(<current>, <list>, <delim>)`, the current stage by number or name |
| Dated history | `timeline(, <when>, <entry>, …)`; `ltimeline(, <list>, <delim>)` takes one when/entry list |
| Where the reader is / page N of M | `crumbs(<item>, …)` / `pager(<page>, <pages>, <previous>, <next>)`; write each item and previous/next as a `cmdlink()` or the command itself |
| Panes / a closed summary | `tabs(<opts>, <label>, <content>, …[, <otherwise>])` / `details(<summary>, <content>[, <otherwise>])`; only the portal switches or opens them, every other client gets `<otherwise>`, so make it the command that shows the content (without it, `tabs()` sends every pane and `details()` only the summary line) |
| A note not to miss | `callout(note\|tip\|important\|warning\|danger\|secret, <body>, <title>)` |
| A command's message to the player | `notice(<SOURCE>, <text>, ok\|warn\|error\|info)`: `[JOBS] Warning: There is no job 12.`; `warn` for a typing mistake, `error` only for permission refusals and real failures; one source name per package, in capitals |

- **Leave the width empty.** Empty means the width of the connection that ran the command, and each telnet reader is re-sent it at their own; that is what makes `@remit` right for a whole room. `width(%#)` pins every reader to the enactor's width; a number pins everyone. No column arithmetic (`sub(width(%#),37)`): table columns size from their content.
- **Options are one JSON object**: inline with doubled braces, `box(x,T,,{{"title":"left"}})`, or `json(object,…)` when a value is computed. A misspelled key errors (`#-1 UNKNOWN LAYOUT OPTION`). An inline `\n` is eaten by evaluation and silently becomes `n`; write `%r` instead (`{{"delim":"%r"}}`). An option error names the option (`#-1 LAYOUT OPTION GROW: INVALID ARGUMENT`), and broken JSON says what it expected and where.
- **Nesting is by line.** A `fields()`/`datatable()`/`flex()`/`tree()` on a line of its own inside `box()` keeps its layout; a `rule()` on its own line becomes a divider meeting the box's sides. After other text on the same line, a block layout falls apart. Inline pieces (`badge()`, `cmdlink()`) are fine anywhere.
- **Tables: say what to keep.** Too wide, wrapping columns shrink first, then the highest `"priority"` number is dropped. A wrapping column with no `"min"` shrinks to a letter per line before anything drops. Mark names, numbers, times and statuses `"nowrap"` (shown whole or not at all), leave free text wrapping with a `"min"`, give droppable columns priority 2+. `<` `-` `>` before a heading aligns its column. Give the free-text column a `"grow"` share (`"grow":"|1"`) to span the screen; without one a table is as wide as its cells.
- **Player text in a table needs a marked delimiter.** Cells split at `|`, and a title can hold one. Write the cell delimiter marked into the options, `{{"delim":"%*<^>"}}`, and separate cells with `%*<^>`; `json()` drops the mark. Put typed text through `unmark()` first, or a player's own `%*<^>` splits the cell. The option lists (`nowrap`, `priority`, ...) split on the same delimiter. See `help list separators`.
- **In `package.yaml`, `{{` is an object reference**, so `{{"title":"left"}}` fails the install. Write constant options there as `lit({"title":"left"})`, and `json(object,…)` only when a value is computed.
- **A `{{ref}}` is looked up on the object running the code** (it installs as `[v(PM`REFS`…)]`). Code another package `@include`s or `u()`s runs as that package's object, which holds none of your refs: name the caller `%!` and pass your own object in a register. Read another package's attached ref with `u()`, not `get()`.
- **An empty table still draws its headings** — `if(words(%q<l>),<table>,No scenes.)`.
- **Build the layout last.** `left()`, `edit()` or other text surgery on a layout leaves plain text: no per-reader width, no portal structure. Colour goes in the cells, a border piece (`"top":"[ansi(hb,=)]"`) or `gradient()`.
- **Colour a meaning with `tone(<colour>,<text>)`, not `ansi()`**: an OOC aside, a radio call, a warning. The colour is a theme colour's name (`foreground`, `primary`, `secondary`, `tertiary`, `muted`, `success`, `warning`, `error`, `info`) and is painted from each reader's own `@theme` when the line is sent, and from their portal theme in the portal. Keep `ansi()` for colour that is the point, such as a name colour a player chose.
- **Forms never invent actions.** A link or command a reader can use is one you wrote into the call, and the options only change the look. Everything inside `tabs()` and `details()` is sent to the reader, closed or not: keep out what they may not see.
- **Keep text to copy outside `box()`, `card()` and `callout()`.** Their sides are part of every telnet line, so a copied command picks them up.
- **Don't pick the game's border.** `layout_border` is the default style; pass `"border"` only where a box should differ from the rest.
- `rendermarkdown(<md>[, <width>])` renders CommonMark to ANSI; a width outside 10–1000 is an error, not clamped, so guard a computed width with `bound(…,10,1000)`. Inside a box, render at `bound(sub(width(%#,78),4),10,1000)` (two borders, two pads). `rendermarkdowncustom(<md>, <obj>[, <width>])` adds `` RENDERMARKUP`<ELEMENT> `` templates held on `<obj>`.
- `align(<widths>, <col>…)` remains for fixed-width text that must stay text (a log line, a channel message): ANSI belongs in the spec (`28X(hc)`), not round the content.

## Chat cards: panels with command links

A roll result with Apply, an invitation with Accept and Decline: `box()` or `card()` and `fields()` draw the panel, `cmdlink(<text>, <command>, <hint>)` each button. Worked example: [Chat Cards](https://sharpmush.com/guides/chat-cards/); every form: [Cards, Tabs and Other Page Forms](https://sharpmush.com/guides/page-forms/).

- `cmdlink()` needs no power: anyone may make one, since a click only sends what the reader could type. A new thing is created `NO_COMMAND`: `@set <obj>=!no_command` before its `$`-commands match.
- **Names in a pose as links**: `renderplayers(<obj>/<attr>, <text>[, <count>[, <players>[, <prefix>[, <options>]]]])` calls the attribute for each player name in the text (`%0` dbref, `%1` the name as written, `%2` the whole match) and keeps the text's markup: `` &LINK obj=cmdlink(%1,+finger %0) ``. Whole words, any case, full names and aliases; `<count>` 1 by default, 0 every time, -1 off. `help renderplayers()`.
- **A click is the reader typing the command.** `%#` is whoever clicked, and anyone can type the same line, so sending the card to one player limits nothing. Every command behind a link checks `%#`: `` @assert strmatch(get(me/DATA`%0`TO),%:)=… `` for "only the player it was sent to", `permission(%#, <perm>)` for staff.
- The link names an id (`+invite/accept 3`), never a name or player text. Check it (`isint(%0)`) before it becomes part of an attribute name, look the rest up, and remove or mark the record after acting, so a second click finds nothing.
- Make the link text the command itself: a client that cannot click shows the text, and its reader can type it.
