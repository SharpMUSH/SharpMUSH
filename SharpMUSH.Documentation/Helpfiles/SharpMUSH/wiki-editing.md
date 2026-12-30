<!-- help-article
{
  "corpus": "help",
  "id": "wiki-editing",
  "lookup": "wiki editing",
  "aliases": ["WIKI-EDITING", "@WIKI/CREATE", "@WIKI/EDIT", "@WIKI/APPEND", "@WIKI/INSERT", "@WIKI/QUIET"],
  "sections": [
    {"id": "creating", "heading": "Creating and editing", "lookup": "wiki creating"},
    {"id": "linebreaks", "heading": "Line breaks", "lookup": "wiki line breaks"},
    {"id": "boxes", "heading": "Boxes", "lookup": "wiki editing boxes"},
    {"id": "spoilers", "heading": "Spoilers", "lookup": "wiki spoilers", "aliases": ["@WIKI/SPOILER"]},
    {"id": "rollback", "heading": "Rolling back", "lookup": "wiki rollback", "aliases": ["@WIKI/ROLLBACK"]},
    {"id": "translating", "heading": "Translating pages", "lookup": "wiki translating", "aliases": ["@WIKI/TRANSLATE"]},
    {"id": "example", "heading": "Example", "lookup": "wiki example"}
  ],
  "redirects": {"wiki authoring commands": "wiki editing"}
}
-->
# Wiki Editing

- `@wiki/create <title>=<markdown>`
- `@wiki/edit <page>=<markdown>`
- `@wiki/append <page>=<markdown>`
- `@wiki/insert <page>=<heading>/<markdown>`
- `@wiki/rollback <page>=<revision #>`

Creating a page needs `wiki.create`, and editing one `wiki.edit`, along with whatever the page's namespace, categories and the page itself require (see [wiki permissions]); translations count as edits. A character's own biography is no exception: writing it needs `wiki.create`, and editing it or changing its gallery on the portal needs `wiki.edit`, as for any other page. A biography also belongs to its character: only a character on the account that owns it, or someone who controls it (staff), creates, edits or deletes it. A `wiki.admin` holder may change any biography. A new game gives both permissions to the `approved` role and, through `wiki.admin`, to staff (see [roles]). Each page records its author and last editor by dbref.

- [wiki creating]: creating, replacing and appending to pages
- [wiki line breaks]: keeping a line on its own
- [wiki editing boxes]: note, tip, warning and secret boxes
- [wiki spoilers]: text that stays closed until the reader opens it
- [wiki rollback]: restoring an earlier revision
- [wiki translating]: writing a page's translation
- [wiki example]: a short session

## Creating and editing

@wiki/create makes a new wiki page. The title may carry a namespace prefix (`@wiki/create Help:House Rules=# House Rules`); the page's URL slug is derived from the title (lower-case, spaces become underscores). A `/` in the title makes the page a subpage: `@wiki/create Help:House Rules/Pets=...` (see [wiki subpages]).

@wiki/edit replaces a page's entire Markdown body. @wiki/append adds the given Markdown as a new paragraph at the end, handy for building up a page from a telnet client one block at a time. Every edit records a revision; see [wiki administration].

@wiki/insert puts the Markdown first under the page's `#` heading of that name, of any level and in any case (an underlined heading does not count, nor one inside a code block), and adds the heading as `## <heading>` at the end when the page has none. A log of developments or sessions grows newest first this way. The revision's summary is `Added to <heading>`.

`@wiki/create/private <title>=<markdown>` creates a private page with you as its lead; see [wiki private pages].

Add `/quiet` to `/create`, `/edit`, `/append`, `/delete`, `/category`, `/insert`, `/member` or `/require` to leave out the line saying it was done. A refusal is still shown. Softcode that runs `@wiki` for a player uses it to say what happened in its own words.

To change a page's existing text, read its source with `@wiki/md` first (see [wiki reading source]).

## Line breaks

Pages are Markdown, which joins lines that follow each other into one paragraph. To keep a line on its own, end it with a backslash (`\`) or two spaces. A blank line starts a new paragraph. Raw HTML such as `<br>` is not allowed.

```
Sense where a situation is about to go wrong.\
Find the one weak point in a plan.
```

Output: the two sentences on two lines of one paragraph.

## Boxes

A box sets a few lines apart in a colour of its kind:

```
:::warning[Bridge out]
The bridge is out past the ford. Travel by boat.
:::
```

Output (in-game, coloured):
```
| ! Bridge out
| The bridge is out past the ford. Travel by boat.
```

The kinds are `note` (or `info`), `tip`, `important`, `warning` (or `caution`), `danger` and `secret`. The title in square brackets is optional; without one, the kind is the title. A title is one line and may use `**bold**`, `` `code` `` and `[[links]]`. A `secret` box is styled for lore secrets; everyone who can read the page reads it.

To put a box inside another, give the outer one more colons. Each block closes with as many colons as it opened with: `::::secret[Who]` holds a `:::danger` box and ends with `::::`.

## Spoilers

- `@wiki/spoiler <page>=<number>`

A spoiler stays closed until the reader opens it:

```
:::spoiler[Act 3 ending]
The lighthouse keeper was the ghost all along.
:::
```

Output (in-game): `> Spoiler 1: Act 3 ending`

On the web, and in Play, a reader clicks it open. In other clients the line is a link that opens it where the client shows links. `@wiki/spoiler <page>=<number>` shows that spoiler opened, counting the page's spoilers from 1 in the order they appear; a spoiler inside it stays closed, with its own link. `@wiki/spoiler` reads the page under the same rules as `@wiki`. With the wiki-reader package, `+wiki <page>=<number>` opens one too, and a spoiler's line in `+wiki` is a link to it. A spoiler's text is left out of search results and of the summary a shared link shows. Its title is not.

## Rolling back

@wiki/rollback restores the page body from an earlier revision (find the number with `@wiki/history`; see [wiki administration]). The restore is a normal edit: it creates a NEW revision rather than rewriting history, so a rollback can itself be rolled back. The web portal offers the same action via the Restore button in each page's history dialog.

## Translating pages

- `@wiki/translate <page>/<lang>=<markdown>`

@wiki/translate writes one locale's translation of a page: the same rows the web portal's language selector edits. The language is part of the target, after the last slash: `@wiki/translate combat_primer/fr=...`, or `@wiki/translate house_rules/pets/fr=...` for a subpage. It is required, and it is never taken from your `LOCALE`; without it (or with a language tag SharpMUSH does not recognise) the command refuses and writes nothing. `@wiki/edit` writes the page itself, so translating a page into the language it was written in is refused too.

A translation keeps its own title, revision numbers and draft flag; the page's categories and requirements are inherited and cannot differ. @wiki/translate supplies only the body, so an existing translation keeps the title and the draft/published state it already had, and a brand-new one starts published, under the source page's title. Retitle it on the web portal.

If somebody else saves the same translation between your reading it and your sending the command, you are told so and *nothing is written*; re-read the page and re-apply your text. The command never retries by itself, because a retry would put your older text on top of theirs.

::: seealso
- [wiki]
- [wiki administration]
- [wiki locale selection]
- [Markdown]
- [wiki categories]
:::

## Example

```sharp
> @wiki/create Combat Primer=# Combat Primer
WIKI: Created page 'Combat Primer' (combat_primer).
> @wiki/append combat_primer=Roll initiative with `+init`.
WIKI: Appended to 'Combat Primer' (now rev 2).
> @wiki/translate combat_primer/fr=# Manuel de Combat
WIKI: Wrote the fr translation of 'Combat Primer' (now rev 1).
> @wiki/translate combat_primer=# Manuel de Combat
WIKI: a translation needs an explicit language: @wiki/translate <page>/<lang>=<text>
```

::: seealso
- [wiki editing]
:::
