Reviewers hold the `softcode.chargen.review` permission. Wizards and royalty have it, and the
`application-reviewer` role gives it to anyone else.

## Reading

- `+apps`: the queue, the longest waiting first, with how many fields changed since the round before.
- `+apps/waitlist`, `+apps/all` (every application not yet decided), `+apps/decided`.
- `+app <name>`: one application as last submitted. A `*` marks a field that changed since the round
  before.
- `+app/diff <name>[=<round>]`: each changed field, what it said and what it says.

Lists come in pages when they outgrow your screen, and the page is a last switch: `+apps/decided/2`.

## Talking it over

- `+app/comment <name>/<section>=<text>`: a comment on one section the applicant reads;
  `+app/comment <name>=<text>` is about the whole application.
- `+app/note <name>/<section>=<text>`: the same, for reviewers only.

## Deciding

- `+app/return <name>=<what to change>`: send it back for changes.
- `+app/approve <name>[=<message>]`: approve it. The character gets the approved role. With every place
  taken, it goes on the waitlist instead and is approved when a place opens. It also approves a
  character who has no application ([[+help approve|help:chargen.approve]]).
- `+app/unapprove <name>[=<reason>]`: take an approval back. The character can change their
  application and submit it again.
- `+app/retire <name>`: an approved character stops playing. They lose the role and their place goes
  to the first on the waitlist.

Nobody decides their own application. The applicant hears each decision and each comment, by @mail
when they are not connected.

Example:

```
+app/return Cora=Name the river in your background.
```

Output: `[APP] Done: Returned to Cora for changes.`

**See also:** [[approve|help:chargen.approve]]
