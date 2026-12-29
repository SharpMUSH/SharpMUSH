The roster has no way to apply built in, because games choose differently. Three common ones:

- Players ask staff, and staff use `+roster/assign`. Say how to ask with `+config roster/how-to-get=<text>`.
- Players apply through the job queue: install the `roster-jobs` package, which adds `+roster/apply`.
- A game's own code calls `` INC`API`ASSIGN `` when its own process says yes. See `+help roster/code`.
