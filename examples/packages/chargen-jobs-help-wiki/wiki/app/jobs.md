Each character application has a job in the **Applications** bucket that follows it.

- The first `+app/submit` files the job, in the applicant's name. Submitting again writes on the same job and hands it back to staff, and opens it again if it was closed.
- `+app/withdraw` writes on the job, which then waits on the applicant.
- `+app/return` writes what the reviewer asked for, and the job waits on the applicant.
- `+app/approve` closes the job as approved. With every place taken, it writes that the application waits for one, and closes the job when a place opens; the job stays with staff while it waits.
- `+app/retire` and `+app/unapprove` add a staff note.
- Approving a character with no application writes nothing, because there is no job.

The portal's buttons at /apps/chargen do the same as these commands. Chargen tells the applicant about each decision, so the job's entries reach only staff; the applicant reads them with `+job <number>`.

Applications are decided in `+app` or the portal, never in `+job`: closing the job there changes nothing about the application. To see the jobs, a reviewer needs the Applications bucket too: `@role/assign <player>=job-admin-applications`.

Example, an applicant submitting for the first time:

```
+app/submit
```

Output: the usual `Submitted.` line, and `+myjobs` lists a new job called `Application: <name>`.

**See also:** [[jobs|help:jobs.jobs]]
