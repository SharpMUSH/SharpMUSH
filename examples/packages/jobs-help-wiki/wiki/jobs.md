Jobs are how you ask staff for something and how staff keep track of it: an application, a
room fix, a bug, a plot idea. Each job lives in a **bucket**, and each has a running conversation.

## Whose turn it is

A job is always waiting on someone:

- **New**: just filed, nobody has picked it up.
- **With staff**: staff owe the next answer.
- **Waiting on you**: staff answered and are waiting for your reply.
- **On hold**: parked on purpose.
- **Closed**: approved, denied, completed or canceled.

Replying passes the turn. When you reply to a job closed a short while ago, it opens again.

## After you file

- Most buckets answer at once with a first reply saying how soon staff usually answer there. That
  is measured from the bucket's last few jobs; until there are enough, it is the bucket's turnaround.
- A bucket can approve some requests as soon as they are filed. Staff look them over afterwards and
  can undo one, saying why.
- Staff may leave an **Update** on the job: one line saying where it stands.
- A bucket can give each job a **checklist**, such as the steps an application goes through. `+job <#>`
  shows which are done. Staff tick a step with `+job/check <#>=<step>` and untick it with `/uncheck`.

## Commands

- `+request <title>=<text>`: ask staff for something. `+request Building/Broken exit=...` files in a bucket by name.
- `+jobs`: your open jobs, and for staff, what needs them.
- `+job <#>`: read one. `+job/reply <#>=<text>` answers it.

`+job`, `+jobs`, `+myjob`, `+myjobs`, `+ticket`, `+tickets` and `+requests` are the same command, and `+request <#>` reads a job, so use the one you know.

**Subtopics:** [[api|help:jobs.jobs_api]] · [[format|help:jobs.jobs_format]]

**See also:** [[request|help:jobs.request]] · [[jobs format|help:jobs.jobs_format]] · [[buckets|help:jobs.buckets]]
