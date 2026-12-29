<!-- help-article
{
  "corpus": "help",
  "id": "wiki-administration",
  "lookup": "wiki administration",
  "aliases": ["WIKI-ADMIN", "@WIKI/DELETE", "@WIKI/PROTECT", "@WIKI/UNPROTECT", "@WIKI/PUBLISH", "@WIKI/UNPUBLISH"],
  "sections": [
    {"id": "revision-history", "heading": "Revision history", "lookup": "wiki revision history", "aliases": ["@WIKI/HISTORY"]},
    {"id": "permissions", "heading": "Wiki permissions", "lookup": "wiki permissions", "aliases": ["WIKI-PERMISSIONS"]},
    {"id": "combining", "heading": "How requirements combine", "lookup": "wiki requirements combined"},
    {"id": "requirements", "heading": "Wiki requirements", "lookup": "wiki requirements", "aliases": ["@WIKI/REQUIRE", "@WIKI/ACCESS"]},
    {"id": "locks", "heading": "Wiki locks", "lookup": "wiki locks"},
    {"id": "private-pages", "heading": "Private pages", "lookup": "wiki private pages", "aliases": ["@WIKI/MEMBER", "@WIKI/PRIVATE", "@WIKI/PUBLIC", "WIKI-MEMBERS"]},
    {"id": "listed-pages", "heading": "Listed private pages", "lookup": "wiki listed pages", "since": "1.2.0", "aliases": ["@WIKI/LISTED"]}
  ],
  "redirects": {"wiki administration commands": "wiki administration"}
}
-->
# Wiki Administration

- `@wiki/delete <page>`
- `@wiki/protect <page>` and `@wiki/unprotect <page>`
- `@wiki/publish <page>` and `@wiki/unpublish <page>`
- `@wiki/history <page>`

Deleting needs `wiki.delete` and whatever the page requires to edit and delete it; protecting and publishing need `wiki.admin`. Deletion removes the page and its entire revision history. Protecting a page is a page requirement of `wiki.admin` to edit and delete it, in-game and on the web portal alike; it shows in `@wiki/access` and is cleared by `@wiki/unprotect`. Unpublished pages are drafts: hidden from anonymous web visitors and from the sitemap, and in-game their body and revision history are shown only to their author or a `wiki.drafts` holder who asks for them with `/draft`. See [wiki reading drafts].

- [wiki revision history]: revisions, numbered per locale
- [wiki permissions]: what each wiki permission allows
- [wiki requirements combined]: how requirements add up
- [wiki requirements]: setting and checking requirements
- [wiki locks]: showing pages only to players who pass a lock
- [wiki private pages]: pages only their members read
- [wiki listed pages]: private pages whose title everyone sees

## Revision history

@wiki/history lists every revision with its editor, date, and edit summary, for the revision stream of your own locale. Each locale is numbered independently starting from 1, so "rev 3" of a French translation is unrelated to "rev 3" of the source; `@wiki/history/source` shows the source locale's stream. An edit summary is prose about unpublished content, so a draft's revisions are withheld exactly as its body is: `@wiki/history/draft` shows them, to a `wiki.drafts` holder or the author.

::: seealso
- [wiki]
- [wiki editing]
- [wiki permissions]
:::

## Wiki permissions

Every wiki action has a permission everybody needs for it: `wiki.read`, `wiki.create`, `wiki.edit` and `wiki.delete`. On top of that, a namespace, a category or a single page can require more, as MediaWiki's namespace and page protections do. A target is `namespace <name>`, `category <name>`, or a page title as `@wiki` takes it.

The wiki's own permissions:

| Permission | Lets you |
|---|---|
| `wiki.read` | read pages |
| `wiki.create` | create pages |
| `wiki.edit` | edit and translate pages |
| `wiki.delete` | delete pages |
| `wiki.drafts` | read other people's drafts (see [wiki reading drafts]) |
| `wiki.admin` | protect, publish and set requirements; skips namespace, category and page requirements |

## How requirements combine

A page requires everything its namespace, each of its categories and the page itself require, for the action and for reading it; deleting also requires what editing does. Requirements only add: no level lifts what another requires. A player needs every permission listed and has to pass every lock, and a permission comes from their roles, like any other (see [roles]). `wiki.admin` skips namespace, category and page requirements, though not the four global permissions.

Filing a page in a category is an edit under its current categories and under the new ones, so a category that requires `lore.edit` to edit can only gain pages from someone holding it. Creating a page needs what its namespace requires to create it and what the categories it starts in require.

New games start with the system namespace requiring `wiki.admin` to create, edit and delete its pages.

A page can also be private, with members instead of a permission. It is read only by its members, and written only by its contributors and leads, on top of everything above. See [wiki private pages].

## Wiki requirements

- `@wiki/require <target>=<action> [<permission> ...][, <action> ...]`
- `@wiki/access <target>`
- `@wiki/access <page>=<player>`

`@wiki/require` replaces what the actions it names require and leaves the rest alone; an action with nothing after it requires nothing again. The permissions must be built-in or defined with `@permission/define` (see [@permission define]). An action can require a lock too: see [wiki locks]. It needs `wiki.admin`.

`@wiki/access <target>` lists what a target requires; for a page, also what it inherits. `@wiki/access <page>=<player>` says, action by action, whether that player may act on the page and which requirement stops them. Asking about anyone but yourself needs `wiki.admin`. A page you may not read answers as one that does not exist.

```sharp
> @wiki/require category lore=edit lore.edit, read
WIKI: Category lore now requires:
    edit    lore.edit
> @wiki/access combat_primer=*Alice
WIKI: What Alice may do with 'Combat Primer':
  read    allowed
  edit    category lore requires lore.edit
  delete  needs wiki.delete
```

From softcode, `wikiaccess(<page>, <action>[, <player>])` returns 1 or 0.

::: seealso
- [wiki administration]
- [WIKIACCESS()]
- [roles]
- [@permission]
:::

## Wiki locks

- `@wiki/require <target>=<action> <lock>[, <action> ...]`

Only players who pass the lock may take the action. The lock is written as `@lock` takes it. Locking `read` hides a page: a player who fails the lock doesn't see it in any list or search, and commands answer as if it did not exist. Locking `read` on a category or a namespace hides every page in it.

A visitor to the web wiki who isn't signed in fails every lock. Someone with `wiki.admin` skips them.

An evaluation lock reads its attribute from the master room. To use a lock that is set on an object, write `@<object>/<lock>`.

```sharp
> @wiki/require staff_notes=read role^storyteller|flag^wizard
WIKI: Page 'Staff Notes' now requires:
    read    role^storyteller|flag^wizard
```

`wiki(<page>, lock)` returns what a page requires of its readers, as one lock key.

::: seealso
- [wiki requirements]
- [@lock]
- [WIKI()]
:::

## Private pages

- `@wiki/create/private <title>=<markdown>`
- `@wiki/member <page>[=<player or role:slug>[/<level>]]`
- `@wiki/public <page>`

A private page is read only by its members and `wiki.admin` holders; to anyone else it does not exist. A member is a character, or everyone holding a role (`role:<slug>`). A `reader` reads, a `contributor` also edits, and a `lead` also lets people in and out. Membership never lifts other requirements: a contributor still needs `wiki.edit`.

`/create/private` makes you the page's lead. `@wiki/member <page>` lists the members; `=<who>/<level>` lets someone in or changes their level, and `=<who>` takes them out. Only a lead does these, and the page always keeps one character as its lead. Only `wiki.admin` makes a public page private. Someone who may not see a private page is told only that its title is taken.

`@wiki/public <page>` makes a private page public again: every member is taken out at once, and what the page requires to read or edit it stays. A lead of the page or a `wiki.admin` holder does it. A private page can also show its title to everyone; see [wiki listed pages].

```sharp
> @wiki/member Harbour Fire=Ines/contributor
WIKI: Ines is now a contributor of 'Harbour Fire'.
```

Output: one line. The `casefiles` package builds its case files on private pages.

::: seealso
- [WIKIMEMBERS()]
- [WIKIMEMBER()]
:::

## Listed private pages

- `@wiki/listed <page>=on`
- `@wiki/listed <page>=off`

A listed private page shows its title to everyone who can read the wiki, so players know it exists. Only its members and `wiki.admin` holders read it. A private page is unlisted until a lead of the page or a `wiki.admin` holder lists it, and `@wiki/public` unlists it. Listing lifts only the members rule: a reader who lacks what the page's namespace or categories require still sees nothing of it.

Anyone else, signed in or not, sees only the title:

- in `@wiki/list`, `@wiki/category`, title search, and on the web, marked `(locked)` in game and with a lock on the web;
- in `wikilist()`, `wikicategory()` and `wikisearch()`, which find it by title only, never by its text;
- as a locked link, not a red one, where another page links to it.

They never get its text, facts, history or revisions, and `wikiaccess(<page>, read)` stays 0. Opening it says it is restricted to its members. `@wiki/member <page>` and `@wiki/access <page>` say whether it is listed. Recent changes, the sitemap and link previews leave it out.

```sharp
> @wiki/listed Lost Throne=on
WIKI: 'Lost Throne' is listed: anyone who can read the wiki sees its title, and only its members read it.
```

Output: one line.

::: seealso
- [wiki private pages]
- [WIKIACCESS()]
:::
