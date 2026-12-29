Who works which jobs comes from permissions, held through roles:

| Permission | Lets you |
|---|---|
| `softcode.jobs.admin` | work every bucket, delete jobs, and create and change buckets |
| `softcode.jobs.<bucket>` | work one bucket's jobs and change its settings |

The package brings a role for each:

- `job-admin` (**Job Admin**) allows `softcode.jobs.admin`.
- `job-admin-applications` (**Job Admin - Applications**) allows `softcode.jobs.applications`, and so on for every bucket.

Give someone a bucket with `+bucket/grant Applications=<player>` or `@role/assign <player>=job-admin-applications`. A role of your own
can allow the same permission: `@role/allow helper=softcode.jobs.requests`.

The `wizard` and `royalty` roles hold `softcode.jobs.admin`. Nobody else holds these until
something allows them.

A bucket's **work lock** is what is actually checked: by default
`perm^softcode.jobs.admin|perm^softcode.jobs.<bucket>`. Change it with `+bucket/lock` to add
anything a lock can test.

**See also:** [[buckets|help:jobs.buckets]]
