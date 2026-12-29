Applications are jobs in the **Roster** bucket. Whoever works it decides them: the `softcode.jobs.roster` permission, which the `job-admin-roster` role allows, or `softcode.jobs.admin`.

- `+job/approve <number>` gives the character to the applicant's account, as `+roster/assign` would, and closes the other open applications for it as denied. If the roster refuses, because the account holds as many roster characters as it may or the character is no longer available, the job gets a staff note saying why.
- `+job/deny <number>=<reason>` refuses one.
- `+roster/assign` without a job does the same: an application from the account that gets the character is approved, and the others are denied.

Nobody can file in the Roster bucket with `+request`: applications come only from `+roster/apply`.

`+config roster-jobs/max-open` is how many applications one account may have open. 3 by default.
