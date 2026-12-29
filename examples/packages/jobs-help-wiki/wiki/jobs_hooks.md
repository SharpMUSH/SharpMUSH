A bucket runs code when its jobs change. Every bucket has one attribute per event, `` ON`<EVENT> ``,
which starts out as a comment naming its arguments, with an example. Replace the comment with code
and it runs, queued, after the change is written.

Each argument comes both by name and by position: %\<job> is %0, so a hook written for either reads
the same values: `help named arguments` says more.

The code runs **as the bucket**, so it can do only what the bucket may. Give the bucket what a hook
needs with `@permission/allow <bucket>=<permission>` or `@role/assign <bucket>=<role>`. Only the
bucket's controllers can write its hooks. `+bucket/set` never changes them, so a bucket admin
cannot write code that runs with the bucket's privileges.

- `` ON`FILE ``: Runs after a job is filed in this bucket. %\<job> (%0): job number. %\<filer> (%1): objid of whoever filed it. %\<title> (%2): the job's title. %\<how> (%3): how it was filed: command, query, portal or api.
- `` ON`REPLY ``: Runs after someone writes on a job in this bucket. %\<job> (%0): job number. %\<actor> (%1): objid of the writer. %\<entry> (%2): number of the new entry. %\<public> (%3): 1 for a public reply, 0 for a staff-only note.
- `` ON`CLAIM ``: Runs after a handler is added to or removed from a job in this bucket. %\<job> (%0): job number. %\<actor> (%1): objid of whoever did it. %\<handler> (%2): the handler, an objid or role:\<role>. %\<added> (%3): 1 when added, 0 when removed.
- `` ON`TURN ``: Runs after a job in this bucket changes whose turn it is. %\<job> (%0): job number. %\<actor> (%1): objid of whoever acted. %\<from> (%2): the old state. %\<to> (%3): the new state: new, staff, player or held.
- `` ON`APPROVE ``: Runs after a job in this bucket is approved. %\<job> (%0): job number. %\<actor> (%1): objid of whoever approved it. %\<filer> (%2): objid of whoever filed it. %\<entry> (%3): number of the entry holding the approval text.
- `` ON`DENY ``: Runs after a job in this bucket is denied. %\<job> (%0): job number. %\<actor> (%1): objid of whoever denied it. %\<filer> (%2): objid of whoever filed it. %\<entry> (%3): number of the entry holding the reason.
- `` ON`COMPLETE ``: Runs after a job in this bucket is completed. %\<job> (%0): job number. %\<actor> (%1): objid of whoever completed it. %\<filer> (%2): objid of whoever filed it. %\<entry> (%3): number of the entry holding the closing text.
- `` ON`CANCEL ``: Runs after a job in this bucket is canceled. %\<job> (%0): job number. %\<actor> (%1): objid of whoever canceled it. %\<filer> (%2): objid of whoever filed it. %\<entry> (%3): number of the entry holding the closing text.
- `` ON`REOPEN ``: Runs after a closed job in this bucket opens again. %\<job> (%0): job number. %\<actor> (%1): objid of whoever reopened it. %\<byfiler> (%2): 1 when the filer reopened it by replying, 0 when staff did.
- `` ON`TRANSFER ``: Runs on both buckets after a job moves between them. %\<job> (%0): job number. %\<actor> (%1): objid of whoever moved it. %\<from> (%2): objid of the old bucket. %\<to> (%3): objid of the new bucket.
- `` ON`DUE ``: Runs after a job's due date in this bucket changes. %\<job> (%0): job number. %\<actor> (%1): objid of whoever changed it. %\<old> (%2): the old due date, in seconds, or empty. %\<new> (%3): the new one, or empty.
- `` ON`PRIORITY ``: Runs after a job's priority in this bucket changes. %\<job> (%0): job number. %\<actor> (%1): objid of whoever changed it. %\<old> (%2): the old priority. %\<new> (%3): the new one: low, normal or high.
- `` ON`OVERDUE ``: Runs once when a job in this bucket passes its due date while waiting on staff. %\<job> (%0): job number. %1: empty, since nobody acted. %\<due> (%2): the due date, in seconds.
- `` ON`DELETE ``: Runs after a job in this bucket is deleted. %\<job> (%0): job number. %\<actor> (%1): objid of whoever deleted it. %\<title> (%2): the job's title.
- `` ON`CHECK ``: Runs after a checklist step is ticked or unticked, by staff or by attaching a scene log. %\<job> (%0): job number. %\<actor> (%1): objid of whoever did it. %\<step> (%2): the step's number. %\<done> (%3): 1 when ticked, 0 when unticked.
- `` ON`REVERT ``: Runs after staff revert a job this bucket approved at once. %\<job> (%0): job number. %\<actor> (%1): objid of whoever reverted it. %\<filer> (%2): objid of whoever filed it. %\<entry> (%3): number of the entry holding the reason.

`job(%<job>, <field>)` reads the job from inside a hook: see [[jobs api|help:jobs.jobs_api]].

## Examples

Grant the approved role when an application is approved. The bucket must hold `roles.admin` through a role ranked above `approved`, since nobody can manage a role at or above their own highest; [[jobs audit|help:jobs.jobs_audit]] shows how:

```
&ON`APPROVE Applications=@role/assign %<filer>=approved; @pemit %<filer>=Your application, job %<job>, was approved.
```

Tell a job's handlers when it goes overdue:

```
&ON`OVERDUE Requests=@dolist [job(%<job>,handlers)]=@pemit ##=Job %<job> is overdue.
```

Post completed bugs to a channel:

```
&ON`COMPLETE Bugs=@cemit Staff=Bug %<job> is fixed: [job(%<job>,title)]
```

Undo what an approval made at once did, in a bucket with `audit` on:

```
&ON`REVERT Applications=@role/unassign %<filer>=approved
```

**See also:** [[buckets|help:jobs.buckets]] · [[jobs api|help:jobs.jobs_api]]
