## Posts

- `+bbpost <board>/<title>=<text>`: post.
- `+bbpost <board>/<title>`: start a draft instead. `+bbwrite <text>` or `+bb <text>` adds a line, `+bbedit text=<old>/<new>` and `+bbedit title=<title>` change it, `+bbproof` shows it, `+bbpost` alone posts it and `+bbtoss` drops it.
- `+bbedit <post>=<old>/<new>`: change your post. Use `^^^` in place of `/` when the text holds a slash. `+bbedit/all <post>=<text>` replaces the whole text and `+bbedit/title <post>=<title>` the title.
- `+bbremove <post>`: remove your post. The posts after it move up one. A post with comments keeps its place, marked removed, so its comments can still be read.

## Comments

- `+bbcomment <post>=<text>`: comment on a post.
- `+bbreply <post>/<#>=<text>`: answer comment `<#>`. A reply sits under the comment it answers, so each conversation stays together.
- `+bbedit <post>/<#>=<old>/<new>` and `+bbremove <post>/<#>` work on your comments too. A comment with replies keeps its place, marked removed.

A post holds at most a set number of comments, 150 unless staff change it.

Text is Markdown: blank lines make paragraphs, `*stars*` make emphasis, and `%r` starts a new line. See [[bboards/format|help:bboards.bboards/format]].
