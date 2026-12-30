`+help` shows wiki pages. A topic has a page in the category [[+help files|category:plus_help]], and `+help` and the wiki show the same text.

## Reading

A page can be read by the players who can read it on the wiki. `+help` shows a translation when the page has one in your language.

## Changing a topic

Staff with `wiki.admin` change a topic by editing its page, in the portal or with `@wiki/edit`. The last line of a topic in `+help` names its page.

A package update adds its changes to the edited page. When both changed the same lines, staff choose which to keep.

To hide a topic, lock its page: `@wiki/require help:jobs.request=read role^storyteller|flag^wizard`. The lock is a key as `@lock` takes it.

## Adding a topic

- `+help/write house rules=<text>` makes the page `Help:House rules`.
- Or make a page in the Help namespace on the wiki and add the category `plus_help`. `Help:House Rules` is then read with `+help house rules`.
- A subpage is a subtopic: `Help:House Rules/Pets` is read with `+help house rules/pets`, and `+help house rules` lists it.

`+help/restrict <topic>=<lock>` shows it, and its subtopics, only to those who pass the lock, `+help/unrestrict <topic>` takes that lock off, and `+help/delete <topic>` deletes the page. The text of a page is shown as written. Softcode in it does not run.

## Settings

- `+config help/wiki=no` makes `+help` show only built-in topics. The pages stay on the wiki.
- `+config/add help/builtin=jobs` shows the built-in topics of one system, here jobs. `+config/remove help/builtin=jobs` shows its pages again.
- `+config/add help/builtin=game` keeps the topics staff write with `+help/write` in the game instead of on the wiki.

A topic without a page is shown from the game.
