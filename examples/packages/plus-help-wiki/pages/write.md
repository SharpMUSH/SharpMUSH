Staff with `wiki.admin` write the game's own topics. Each one is a page in the wiki category "+help files".

- `+help/write <topic>=<text>` makes the topic's page, or replaces its text
- `+help/add <topic>=<text>` does the same as `/write`
- `+help/delete <topic>` deletes the page
- `+help/restrict <topic>=<lock>` shows the topic, and its subtopics, only to those who pass the lock
- `+help/unrestrict <topic>` takes its own lock off. The lock of a topic above it still applies

A topic name is words of letters, digits, `.` and `-`, with spaces between them: `+help/write house rules=<text>` is read with `+help house rules`. A `/` makes a subtopic: `+help/write house rules/pets=<text>` is listed under `house rules`, and its page is a subpage, `help:house_rules/pets`. A space and `_` are the same here.

`<text>` is Markdown. It is shown as written: softcode in it does not run for the reader.

To link to another topic, write the command that shows it: `` `+help house rules` ``. When that topic has a wiki page, yours is saved with a link that works on the website and in `+help`. A topic with no page is a link in `+help` only. When you edit the page on the wiki, write that link as `[[house rules|help:house_rules]]`. Here a bracket needs a `%` in front of it, because the game runs code in brackets as you type it: `%[house rules%]` also links to the topic.

A page keeps its name. To rename a topic, write it again under the new name and delete the old one.

**See also:** [[wiki|help:plus-help.wiki]] · [[sources|help:plus-help.sources]] · [[locks|help:plus-help.locks]]
