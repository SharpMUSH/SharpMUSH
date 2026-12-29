<!-- help-article
{
  "corpus": "help",
  "id": "wiki",
  "lookup": "wiki",
  "since": "0.9.0",
  "aliases": ["@WIKI", "@WIKI/SOURCE", "@WIKI/DRAFT"],
  "sections": [
    {"id": "viewing-and-discovery", "heading": "Viewing and discovery", "lookup": "wiki viewing and discovery", "aliases": ["@WIKI/VIEW", "@WIKI/LIST", "@WIKI/RECENT"]},
    {"id": "search", "heading": "Searching", "lookup": "wiki search", "aliases": ["@WIKI/SEARCH"]},
    {"id": "reading-source", "heading": "Reading source", "lookup": "wiki reading source", "aliases": ["@WIKI/MD"]},
    {"id": "reading-drafts", "heading": "Reading drafts", "lookup": "wiki reading drafts"},
    {"id": "drafts-in-listings", "heading": "Drafts in listings", "lookup": "wiki drafts in listings"},
    {"id": "locale-selection", "heading": "Translations and locales", "lookup": "wiki locale selection"},
    {"id": "modifiers", "heading": "Modifiers", "lookup": "wiki modifiers"},
    {"id": "linking", "heading": "Linking pages", "lookup": "wiki links"},
    {"id": "subpages", "heading": "Subpages", "lookup": "wiki subpages"},
    {"id": "sections", "heading": "Sections and heading links", "lookup": "wiki sections"},
    {"id": "embeds", "heading": "Embedding pages", "lookup": "wiki embeds"},
    {"id": "embed-options", "heading": "Embed options", "lookup": "wiki embed options"}
  ]
}
-->
# Wiki

- `@wiki <page>`
- `@wiki/<switch> <page>[=<value>]`

@wiki is the in-game interface to the shared wiki. Wiki pages live in the same database the web portal serves, so anything you create or edit in-game appears on the website immediately, and vice versa.

Page targets may carry a namespace prefix: `Help:Markdown Guide` refers to the page "Markdown Guide" in the help namespace. Without a prefix, pages live in the main namespace. Valid namespaces: main, help, character, system, category.

Page content is Markdown; see [rendermarkdown supported markdown features], or the wiki's own "Help:Markdown Guide" page. The `/noeval` switch may be combined with any `@wiki` switch to suppress softcode evaluation of the arguments.

- [wiki viewing and discovery]: reading and listing pages
- [wiki search]: searching every locale, and what is hidden
- [wiki reading source]: a page's Markdown, exactly as stored
- [wiki reading drafts]: unpublished pages and who may read them
- [wiki drafts in listings]: how drafts stay out of discovery
- [wiki locale selection]: your locale, and reading translations
- [wiki modifiers]: the `/source`, `/md` and `/draft` modifiers
- [wiki links], [wiki subpages]: links, and pages below a page
- [wiki sections]: one section of a page, and links to a heading
- [wiki embeds], [wiki embed options]: one page shown in another
- [wiki editing]: creating, editing, translating, rolling back
- [wiki administration]: deleting, publishing, permissions
- [wiki categories]: filing pages in categories, and pinning
- [wiki facts]: a page's facts, like a spell's level

::: seealso
- [WIKI()]
- [@config wiki]
- [wiki administration]
- [wiki categories]
- [wiki editing]
:::

## Viewing and discovery

- `@wiki <page>` or `@wiki/view <page>` - display a page
- `@wiki <page>#<heading>` - display one section of a page (see [wiki sections])
- `@wiki/list [<namespace>]` - list pages
- `@wiki/category <name>` - list the pages and subcategories in a category
- `@wiki/search <text>` - find pages by title or content, in any locale
- `@wiki/search/source <text>` - match source text only
- `@wiki/recent [<count>]` - recently edited pages (default 10)
- `@wiki/history <page>` - revision history
- `@wiki/md <page>` - show the page's markdown source instead of the rendered body
- `@wiki/view/draft <page>` - also render the page if it is a draft (see [wiki reading drafts])
- `@wiki/spoiler <page>=<number>` - open one of the page's spoilers (see [wiki spoilers])

A page's live listing blocks (`::: category`, `::: pagelist`, `::: recent` and `::: facts`) list the pages they find each time the page is read: up to 20 per block, then a link to the command that lists the rest. A category's page lists its subcategories and pages under its text, as `@wiki/category` does.

Listings (`@wiki/list`, `@wiki/search`, `@wiki/recent`) print every page's identifier fully qualified as `<namespace>:<slug>`; `home` in the main namespace lists as `main:home`. One column, one grammar, and the identifier printed is always one you can paste straight back into `@wiki`. Typing a target is unchanged: the short form still works, so `@wiki home` and `@wiki main:home` reach the same page.

## Searching

`@wiki/search` matches every locale a page has been translated into, not just the one it was written in, so you find a page by whatever wording you remember. Each page is listed once however many of its locales matched; when the text that matched was not the page's own source locale, that locale appears in brackets after the line, and if several locales matched, yours is the one shown. `@wiki/search/source <text>` matches source text only. `*` and `?` in `<text>` are wildcards, matched anywhere in a title or body.

Not every page is listed for everybody. Drafts are left out for anyone who may not read them (see [wiki reading drafts]). A page you may not read because its namespace, a category it is in, or the page itself requires a permission you lack (see [wiki permissions]) is left out of every listing and answers as a page that does not exist.

::: seealso
- [WIKILIST()]
- [WIKISEARCH()]
- [WIKIRECENT()]
:::

## Reading source

`@wiki/md <page>` prints the markdown a page is stored with, exactly as stored - nothing is rendered, reflowed or wrapped, and the page's own `[`, `%` and `$` reach you as text. That is the copy you edit: read it with `/md`, change it, and put it back with `@wiki/edit <page>=<markdown>`. `@wiki/view/source/md <page>` gives a translator the source locale's markdown to work from before writing `@wiki/translate`. The softcode equivalent is `wiki(<page>, markdown)`.

`/md` grants nothing: a draft still needs `/draft` and still needs `wiki.drafts`, so asking for a draft's source is still asking for a draft.

## Reading drafts

- `@wiki/view/draft <page>` - render the draft's body as well
- `@wiki/history/draft <page>` - list the draft's revisions as well

An unpublished page is a draft, and `@wiki` does not render a draft's body or its revision history to anybody by default. You are told the page is a draft rather than told it does not exist; the header still names it and marks it `(draft)`.

`/draft` is an opt-in, not a permission: only the draft's author and holders of `wiki.drafts` can read a draft, and for everybody else the answer is exactly the same with the switch as without it, so `/draft` can never be used to find out whether a draft exists. Even a `wiki.drafts` holder reads a draft's body or history only by adding `/draft`. Being able to *edit* a page is not enough: that is `wiki.edit`, and seeing other people's drafts is `wiki.drafts`.

The same rule covers an unpublished *translation*: you get the published version in whatever language the page does have, not a withheld French draft. A page that is itself unpublished stays withheld however its individual translations are flagged, so publishing one language does not publish the article.

## Drafts in listings

Unpublished pages and unpublished translations are shown only to their author and to holders of `wiki.drafts`; for everybody else `@wiki/list`, `@wiki/search` and `@wiki/recent` omit them, and `wiki()`, `wikilist()`, `wikisearch()` and `wikirecent()` never return them to anybody. `@wiki/list`'s totals count only what you are allowed to see, so the count does not give a draft away either. `/draft` has no effect on `/search`, which already includes drafts for anyone who can see them.

That keeps a draft's title, text and existence out of discovery. It is still not a secret store: asking for a page by name tells you whether one is there. Put nothing in a draft that the people who can guess its name should not know exists.

On the web portal, drafts are hidden from anonymous visitors and from the sitemap. To publish or unpublish a page, see [wiki administration].

## Translations and locales

- `@wiki/view/source <page>` - read the page in the locale it was written in, ignoring yours; useful when translating
- `@wiki/history <page>` - your locale's revision stream, numbered separately from the source's
- `@wiki/history/source <page>` - the source locale's revision stream
- `@wiki/translate <page>/<lang>=<markdown>` - write the `<lang>` translation (see [wiki editing])

@wiki reads pages in your locale, the one you set with `@locale` (see [@locale]). When a page has no translation in your locale you get the fallback version, and its locale appears in brackets next to the revision number on the header line.

Your `LOCALE` decides what you *read*. It never decides what you *write*: `@wiki/translate` takes the language in the command and refuses to run without it. Getting a read wrong shows you the wrong translation, which you can see and undo; getting a write wrong files your English under French, which you cannot.

## Modifiers

`/noeval`, `/source`, `/md` and `/draft` are modifiers rather than actions, so they combine with `/view` and `/history` instead of replacing them. They are orthogonal and stack:

- `/source` chooses the locale
- `/md` chooses raw over rendered (it has no effect on `/history` or the listings)
- `/draft` decides whether an unpublished body is shown at all (it has no effect on `/search`)

## Linking pages

- `[[Page Name]]`
- `[[Display text|Page Name]]`

Inside a page's Markdown, `[[Page Name]]` links to another wiki page. The target takes the same forms `@wiki` does, so `[[Home]]` and `[[Help:Markdown Guide]]` reach the pages you would reach by typing them. `[[Display text|Page Name]]` links with wording of your own; without it the page's title is shown. Only the display text appears - the brackets and the target never do.

On the web portal that is an ordinary link. In-game, `@wiki` renders it as a clickable command link that runs `@wiki <namespace>:<slug>` for the page named, so a Pueblo, MXP or web client follows a wiki link by clicking it. A plain telnet client cannot click, and sees the underlined text it always saw.

The link is clickable under `@wiki` and nowhere else. The same page text through `wiki()`, or any Markdown you render yourself with `rendermarkdown()` or `rendermarkdowncustom()`, gives you the underlined display text and nothing attached to it - softcode that renders a page is free to present its links however it likes, and `@wiki` is the only surface that already knows how to follow one.

`[[Page Name#heading]]` links to one heading of a page (see [wiki sections]).

`[[Category:Lore]]` is an ordinary link to a category's page; it does not file the page in that category (see [wiki categories]).

::: seealso
- [WIKI()]
- [RENDERMARKDOWN()]
- [RENDERMARKDOWNCUSTOM()]
:::

## Subpages

A `/` in a page's name makes it a subpage: `Help:House Rules/Pets` is below `Help:House Rules`. Any page can have subpages, in every namespace, and a subpage can have its own.

```
> @wiki/create Help:House Rules/Pets=Pets stay outside.
> @wiki help:house_rules/pets
```

Output: the page, with `Above: House Rules` under its text. `@wiki help:house_rules` lists `Pets` as one of its subpages.

- The names are links, and only pages you may read are listed.
- The page above does not have to exist. A subpage is listed under the nearest page above it that does.
- A subpage has its own permissions. Locking a page does not lock the pages below it. On the website, "New subpage" starts it in the same categories, and what a category requires applies to every page in it.
- Write the name with no spaces beside the `/`. The last part cannot be `edit`, `history`, `diff` or `revision/<number>`, which the website uses.

`wiki(<page>, subpages)` and `wiki(<page>, above)` return the same pages to softcode.

## Sections and heading links

- `@wiki <page>#<heading>`
- `[[Page Name#heading]]`
- `[[#heading]]`

A section is a heading and everything under it, up to the next heading of the same or a higher level, so `@wiki dragons#habitat` shows `## Habitat` with its `### Mountains` and `### Coasts`, and stops before the next `##`. Name the heading by its id, which the portal shows in the page's address when you follow its link (`where-they-live`), or by its text (`@wiki dragons#Where they live`). Two headings with the same text are `habitat` and `habitat-1`, and a heading written `## Lairs {#hoards}` has the id `hoards`, though `#Lairs` still finds it. Only a heading at the top of the page starts a section; one inside a block such as `::: center` is part of the section around it. A translation without that heading shows the source language's section, with its locale after the revision, as a page with no translation does. A heading the page does not have answers `WIKI: That page has no section <heading>.`

`[[Page Name#heading]]` links to one heading of the page, named by its id or its text as `@wiki <page>#<heading>` takes it, and `[[#heading]]` to a heading of the page it is on. On the portal the link opens the page at that heading. In-game it runs `@wiki <namespace>:<slug>#<heading>`, which shows that section alone. Without display text, the link reads `Page Name#heading`, or the heading alone for one on the same page.

::: seealso
- [WIKI()]
- [wiki links]
:::

## Embedding pages

```
::: embed <page>[#<heading>] [<options>]
[<text for readers who may not see it>]
:::
```

A page can show another page's body, or one section of it (see [wiki sections]), where the block stands. Each reader sees the embedded text only if they may open that page themselves; whoever wrote the embed makes no difference. Everyone else sees `Part of this page is hidden from you.`, or the text written inside the block in its place, which may be any Markdown, a callout too. A missing page, a missing heading and a page you may not read all look the same, so an embed never tells you a hidden page exists.

The embedded text is fetched each time the page is shown, so an edit to the embedded page shows at once. It is never part of the page's own text: searching, `@wiki/md`, the page's history and `wiki()` all see the `::: embed` line as written. `rendermarkdown()`, which `+wiki` uses, answers an embed for whoever runs it, as `wiki()` reads, and never shows a draft.

Example:
```
:::: embed dragons#habitat
::: warning
Ask a storyteller about dragons.
:::
::::
```
Output: the Habitat section; for a reader who may not see it, a warning box saying `Ask a storyteller about dragons.` The embed's fence has more colons than the box inside it, as any block holding another needs.

::: seealso
- [wiki embed options]
- [wiki sections]
:::

## Embed options

Options follow the page on the fence line; a page title holding one of these words goes in double quotes (`::: embed "Quiet Things"`).

- `quiet` - a reader who may not see it gets nothing at all, not the notice
- `heading` - show the section's heading line too
- `source` - show a dimmed `From <page> > <heading>` line above the text, linked to that page
- `level=<n>` - move the section's headings so its top one is level 1 to 6
- `until=any` - end the section at the next heading of any level
- `<name>="<value>"` - put `<value>` where the page writes `{{<name>}}`

A page written to be embedded marks its blanks with `{{name}}` or `{{name|default}}`. A value goes in as plain text, so it cannot add a link, a heading or another embed. Read on its own, the page shows each default, and a blank with none as its name.

Embeds inside embedded text are shown too, three levels deep at most; a page that embeds itself, directly or through another, shows `This embed repeats a part already shown above.` A page shows at most 16 embeds. A reader who may edit the page is told why an embed of a page they can read is broken.

Example:
```
::: embed seal who="Ana" quiet
:::
```
Output: the Seal page with Ana in each `{{who}}`, or nothing for a reader who may not see it.

::: seealso
- [wiki embeds]
:::

