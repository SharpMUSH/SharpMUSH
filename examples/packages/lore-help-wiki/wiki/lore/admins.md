Two permissions decide who runs lore. Who holds them is set with `@role`, the game's one place for who may do what; `+config lore` decides how characters share, not who is staff.

- `softcode.lore.admin`: **lore admins**. They define and change circles, seal, grant and revoke, publish, release oaths and read the ledger, and they share anything, closed circles and closed pages included.
- `softcode.lore.share`: **storytellers**. They share any circle's lore with anyone, wherever they are, whatever `share-by` says, but not a closed circle or a closed page, and they manage nothing.

**The difference.** A storyteller hands out knowledge in play; a lore admin runs the system.

- Both share a circle's lore with anyone, from anywhere, whatever `share-by`, `reshare` and `presence` say, and both name pages they cannot read themselves.
- Only a lore admin shares a **closed** circle (`shareable no`) or a closed page (`lore:shareable` false), or shares lore they are under an oath over.
- Only a lore admin defines, changes or forgets circles, seals pages, grants or revokes a whole circle with `+lore/grant` and `+lore/revoke`, publishes, releases oaths, takes back someone else's share, or reads the ledger and other characters' circles and oaths.
- A storyteller's share still goes through a circle's oath, like anyone's.

On install only the **Wizard** role holds `softcode.lore.admin`; Royalty and every other role hold neither. To change that:

- `@role/allow <role>=softcode.lore.admin` makes a role lore admins, and `@role/allow <role>=softcode.lore.share` makes it storytellers.
- `@role/clear <role>=<permission>` takes it back; `@role/deny <role>=<permission>` keeps a role from it.
- `@role/info <role>` shows what a role allows, and `+lore/log` names the authority each change used: admin, teller, holder or told.

A change you make stays when the package is upgraded: the installer never puts back a grant the game cleared or denied.
