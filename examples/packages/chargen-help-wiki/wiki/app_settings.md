`+config chargen` lists the settings; `+config chargen/<setting>=<value>` changes one. In the web portal,
/apps/chargen/settings changes them too, with the same checks.

| Setting | Default | What it does |
|---|---|---|
| `cap` | 0 | The most characters with the approved role. 0 is no cap. |
| `account-cap` | 0 | The most approved characters one account may have, counting those on the waitlist. 0 is no cap. |
| `approved-role` | approved | The role approval gives. |
| `show-queue` | yes | Applicants see their place and the typical wait, and anyone can use `+apps/queue`. |
| `wait-sample` | 20 | How many of the latest decisions the typical wait is the middle of. |
| `mail-offline` | yes | Applicants who are not connected hear about decisions and comments by @mail. |
| `comment-length` | 4000 | The longest comment, staff note or decision message, in characters. |

Raising `cap` admits the waitlist into the new places at once.

At `account-cap`, the account's other characters cannot be submitted or approved until one is retired or
its approval is taken back. A character on no account is not counted.

## Hooks

The Chargen object runs these attributes as itself after each change, when a game sets them:
`` ON`SUBMIT ``, `` ON`WITHDRAW ``, `` ON`RETURN ``, `` ON`APPROVE ``, `` ON`UNAPPROVE ``,
`` ON`WAITLIST `` and `` ON`RETIRE ``.
Each gets `%<character>` (%0), the applicant's objid; the decisions also get `%<actor>` (%1), the
reviewer, and `%<message>` (%2). `` ON`SUBMIT `` also gets `%<round>`, how many times it has been submitted, and
`` ON`APPROVE `` gets `%<record>`: 1 when a reviewer approved it, 0 when a place opened for a waitlisted one.

A package that adds to these sets `` ON`<hook>`<NAME> `` instead, such as `` ON`SUBMIT`JOBS ``, which runs
after the hook with the same arguments.

Example, sending each approved character to the docks:

```
&ON`APPROVE Chargen=@tel %<character>=#123; @link %<character>=#123
```

Output: nothing; the next approval runs it.

**See also:** [[config|help:plus-config.config]]
