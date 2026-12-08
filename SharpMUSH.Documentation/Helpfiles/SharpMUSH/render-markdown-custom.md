<!-- help-article
{
  "corpus": "help",
  "id": "render-markdown-custom",
  "lookup": "rendermarkdowncustom()",
  "since": "0.9.0",
  "aliases": [
    "rendermarkdowncustom"
  ],
  "sections": [
    {
      "id": "arguments",
      "heading": "Arguments",
      "lookup": "rendermarkdowncustom arguments"
    },
    {
      "id": "custom-template-system",
      "heading": "Custom Template System",
      "lookup": "rendermarkdowncustom custom template system"
    },
    {
      "id": "supported-template-attributes",
      "heading": "Supported Template Attributes",
      "lookup": "rendermarkdowncustom supported template attributes"
    },
    {
      "id": "table-templates",
      "heading": "Table templates",
      "lookup": "rendermarkdowncustom table templates"
    },
    {
      "id": "table-fields",
      "heading": "Table fields",
      "lookup": "rendermarkdowncustom table fields"
    },
    {
      "id": "container-templates",
      "heading": "Container templates",
      "lookup": "rendermarkdowncustom container templates"
    },
    {
      "id": "spoiler-templates",
      "heading": "Spoiler templates",
      "lookup": "rendermarkdowncustom spoiler templates"
    },
    {
      "id": "inline-templates",
      "heading": "Inline templates",
      "lookup": "rendermarkdowncustom inline templates"
    },
    {
      "id": "link-templates",
      "heading": "Link templates",
      "lookup": "rendermarkdowncustom link templates"
    },
    {
      "id": "template-arguments",
      "heading": "Template arguments",
      "lookup": "rendermarkdowncustom template arguments"
    },
    {
      "id": "table-cells",
      "heading": "Table cells",
      "lookup": "rendermarkdowncustom table cells"
    },
    {
      "id": "command-links",
      "heading": "Command links",
      "lookup": "rendermarkdowncustom command links"
    },
    {
      "id": "example-usage",
      "heading": "Example Usage",
      "lookup": "rendermarkdowncustom example usage"
    },
    {
      "id": "list-examples",
      "heading": "List examples",
      "lookup": "rendermarkdowncustom list examples"
    },
    {
      "id": "combined-example",
      "heading": "Combined example",
      "lookup": "rendermarkdowncustom combined example"
    },
    {
      "id": "wiki-link-example",
      "heading": "Wiki link example",
      "lookup": "rendermarkdowncustom wiki link example"
    },
    {
      "id": "table-example",
      "heading": "Table example",
      "lookup": "rendermarkdowncustom table example"
    },
    {
      "id": "table-example-output",
      "heading": "Table example output",
      "lookup": "rendermarkdowncustom table example output"
    },
    {
      "id": "notes",
      "heading": "Notes and errors",
      "lookup": "rendermarkdowncustom notes"
    }
  ]
}
-->
# rendermarkdowncustom()

`rendermarkdowncustom(<markdown>, <object>[, <width>[, <spoiler>]])`

rendermarkdowncustom() renders Markdown text as [rendermarkdown()] does, but lets attributes on `<object>` draw each kind of element. Use it to give headings, lists, links and tables a look of your own.

## Arguments

- `<markdown>` - the Markdown text to render
- `<object>` - the object that holds the template attributes
- `<width>` - the most columns the output may use, from 10 to 1000. 78 by default
- `<spoiler>` - a spoiler's number, counting the Markdown's spoilers from 1 in the order they appear. Only that spoiler is drawn, opened: its title, then what it hides. A spoiler inside it stays closed

Without a ``RENDERMARKUP`TABLE`` template, a table with headings spans the whole `<width>`, and its last column takes the room its cells leave, so its heading rule matches a screen drawn around it. `rendermarkdown()` keeps a table as wide as its cells.

## Custom Template System
Each kind of element has a template attribute, named below. When `<object>` has it, the attribute is evaluated with the element's parts as arguments, and its result is drawn in the element's place. When it does not, the element is drawn as `rendermarkdown()` draws it.

Each argument is passed by position and by the name shown in the list below (see [named arguments]): a link template can read its URL as %1 or as `%<url>`. A name means the same thing in every template: `%<text>` is always the element's text.

## Supported Template Attributes
- ``RENDERMARKUP`H1`` - Heading level 1 rendering
  - `%0` or `%<text>` - The heading content (already formatted with base styles)
  
- ``RENDERMARKUP`H2`` - Heading level 2 rendering
  - `%0` or `%<text>` - The heading content (already formatted with base styles)
  
- ``RENDERMARKUP`H3`` - Heading level 3 rendering
  - `%0` or `%<text>` - The heading content (already formatted with base styles)
  
- ``RENDERMARKUP`CODEBLOCK`` - Code block rendering
  - `%0` or `%<code>` - The code content (plain text, newlines separated)
  
- ``RENDERMARKUP`LISTITEM`` - List item rendering
  - `%0` or `%<ordered>` - Is ordered list? (1 for ordered, 0 for unordered)
  - `%1` or `%<number>` - Item number, 1-based (the first item is `1`)
  - `%2` or `%<text>` - The list item content
  
- ``RENDERMARKUP`QUOTE`` - Block quote rendering
  - `%0` or `%<text>` - The quote content (already rendered)
  
## Table templates

- ``RENDERMARKUP`TABLE`` - Table rendering. Receives the table described as a single JSON object, so a template can lay the table out itself
  - `%0` or `%<table>` - The table, as JSON:
    ```json
    {
      "width": 78,
      "align": ["<", "-", ">"],
      "widths": [22, 22, 22],
      "head": ["Command", "Effect", "Cost"],
      "rows": [["`@wiki`", "Show the **index**", "0"]]
    }
    ```

## Table fields

``RENDERMARKUP`TABLE`` receives these fields in `%0`:

- `width` - the width this render was asked for. Not the same as `width(%#)`: the caller may have chosen a fixed width, and a table laid out to a different one disagrees with the prose around it
- `align` - one entry per column: the `align()` justification character, `<` left, `-` centre, `>` right, and `<` for a column the table does not align. Ready to concatenate with a width into an `align()`/`lalign()` spec
- `widths` - one integer per column, the width the default renderer would use. Computed from the *rendered* cell content, which is why a template cannot work it out from the raw source it is given: `**index**` is nine characters of source and five on screen
- `head` - the header row's cells; an empty array when there is no header row
- `rows` - the body rows, an array of arrays. A row shorter than the table is padded with empty cells, so every row has one cell per column

There is no column count: `align` and `widths` already have exactly one entry per column. Read it with `json_query(json_query(%0,get,widths),size)`.

## Container templates

- ``RENDERMARKUP`CONTAINER`` - Custom container (`::: name args`) rendering
  - `%0` or `%<directive>` - The directive name (`category`, `pagelist`, `recent`, `facts`, `seealso`, or your own)
  - `%1` or `%<options>` - The rest of the fence line, empty if there is none
  - `%2` or `%<text>` - The container's contents, rendered (see the note below). For a `::: seealso` footer of names only, that is the topics separated by `, `
  - `%3` or `%<listing>` - For a wiki listing (`category`, `pagelist`, `recent`, `facts`), the pages it lists, as `rendermarkdown()` shows them (see [rendermarkdown containers]). Empty for any other container
  
## Spoiler templates

- ``RENDERMARKUP`SPOILER`` - A closed `:::spoiler` as a client that cannot open it in place shows it. With this template, each spoiler's line carries its number. A browser still gets a show/hide, and the template never sees what the spoiler hides
  - `%0` or `%<number>` - Its number, from 1, as `<spoiler>` takes it
  - `%1` or `%<title>` - Its title, plain. Empty when it has none
  - `%2` or `%<line>` - The line drawn without the template, `> Spoiler 1: Title` in an ASCII client

The template runs with the caller's registers, so a %q-register set before the call can name the page being read:

```
&RENDERMARKUP`SPOILER #123=cmdlink(%2,+read %q<page>=%0)
think setq(page,lore)[rendermarkdowncustom(:::spoiler%[Act 3%]%rThe keeper.%r:::,#123)]
think rendermarkdowncustom(:::spoiler%[Act 3%]%rThe keeper.%r:::,#123,78,1)
```

Output:

```
> Spoiler 1: Act 3
| > Spoiler 1: Act 3
| The keeper.
```

The first line is a link that runs `+read lore=1` where the client shows links.

## Inline templates

- ``RENDERMARKUP`BOLD`` - Bold (`**text**`) rendering
  - `%0` or `%<text>` - The emphasised text, plain
  
- ``RENDERMARKUP`ITALIC`` - Italic (`*text*`) rendering
  - `%0` or `%<text>` - The emphasised text, plain
  
- ``RENDERMARKUP`UNDERLINE`` - Underline rendering
  - `%0` or `%<text>` - The underlined text, plain
  
- ``RENDERMARKUP`INLINECODE`` - Inline code (`` `text` ``) rendering
  - `%0` or `%<code>` - The code text (plain text)
  
- ``RENDERMARKUP`IMAGE`` - Image (`![alt](url)`) rendering
  - `%0` or `%<alt>` - The alt text, plain and trimmed; empty if there is none
  - `%1` or `%<url>` - The image URL
  
- ``RENDERMARKUP`TASKLIST`` - Task list marker (`- [x]`) rendering
  - `%0` or `%<checked>` - Is it ticked? (1 for `[x]`, 0 for `[ ]`)

## Link templates

- ``RENDERMARKUP`LINK`` - Link rendering. Not called for a link with no URL, which is not a link and renders as its own text
  - `%0` or `%<text>` - The link text as it would be shown, plain (the URL, if the link has no text)
  - `%1` or `%<url>` - The URL, or the command for a command link
  - `%2` or `%<command>` - Is it a command link? (1 for a command, 0 for a URL)
  - `%3` or `%<title>` - The link title/hint, empty if there is none
  
- ``RENDERMARKUP`WIKILINK`` - Wiki link (`[[Page Name]]`) rendering. Not called for a link with no display text, which renders as nothing
  - `%0` or `%<text>` - The display text, plain
  - `%1` or `%<page>` - The `@wiki` page reference, always fully qualified as `<namespace>:<slug>`
  - `%2` or `%<title>` - The target page's title
  
- ``RENDERMARKUP`AUTOLINK`` - Autolink (`<https://example.com>`) rendering. Not called for an autolink with no URL, which renders as nothing
  - `%0` or `%<url>` - The URL, which is also the text shown

## Template arguments

An argument is plain text wherever the built-in rendering of that element uses plain text. `BOLD`, `ITALIC` and `UNDERLINE` get the text with any nested markup removed, and so do `LINK`'s `%0` and `IMAGE`'s `%0`. The headings, `LISTITEM`, `QUOTE` and `CONTAINER` get content that is already rendered, as the list above says. Softcode cannot tell the two apart, so each argument is always one or the other.

### Empty elements

A template is not called where the built-in rendering draws nothing, or does not treat the element as that kind of element: a link with no URL, a wiki link with no display text, an autolink with no URL, or a table with no rows. A template changes how an element is drawn. It cannot make one appear.

## Table cells

Table cells are Markdown source, not rendered text: a cell reading `**loud**` arrives with its asterisks. Call `rendermarkdown()` on a cell to format it. A literal pipe is written `\|` in a table and arrives as written, because `rendermarkdown()` is what turns it into `|`.

Use `json_map()` to walk the JSON, not string functions. It can walk `rows` and then each row's cells, so one helper handles a row and another a cell. It passes the helper the element's type as `%0`, its value as `%1` and its index as `%2`. A string arrives as its text, and an array or object as its JSON. Because the value is in `%1`, not `%0`, the example below needs a small `ROWJ` helper to pass a row on to `u()`.

Templates are evaluated with the *caller* as executor, so `me` inside one is the player, not the object the templates live on. Address helper attributes by dbref.

## Command links

SharpMUSH help writes a bare `[topic]` for a link to a help topic. The renderer turns it into a command link, whose `%1` is the command `help <topic>` rather than a URL. `%2` tells the two apart: when it is 1, draw the link so the client runs it; when it is 0, draw it so the client opens it.

## Example Usage
Colour headings with the reader's theme. `tone()` takes a theme colour's name, so each reader sees their own theme's colour, on a light theme as well as a dark one:
```sharp
&RENDERMARKUP`H1 #123=[ansi(h,tone(primary,%0))]
&RENDERMARKUP`H2 #123=[tone(secondary,%0)]
think rendermarkdowncustom(# My Heading, #123)
```
Output:
```markdown
My Heading
==========
```
(heading in bold, in the theme's primary colour)

Set up a custom code block with a header line:
```sharp
&RENDERMARKUP`CODEBLOCK #123=[tone(warning,CODE:)]%r[ansi(h,%0)]
think rendermarkdowncustom(``````%rvar x = 42;%r```````, #123)
```
Output:
```text
CODE:
  var x = 42;
```
(CODE: in the theme's warning colour, the code in bold)

## List examples

Set up custom list items with colored bullets:
```sharp
&RENDERMARKUP`LISTITEM #123=[if(%0,tone(primary,%1.) %2,tone(info,*) %2)]
think rendermarkdowncustom(- First%r- Second%r- Third, #123)
```
Output:
```markdown
* First
* Second
* Third
```
(bullets in the theme's info colour)

Ordered list with custom template:
```sharp
&RENDERMARKUP`LISTITEM #123=[if(%0,tone(primary,%1.) %2,tone(info,*) %2)]
think rendermarkdowncustom(1. First%r2. Second%r3. Third, #123)
```
Output:
```markdown
1. First
2. Second
3. Third
```
(numbers in the theme's primary colour)

## Combined example

Several templates together:
```sharp
&RENDERMARKUP`H1 #123=[ansi(h,tone(primary,%0))]
&RENDERMARKUP`LISTITEM #123=[tone(success,->)] %2
&RENDERMARKUP`QUOTE #123=[tone(muted,%0)]
think rendermarkdowncustom(# Tasks%r%r- Do this%r- Do that%r%r> Important note, #123)
```
Output:
```markdown
Tasks
=====

-> Do this
-> Do that

  Important note
```
(heading in the primary colour, arrows in the success colour, quote in the muted colour)

## Wiki link example

Spell out where a wiki link goes, instead of only styling it:
```sharp
&RENDERMARKUP`WIKILINK #123=[tone(info,%0)] %(@wiki %1%)
think rendermarkdowncustom(See %[%[Help:Markdown Guide%]%] first., #123)
```
Output:
```markdown
See Markdown Guide (@wiki help:markdown_guide) first.
```
`%1` always includes the namespace, so the command it builds finds the page whichever namespace the link was written in. Under `@wiki` a wiki link is already a command link and needs no template; this one is for games that want to draw it differently. `%[`, `%]`, `%(` and `%)` pass literal brackets and parentheses through the parser.

## Table example

A table template receives the table as JSON and lays it out itself. This one rebuilds the default look with `lalign()`:
```sharp
&FUN`VAL #123=%1
&FUN`TABLE`SPEC #123=%1[json_query(%q<wd>,get,%2)]
&FUN`TABLE`CELL #123=[rendermarkdown(%1,[max(10,json_query(%q<wd>,get,%2))])]
&FUN`TABLE`ROW #123=[lalign(%q<spec>,[json_map(#123/FUN`TABLE`CELL,%0,|)],|)]
&FUN`TABLE`ROWJ #123=[u(#123/FUN`TABLE`ROW,%1)]
&FUN`TABLE`HEAD #123=[ansi(h,[u(#123/FUN`TABLE`ROW,[json_query(%0,get,head)])])]
&FUN`TABLE`RULE #123=[repeat(-,%q<tw>)]
&FUN`TABLE`BODY #123=[json_map(#123/FUN`TABLE`ROWJ,[json_query(%0,get,rows)],%r)]
&RENDERMARKUP`TABLE #123=[setq(wd,json_query(%0,get,widths))][setq(spec,json_map(#123/FUN`TABLE`SPEC,[json_query(%0,get,align)],%b))][setq(tw,add(lmath(add,[json_map(#123/FUN`VAL,%q<wd>,%b)]),sub(json_query(%q<wd>,size),1)))][jiter(#123/FUN`TABLE`HEAD #123/FUN`TABLE`RULE #123/FUN`TABLE`BODY,%0,%r)]
think rendermarkdowncustom(| Command | Effect | Cost |%r|:---|:-:|--:|%r| @wiki | Show the **index** | 0 |%r| @wiki/search | Find pages | 1 |%r| @wiki/audit | Staff report |, #123, 40)
```

## Table example output

Output:
```markdown
Command          Effect     Cost
--------------------------------
@wiki        Show the index    0
@wiki/search   Find pages      1
@wiki/audit   Staff report
```
(header in bold, `index` bold because the cell was passed through `rendermarkdown()`, and the short last row padded out by `lalign()`)

Three registers are computed once from the payload: `%q<wd>` keeps `widths` as JSON for indexed lookup, `%q<spec>` zips `align` with `widths` into an `align()` width spec, and `%q<tw>` is the table's own width. `jiter()` then fans the payload across the three bands, each receiving it as `%0`.

`json_map()` passes the element's value as `%1` and its index as `%2`. `SPEC` and `CELL` use the index to find their column's width, and ``FUN`TABLE`ROWJ`` only moves the value into `%0` for `u()`. ``FUN`TABLE`ROW`` and ``FUN`TABLE`CELL`` read `%q<spec>` and `%q<wd>` from the enclosing call, so a `ulocal()` in this chain would break them. The `max(10,...)` is `rendermarkdown()`'s own minimum width, which a narrow column can fall under.

## Notes and errors

### Elements without templates

Every element the renderer can be asked to style is in the list above. What is left renders with fixed behaviour and has no hook: plain text, paragraphs, line breaks, horizontal rules, raw HTML, and the individual rows and cells of a table, which arrive as part of `TABLE` rather than as hooks of their own.

### Notes
- An element with no template on the object is drawn the default way.
- Headings, list items, quotes and containers get already-rendered content.
- If a template fails, the element is drawn the default way.

### Error Handling
- `#-1 INVALID WIDTH (must be 10-1000)` when `<width>` is out of range.
- `#-1 NO SUCH SPOILER` when `<spoiler>` is not a number from 1 to the number of spoilers.
- `#-1 <locate error>` when `<object>` cannot be found.
- `#-1 ERROR RENDERING MARKDOWN: <error>` when the Markdown cannot be parsed.

::: seealso
- [rendermarkdown()]
- [GET()]
- [u()]
- [ANSI]
- [Markdown]
- [wiki]
:::
