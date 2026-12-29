Before a character plays, staff read their application. You fill it in, send it, and talk it over with
staff until they approve it.

## How an application moves

- **Draft**: yours to change. Staff cannot see it until you first submit it.
- **Submitted**: staff have it. You can still comment, and `+app/withdraw` takes it back.
- **Needs changes**: staff sent it back with comments. Change what they asked and submit again.
- **Approved**: done. When the game limits how many characters play at once and every place is
  taken, an approved application waits on a **waitlist** and gets the next place that opens.

Every time you submit is a **round**. Staff see what you changed since the round before.

## Commands

- `+app`: your application, with your place in the queue and the typical wait.
- `+app/set <field>=<text>`: fill in a field. An empty text clears it.
- `+app/write <field>`: write a long field over many lines. Send `.done` on a line by itself to save.
- `+app/set <field>/<chapter>=<text>` and `+app/write <field>/<chapter>`: one chapter of a field
  that comes in chapters ([[+help app chapters|help:chargen.app_chapters]]).
- `+app/submit`: send it to staff.
- `+app/withdraw`: take a submitted application back to change it.
- `+app/comment <section>=<text>`: answer staff about one section; `+app/comment =<text>` about the
  whole application.
- `+app/diff [<round>]`: what you changed since that round, by default the last one you submitted.
- `+apps/queue`: how many applications are waiting and the typical wait.

A `*` in `+app` marks a field you changed since you last submitted.

Example:

```
+app/set archetype=rogue
```

Output: `[APP] Done: Archetype saved.`

The web portal has the same application at /apps/chargen.

**Subtopics:** [[chapters|help:chargen.app_chapters]]
