The form is the game's: sections, and fields in them. Changing it takes the `config.admin` permission.
Each answer is an attribute on the character, which only `+app` changes, and each submission is kept
on the character too, in its CHARGEN tree. What was said stays on the character when a field
moves or goes, and a new `attribute` does not move answers already given.

- `+apps/fields`: every section and field, with the attribute each answer is kept in.
- `+apps/field <key>`: one field in full: each option, the attributes every character keeps it in,
  and for staff the attributes on the Chargen Store that define it.
- `+apps/section <key>=<title>`: add a section at the end, or retitle one.
- `+apps/section/order <key>=<number>`: lower comes first.
- `+apps/section/remove <key>`: an empty section only.
- `+apps/field <key>=<section>/<label>`: add a text field at the end of a section, or move and relabel one.
- `+apps/field/<option> <key>=<value>`: change one of its options ([[+help app fields|help:chargen.app_fields]]).
- `+apps/field/remove <key>`.

A key is one word of letters, digits, `-` and `_`.

Example:

```
+apps/field background
```

Output: a box titled `Field: Background` with its key, section, order, type, whether it is required,
its most characters and its help, then `On each character` with the answer's attribute, `BG*`, in chapters,
and each round's, `` CHARGEN`ROUND`<n>`BACKGROUND`<chapter> ``, then a table of its attributes on the
Chargen Store.

**See also:** [[app fields|help:chargen.app_fields]] · [[app chapters|help:chargen.app_chapters]] · [[app settings|help:chargen.app_settings]]
