## The queue

`+jobs` opens on what needs staff in the buckets you work, oldest wait first and high priority on
top, followed by your own open jobs. A job waiting on its player is never overdue, because the due
date only counts while it is staff's turn.

- `+jobs <bucket>`: one bucket. `+jobs/all`: everything open.
- `+jobs/new`, `/mine`, `/overdue`, `/player`, `/held`.
- `+jobs/who <player>` (jobs they handle), `/from <player>` (jobs they filed), `/search <text>`.
- `+job/old [<bucket>]`: closed jobs.
- `+job/next` reads the next unread job, `+job/scan` lists them, `+job/brief` counts.
- Every list comes in pages when it outgrows your screen, and the page is a last switch:
  `+jobs/2`, `+jobs/new/2`, `+job/old/3 Requests`.

## Working a job

- `+job <#>`, `+job/all <#>` (with the log), `+job/last <#>=<n>`.
- `+job/reply <#>=<text>`: the player sees it, and it becomes their turn.
- `+job/note <#>=<text>` (or `/add`, `/comment`): staff only.
- `+job/claim <#>`, `/unclaim`, `/assign <#>=<players and +roles>`, `/unassign`.
- `+job/watch <#>` (or `/tag`): hear about every change without handling it.
- `+job/approve`, `/deny`, `/complete`, `/cancel <#>[=<text>]`; `+job/reopen <#>`.
- `+job/due <#>=3d`, `+job/priority <#>=high`, `+job/trans <#>=<bucket>`.
- `+job/status <#>=<text>`: the **Update** line the player reads on the job. Empty clears it.
- `+job/check <#>=<step>` and `/uncheck`: tick a checklist step, or untick it. See [[jobs checklist|help:jobs.jobs_checklist]].
- `+jobs/audit`, `+job/audit <#>`, `+job/revert <#>=<why>`: approvals made at once. See [[jobs audit|help:jobs.jobs_audit]].

Every switch is in [[jobs commands|help:jobs.jobs_commands]].

**See also:** [[jobs commands|help:jobs.jobs_commands]] · [[buckets|help:jobs.buckets]] · [[jobs audit|help:jobs.jobs_audit]] · [[jobs checklist|help:jobs.jobs_checklist]]
