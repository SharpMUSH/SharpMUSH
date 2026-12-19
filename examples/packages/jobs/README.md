![Jobs logo](logo.webp)

# Jobs

Requests from players to staff, worked in buckets, with the `+job` and `+request` commands players of
AnomalyJobs and Volund's job system know. Each job has a running conversation and always says whose turn it
is: new, with staff, waiting on you, on hold, or closed.

![A player's open jobs with `+jobs`](shots/jobs.webp)

*A player's open jobs with `+jobs`.*

![Open jobs in the web portal, from `jobs-app`](shots/app-jobs.webp)

*Open jobs in the web portal, from `jobs-app`.*

## Commands

- `+request <title>=<text>` asks staff for something; `+request <bucket>/<title>=<text>` files it in a bucket.
- `+jobs` lists your open jobs, and for staff what needs them.
- `+job <#>` reads one, and `+job/reply <#>=<text>` answers it.

The `jobs-app` package adds jobs to the web portal.

## Add-ons

- `jobs-app`
- `jobs-config`
- `jobs-help`
