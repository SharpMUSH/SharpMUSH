A bucket with `audit` on approves a job as soon as it is filed, and staff check it afterwards. Use
it for requests that are almost always granted, where waiting costs more than the odd mistake.

```
+bucket/set Building/audit=yes
```

Filing in such a bucket closes the job as approved at once, by the bucket, and runs its
`` ON`APPROVE `` hook the same way staff approving it would. The player is told it is approved and
that staff look approvals over later.

`+bucket/lock <bucket>/audit=<lock>` limits who gets it: anyone else's job waits for staff as
usual. With no lock, everyone does.

## Checking

- `+jobs/audit` lists the approvals nobody has checked yet, in the buckets you work. `+jobs`
  lists them too, as **Approved, to check**.
- `+job/audit <#>`: the approval stands.
- `+job/revert <#>=<why>`: undo it. The job shows **Reverted**, the reason goes to the player, and
  the bucket's `` ON`REVERT `` hook runs.

## Undoing

Each bucket undoes its own approvals in `` ON`REVERT ``, since only it knows what `` ON`APPROVE ``
did. A bucket that grants a role on approval takes it back:

```
&ON`APPROVE Applications=@role/assign %<filer>=approved
&ON`REVERT Applications=@role/unassign %<filer>=approved
```

The hooks run as the bucket, so the bucket needs `roles.admin` through a role of its own, ranked
above the role it grants:

```
@role/create grants-approved=Jobs/Grants Approved
@role/priority grants-approved=12
@role/allow grants-approved=roles.admin
@role/assign Applications=grants-approved
```

A bucket with `audit` on and no `` ON`REVERT `` written can still be reverted; nothing is undone
but the job's outcome.
