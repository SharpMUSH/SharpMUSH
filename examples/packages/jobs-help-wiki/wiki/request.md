## Filing

- `+request/draft new`: start a request to fill in a step at a time. You can keep playing and chatting while it is open.
- `+request/draft set <field>=<value>`: fill in `bucket`, `title`, `text`, or `softcode` (`true` to show your text exactly as typed). Text is kept as you type it.
- `+request/draft review` checks the request. Then `back` returns to editing, `file` files it, and `cancel` throws it away.
  A draft belongs to the connection that started it. It lasts 30 minutes after you last use it, and ends when you log out, disconnect or the game restarts.
- `+request <title>=<text>`: files in the Requests bucket.
- `+request <bucket>/<title>=<text>`: files in a bucket by its full name, such as `+request Applications/Ready for review=...`. `+job/create` and `+job/new` do the same. The part before the `/` is a bucket only when it is a bucket's whole name, so `+request Help w/ exits=...` is just a title.
- `+bug`, `+typo`, `+pitch` and `+apply <title>=<text>` file in Bugs, Building, Plots and Applications.
- `+buckets` lists the buckets you can file in.

## Following up

- `+jobs`: your open jobs. A `*` marks something new.
- `+jobs/old`: your closed jobs.
- `+job <#>`: read one.
- A list longer than your screen comes in pages, and the page is a last switch: `+jobs/old/2`.
- `+job/reply <#>=<text>`: answer. Within a few days of a job closing, a reply opens it again.
- `+job/scene <#>=<scene>`: attach the log of a scene you were in, when a checklist asks for one. It
  shows only on games that keep scene logs.
- `+job/cancel <#>`: withdraw a job you filed.
- `+job/addhelper <#>=<player>`: let someone else read and answer it. `+job/remhelper <#>=<player>` takes it back; a helper can remove themselves.
- `+jobs/catchup`: mark everything read.
- `+job/options mail=off`: stop the @mail copies of staff replies.

Messages are markdown. Add `/softcode` to show yours exactly as typed: see [[jobs format|help:jobs.jobs_format]].

**See also:** [[jobs|help:jobs.jobs]] · [[jobs format|help:jobs.jobs_format]]
