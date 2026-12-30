Staff with `softcode.lore.admin` run the circles. +help lore/admins covers who holds it. Every change is in the ledger.

- `+lore/circle <key>=<name>[/<who knows it>]` defines a circle, or renames one. Its role is `lore-<key>`, made in the Lore role category, and its pages go in the wiki category named like the circle.
- `+lore/set <circle>/<setting>=<value>`: `share-by` (staff, holders or nobody; empty for the game's), `shareable` (no: only staff share it), `whole` (yes: holders may give the whole circle), `oath` (its text; empty for none) and `picture` (an `https://` address, or a path on this site that starts with `/`, that its pages open with in a client that draws pictures; empty for none).
- `+lore/seal [<circle>]` makes the circle's pages, or every circle's, private to its role. Run it after filing new pages; a page filed since the last seal is public until then.
- `+lore/grant <name>=<circle>` and `+lore/revoke <name>=<circle>` give or take a circle; a grant waits on the circle's oath. `+lore/share` and `+lore/unshare` work for single pages.
- `+lore/publish <page or circle>` makes it public knowledge; `+lore/unpublish` makes it a secret again.
- `+lore/release <name>=<page or circle>` frees a character from an oath. `+lore/oaths <name>` shows theirs.
- `+lore/who <page>` lists who may read a page and draws who shared it with whom; `+lore/circles <name>` lists another character's circles, `+lore/circles <circle>` shows a circle's settings, and `+lore/circles <circle>=<name>` shows it as that character does.
- `+lore/log [<name>|<page>|<circle>]` shows the ledger, newest first, a screenful at a time: `+lore/log/2` is the next page.
- `+lore/uncircle <circle>` forgets a circle; its role and pages stay.

A page's `lore:shareable` wiki fact set to false keeps it for staff to share. A sealed page's lead is the Package Manager, so staff with `wiki.admin` still manage its members with `@wiki/member`. Publishing needs `@wiki/public`.
