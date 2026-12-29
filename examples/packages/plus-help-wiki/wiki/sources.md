The front page lists source names as links to their topics. `+help/sources` describes what each
covers and shows the registry objects and topic counts, including empty or missing sources.

**Every source is an object with a `HELP` tree**, including this package's own topics and
the game's. A package registers its object with the librarian in its manifest. The package
manager writes that registration on install and clears it on uninstall, so a package's
topics appear and disappear with the package itself.

**The game keeps the rest.** House rules, policy, how to apply — anything belonging to no
package — live on the Game Help object and are written with `+help write`.

For a system no package installed, staff can register it by hand:

- `+help/source <name>=<object>` — read `<object>`'s HELP tree as source `<name>`
- `+help/unsource <name>` — stop reading it

**See also:** [[help|help:plus-help.help]]
