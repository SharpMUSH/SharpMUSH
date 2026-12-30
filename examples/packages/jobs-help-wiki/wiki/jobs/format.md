Every message, the one a job is filed with and every reply and note, shows as **markdown**:
`**bold**`, `*italic*`, lists, links and code. `%r` starts a new line, as everywhere else.

What you type after a job command is evaluated once, as you, as `say` is, so a bracket runs a function. Put a backslash before a bracket or a percent sign to keep it. Nothing in a job is evaluated again.

## Softcode view

Some text has to stay as written: code, `examine` output, anything full of brackets and
backticks. Add `/softcode` to the command that writes it and it shows as written, with no Markdown rendered:

- `+request/softcode <title>=<text>`, `+bug/softcode ...`
- `+job/reply/softcode <#>=<text>`, `+job/note/softcode ...`, `+job/approve/softcode ...`

`/markdown` is what no switch means.

## Changing one later

`+job/format <#>/<entry>=softcode` or `=markdown` changes how one message shows; its text is
untouched. Its author or staff who work the bucket can do it. `+job <#>` numbers the messages.
