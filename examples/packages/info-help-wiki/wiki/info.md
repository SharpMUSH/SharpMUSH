`+info` keeps files about a character that anyone can read: a background, a list of contacts, the things they own. `+pinfo` keeps private ones, which only the character and staff read. Both take the same switches; this topic says `+info`, and `+pinfo` works the same way.

- `+info` lists your files.
- `+info <file>` reads one. The start of a name is enough when only one file starts with it.
- `+info <player>` lists someone else's, and `+info <player>/<file>` reads one.
- `+info <file>|<file>` reads several at once.
- `+info/all` reads all of yours, and `+info/all <player>` all of someone else's.

A name alone is tried as a player first, so `+info Wren` lists Wren's files even if you have a file called Wren. `+info me/Wren` reads your own.

## Writing a file

- `+info <file>=<text>` saves a file, or replaces the text of one you have: `+info Background=Raised on the docks.`
- `+info/write <file>` writes a long one a line at a time. See [[+help info write|help:info.info_write]].
- `+info/get <file>` shows the command that saves the file again, to copy, change and paste back. Brackets, percent signs and the like in it have a backslash before them, so pasting it back stores the text as it is.
- `+info/rename <file>=<new name>` renames one.
- `+info/delete <file>` deletes one, and `+info/delete <file>|<file>` several.

What you type is evaluated once, as you, as `say` is, so a bracket runs a function. Put a backslash before a bracket to keep it. Nothing is evaluated again. A name is up to 30 characters and cannot hold a slash, a bar, an equals sign, a comma or a backtick. A text is up to 8000 characters. The game can change both; `+config info` shows them.

Text is shown as Markdown: `*emphasis*`, a dash at the start of a line for a list, and an empty line between paragraphs. A backslashed `\[OOC: ...\]` shows as `[OOC: ...]`.

## Summaries and order

- `+info/summary <file>=<text>` says in a line or two what a file is about. The list shows it, and so does the file, above its text. `+info/summary <file>=` takes it away. `/get` gives back the summary as well as the text.
- `+info/order <file>=<number>` gives a file a place in the list. Files with a place come first, in that order, and the rest follow by name. `+info/order <file>=` takes the place away.
- `+info/reorder <file>|<file>|<file>` puts those files first, in the order you name them, and takes every other file's place away.

`+info 2` reads the file whose place is 2, unless a file's name starts with 2.

## Long lists

A list longer than your screen comes in pages, the page asked for as the last switch: `+info/2` is the second page of your files, `+info/2 Wren` the second of Wren's. The last line of a page names the command for the next.

Output: a table of files with the summary of each, when it was last saved and whether staff locked it, or a file as a box with its name, its summary, its text, and who saved it when.

**Subtopics:** [[write|help:info.info_write]]

**See also:** [[pinfo|help:info.pinfo]] · [[journal|help:info.journal]] · [[info write|help:info.info_write]]
