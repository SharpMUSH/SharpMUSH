## Reading

- `job(<#>, <field>)`: `number`, `bucket`, `title`, `state`, `outcome`, `priority`, `filer` (empty when the bucket hides the filer, except to the filer, a Job Admin or the bucket's hooks), `filed`, `due`, `updated`, `overdue`, `handlers`, `watchers`, `helpers`, `entries`, `update` (the line players read), `steps` and `done` (how many checklist steps it has and has done), `scenes` (the scene logs attached), `audit` (`pending`, `passed` or `reverted` for an approval made at once), `answered` (when staff first replied, in seconds), `turned` (when the turn last passed between the filer and staff, in seconds).
- `jobs([<bucket>[, open/all/<state>]])`: job numbers, newest first.
- `jobentries(<#>[, <viewer>])`: the numbers of the messages `<viewer>` may read.

They answer for jobs the calling object may see, for holders of `game.see_all`, and for a bucket's own hooks.

## Filing from other code

From a wizard object, such as a chargen's submit command, run the API in place with the job's parts as named arguments. It leaves the new number in `%q<job>`, empty when the job was refused:

```
@trigger/inline/nobreak/args Jobs/INC`API`FILE=player,%#,bucket,Applications,title,Application for %n,text,[v(sheet)]; @pemit %#=Filed as job %q<job>.
```

Text with commas in it arrives whole. Add `format,softcode` to show the text as typed. A refusal stops only the API, never the code that called it.

- `` INC`API`REPLY `` and `` INC`API`NOTE `` take `job`, `actor` and `text` (and `format`): a public reply, or a staff note. A reply also takes `quiet,1`, which tells only staff, for code that already told the filer, and `keep,1`, which leaves whose turn it is when the actor works the bucket.
- `` INC`API`STAFF `` takes `job` and `actor`, and hands the job back to staff, opening it again when it is closed. A reply from someone who works the bucket would leave it waiting on the filer instead.
- `` INC`API`CLOSE `` takes `job`, `actor`, `outcome` (approved, denied, completed or canceled) and, when there is one, the closing `text`. `quiet,1` tells only staff.

## The portal

The jobs-app package puts the same queue in the web portal at `/apps/jobs`, reading these jobs through the HTTP handler.

A report of a profile gallery image, sent from the portal's image viewer, files a job in the Staff bucket as whoever reported it, with the image's address, its caption and the reason. `+config jobs/gallery-bucket=<bucket>` sends them elsewhere.
