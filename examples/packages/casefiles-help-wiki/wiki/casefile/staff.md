A case file is a wiki page. `+casefile` runs the wiki's own commands as the player typing it, so everything the wiki checks still holds, and the page's history shows who did what.

- `@wiki/create/private <title>=<text>` makes a private page, with you as its lead.
- `@wiki/member <page>` lists its members. `@wiki/member <page>=<player or role:slug>/<level>` sets one, and `@wiki/member <page>=<player>` takes them out.
- `@wiki/insert <page>=<heading>/<text>` puts text first under a heading.
- `wikimembers(<page>)` and `wikimember(<page>[, <player>])` read the members in softcode.

Holders of `wiki.admin` see and lead every case file, and only they make a public page private: `@wiki/member <page>=<player>/lead` on a page without members.

Example:

```
> @wiki/member Harbour Fire
```

Output: a table of the members and their levels.
