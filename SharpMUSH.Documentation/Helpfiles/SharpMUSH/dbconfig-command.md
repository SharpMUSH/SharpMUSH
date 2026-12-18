<!-- help-article
{
  "corpus": "help",
  "id": "dbconfig-command",
  "lookup": "@dbconfig",
  "since": "unreleased",
  "aliases": [],
  "sections": [
    {"id": "preview", "heading": "Previewing a change", "lookup": "@dbconfig preview", "aliases": ["@dbconfig/preview"]},
    {"id": "set", "heading": "Making a change", "lookup": "@dbconfig set", "aliases": ["@dbconfig/set"]},
    {"id": "removing", "heading": "Taking a separator away", "lookup": "@dbconfig removing"},
    {"id": "status", "heading": "Following a change", "lookup": "@dbconfig status", "aliases": ["@dbconfig/status"]},
    {"id": "examples", "heading": "Examples", "lookup": "@dbconfig examples"},
    {"id": "kept-example", "heading": "Moving a kept attribute", "lookup": "@dbconfig kept example"}
  ]
}
-->
# @dbconfig

`@dbconfig`<br>
`@dbconfig/preview <setting>=<value>`<br>
`@dbconfig/set <setting>=<value>`<br>
`@dbconfig/status`

Database settings change what is stored in the world, not only how the game behaves, so changing one rewrites stored data. They are kept apart from [@config]: `@config` lists them, but only `@dbconfig/set` changes them. The web portal has the same controls on its Database settings page.

Using @dbconfig needs the `config.admin` permission. `@dbconfig` alone lists each database setting and its value.

There is one database setting:

- `attribute_tree_separators`: extra characters that separate attribute tree levels, as \` does. See [attribute trees separators].

`@dbconfig` outputs nothing; it tells you what it did.

- [@dbconfig preview]: what a change would rename, before making it
- [@dbconfig set]: making the change, and what happens to stored data
- [@dbconfig removing]: taking a separator away, and the code that still uses it
- [@dbconfig status]: how far a change has got, and what it left alone
- [@dbconfig examples]: turning on `.` for a game that already has data
- [@dbconfig kept example]: moving an attribute the change left alone

## Previewing a change

`@dbconfig/preview <setting>=<value>`

Shows what `@dbconfig/set` with the same value would do, and changes nothing. For `attribute_tree_separators` it counts the attributes that would be renamed and the objects they are on, and lists the attributes that would keep their names, with the reason:

- the new name is already taken: `STAT.DEX` stays when `` STAT`DEX `` exists
- another attribute on the object takes the new name first: with `.-`, `A.B` and `A-B` both become `` A`B ``, so one stays
- the new name would have an empty level, as `STAT.` or `A..B` would
- its branch keeps its name, so its leaves keep theirs
- a task is waiting on it with [@wait], so [@notify] still finds it

Packages may use one of the characters in their own attribute names. Renaming can break code on the renamed objects, installed packages included, that puts the character in attribute names or splits names on it, so the preview and `@dbconfig/set` both warn whenever something is renamed. Preview first, and look at the count: a character that renames many attributes is one the game's code already uses another way.

## Making a change

`@dbconfig/set <setting>=<value>`

Sets `<setting>` to `<value>`, and renames stored data to match. A value that the setting does not take is refused, and nothing changes.

For `attribute_tree_separators`, the value is every extra character you want, together, such as `.` or `.-`. A blank value turns it off. The characters allowed are `.` `-` `_` `~` and `'`. Other punctuation already means something to the parser, locks or wildcards, such as `;` between commands, `,` between arguments, `=` before a value and `*` in a pattern. Letters, digits and spaces are never separators.

The new value takes effect at once: from then on, a typed attribute name reads each extra character as \`. Attributes already stored with that character in their name are then renamed in the background, keeping their value, owner and flags, and [@attribute] entries are written again under their new names, locks included, so their rules follow the attributes they name. The old entry stays for any attribute that keeps its name; delete it with `@attribute/delete` once none does. The game stays open while it runs, and until an object's turn comes, its old names still answer. If the server restarts during a change, it carries on where it stopped.

A package is installed and updated the way a typed name is read: while `.` is a separator, a package's `FN.ROLL` is `` FN`ROLL ``.

Only one change runs at a time; `@dbconfig/set` is refused while one is running.

## Taking a separator away

Taking a character out of the value renames nothing: the names were stored with \` all along. Code that still types a name with that character, such as `u(FN.ROLL)` for `` FN`ROLL ``, stops finding it.

`@dbconfig/preview` lists the attributes whose code names a stored tree that way, and `@dbconfig/set` warns with their count. Putting the character back makes that code work again.

## Following a change

`@dbconfig/status`

Shows the last change: the setting, the value it was set to, who started it and when, how many objects it has looked at, how many attributes it renamed, and the attributes it left with their names, with the reason. A change that is still running says how far it has got.

An attribute that kept its name is still reached by its whole name as stored. Move it with [@mvattr] to a name of your choosing.

## Examples

A game turns on `.` after a builder stored `STAT.STR` and `STAT.DEX`, and `` STAT`DEX `` already existed:

```sharp
> @dbconfig/preview attribute_tree_separators=.
+==================< If attribute_tree_separators were '.' >=================+
| Now:                 ` only                                                |
| Renames names with:  .                                                     |
| Attributes renamed:  1                                                     |
| On objects:          1                                                     |
| Keeping their names: 1                                                     |
+============================================================================+
| Object  Attribute  Kept because                                            |
| -------------------------------------------------------------------------- |
| #26     STAT.DEX   STAT`DEX already exists                                 |
+============================================================================+
> @dbconfig/set attribute_tree_separators=.
attribute_tree_separators is now '.'. Attributes named with . are being renamed; @dbconfig/status shows how far it has got.
```

## Moving a kept attribute

Once the change above is done, `STAT.STR` is `` STAT`STR ``, and `STAT.DEX` kept its name. Move it to a name of your choosing:

```sharp
> think lattr(Sheet/**)
STAT STAT.DEX STAT`DEX STAT`STR
> @mvattr Sheet/STAT.DEX=Sheet/STAT`OLDDEX
Attribute moved to 1 destination.
> think lattr(Sheet/**)
STAT STAT`DEX STAT`OLDDEX STAT`STR
```

Output: the kept STAT.DEX, now a leaf of the STAT tree.
