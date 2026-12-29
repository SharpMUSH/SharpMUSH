- `+app/approve <name>[=<message>]`: approve a character. They do not need an application. If they
  submitted one, it is approved too.
- `+app/unapprove <name>[=<reason>]`: take the approval back.

`+approve` and `+unapprove` are aliases of these two commands.

Both need the `softcode.chargen.review` permission. Wizards, royalty and the `application-reviewer` role
have it. You cannot approve your own character.

## When it is refused

Each refusal says why:

- The character's account has reached the limit in `chargen/account-cap`.
- The character's highest role is not below the Chargen object's, as with a Wizard. Someone who ranks above the
  character gives or takes the role with `@role/assign` or `@role/unassign`.
- The Chargen object does not have the `roles.admin` permission.
- The approved role is guarded, or is not below the Chargen object's highest role. Choose another with
  `+config chargen/approved-role`.
- The character's account holds the role, so `+app/unapprove` cannot take it from the character alone. The
  message gives the command that takes it from the account.

A character on the waitlist who is refused the role when a place opens stays on the waitlist, and the reviewers
who are connected are told why.

## What happens

`+app/approve` gives the character the approved role, and records who approved them and when. When every place
is taken, the character goes on the waitlist and gets the role when a place opens.

`+app/unapprove` removes the role. The character can change their application and submit it again. Their place
goes to the first character on the waitlist.

The character is told, by @mail when they are not connected, with your message or reason. The other
reviewers who are connected are told too.

`+apps/decided` lists the latest decisions, and `+app <name>` shows every one made about a character.

A character who has the approved role from `@role/assign`, an import, or from before applications were
installed counts as approved, and is in `+apps/decided` too.

## Example

```
+app/approve Cora=Welcome to the city.
+app/unapprove Cora=We need to talk about the river.
```

Output: `[APP] Done: Approved Cora.` and `[APP] Done: Cora is not approved any more.`

**See also:** [[app review|help:chargen.app_review]]
