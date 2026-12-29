A **bucket** groups jobs of one kind and says who works them. The game starts with:

| Bucket | For |
|---|---|
| Applications | character applications |
| Requests | anything else you need from staff; where `+request` goes |
| Building | rooms, objects, typos (`+typo`) |
| Bugs | code and server problems (`+bug`) |
| Plots | plot and scene proposals (`+pitch`) |
| Feedback | suggestions and complaints; staff do not see who sent them |
| Staff | staff-only work, hidden from players |

A bucket is always named by its full name, in any case.

## Looking

- `+buckets`: the buckets you can see, with their open jobs.
- `+bucket <name>`: what it is for and how it treats a job. Those who work it also see its locks, role and the hooks it runs.

## Settings

`+bucket/set <bucket>/<setting>=<value>`, by a Job Admin or someone who works the bucket:

- `description`
- `turnaround`: days to answer a new job before it is overdue; 0 for none
- `reopen`: days after closing in which the filer's reply opens a job again; 0 for never
- `anonymous`: `none`, `filer` (staff do not see who filed), or `staff` (players do not see staff names)
- `hidden`: `yes` shows the bucket only to those who work it
- `priority`: what new jobs start at
- `keep`: days a closed job stays; empty keeps them
- `acknowledge`: the first reply every new job gets at once, followed by how soon the bucket usually answers. Empty sends none.
- `checklist`: the steps every new job here gets, separated by `|`. Start a step with `scene:` to ask for a scene log. See `+help jobs checklist`.
- `audit`: `yes` approves a job as soon as it is filed and checks it later. See `+help jobs audit`.

## How soon

`+bucket <name>` shows **First answer**, the middle of how long the bucket's last jobs waited for
staff's first reply, and **Closed in**, the same for closing them. Each counts the last 25 jobs, once
there are 3; `+config jobs/wait-sample` changes how many. Jobs filed by staff, `/query` jobs and
approvals made at once are left out. Until a bucket has measured enough, players are told its
turnaround instead.

## Making and removing

Job Admin only:

- `+bucket/create <name>=<description>`: makes the bucket, its permission `softcode.jobs.<name>` and its role `job-admin-<name>`.
- `+bucket/rename <bucket>=<new name>`: its permission and role keep their names.
- `+bucket/disable <bucket>`: nothing new is filed in it or moved into it. Its jobs stay and are worked as before. `+bucket/enable <bucket>` takes new jobs again.
- `+bucket/delete <bucket>`: an empty bucket. Its role and permission go with it.
- `+bucket/delete <bucket>=<other bucket>`: moves its jobs, open and closed, to the other bucket first. A bucket with more jobs than `+config jobs/move-batch` (10 at first) stops taking new ones and moves them that many at a time; it is deleted, and you are told, once the last has moved.
- `+bucket/lock <bucket>/file=<lock>`, `/work=<lock>` and `/audit=<lock>`: who may file, who works it, and whose jobs it approves at once when `audit` is on. They are ordinary locks. `+bucket/unlock <bucket>/<lock>` clears the file or audit lock; a bucket always has a work lock.
- `+bucket/grant <bucket>=<player>`: gives them the bucket's role, so they work its jobs. `+bucket/revoke <bucket>=<player>` takes it back.

The bucket `+request` files in can be neither disabled nor deleted. Renaming it keeps `+request` filing there. `+config jobs/default-bucket` points `+request` at another bucket, and `+config jobs` lists the buckets `+bug`, `+typo`, `+pitch`, `+apply` and gallery reports file in.

The portal's **Bucket settings** page does the same: **New bucket** under the list, and **Manage** on each bucket's page.
