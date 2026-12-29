A bucket can give every new job the same steps to go through, such as what staff check on an
application:

```
+bucket/set Applications/checklist=Sheet checked|Background read|scene:A log of a scene you played
```

Each job keeps the checklist its bucket had when it was filed. `+job <#>` shows the steps, and
which are done, by whom and when:

```
1. [x] Sheet checked · God, Oct 15
2. [ ] Background read
3. [ ] A log of a scene you played · +job/scene 4=<scene>
```

- `+job/check <#>=<step>` ticks a step; `+job/uncheck <#>=<step>` unticks it. Staff only.
- The bucket's `` ON`CHECK `` hook runs after each, so code can act once every step is done.

## Scene logs

A step starting with `scene:` asks for the log of a scene. The filer, a helper or staff attach
one with `+job/scene <#>=<scene>`: it goes on the job as a reply with a link to the log, and ticks
the first scene step still open. The filer and helpers can attach only scenes they were in.

Scene logs need the Scene plugin. Without it, `scene:` steps are left out of every job's
checklist and `+job/scene` is refused.
