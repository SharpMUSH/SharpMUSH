![Character applications logo](logo.webp)

# Character applications

`+app` keeps a character's application as a draft until it is submitted. Staff comment on each section and
return it or approve it, every submission is kept so a reviewer sees what changed, and applicants see their
place in the queue and the typical wait. An optional cap on active characters keeps a waitlist. Another optional
cap limits how many approved characters one account has.

![An application in the web portal, from `chargen-app`](shots/app-chargen.webp)

*An application in the web portal, from `chargen-app`.*

## Commands

- `+app` shows your application, your place in the queue and the typical wait.
- `+app/set <field>=<text>` and `+app/write <field>` fill in a field.
- `+app/submit` sends it to staff, and `+app/withdraw` takes it back.
- `+app/comment <section>=<text>` answers staff; `+app/diff` shows what you changed since a round.
- `+app/approve <name>[=<message>]` approves a character, with or without an application, and `+app/unapprove
  <name>[=<reason>]` takes the approval back. `+approve` and `+unapprove` are aliases of them. Both record who
  did it and when, and tell the character and the other reviewers. Wizards, royalty and the
  `application-reviewer` role can use them. A character who already has the approved role counts as approved,
  wherever the role came from.

The `chargen-app` package is the same application in the web portal, at `/apps/chargen`.

## Add-ons

- `chargen-app`
- `chargen-config`
- `chargen-help`
- `chargen-jobs`
- `chargen-jobs-help`
