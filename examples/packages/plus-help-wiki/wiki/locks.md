A topic can be for some readers only. A reader who fails its lock never meets it: not on the
front page, in a listing, a search or a see-also line, nor by typing its name.

A source declares its locks in a `LOCK` tree on the same object as its `HELP` tree:

- `LOCK` locks every topic the object carries, which hides the whole source.
- `` LOCK`<path> `` locks the topic at `` HELP`<path> `` and every subtopic below it. In a path,
  `/` is a backtick and a space is `_`: `house rules/pets` is `` HOUSE_RULES`PETS ``.

The value is a lock key, as `@lock` takes: `perm^config.admin`, `role^wizard|role^royalty`
or `flag^builder`. It is evaluated on its object first, so a package can name one of its
own objects by its reference. A key that cannot be read hides the topic from everyone.

```
&LOCK`CONFIG Config Help=perm^config.admin
```

Output: nothing; `+help config` and its subtopics are now hidden from anyone without
`config.admin`.

Staff lock the game's own topics with `+help/restrict <topic>=<lock>` and free one with
`+help/unrestrict <topic>`. A reader who passes a lock sees `Shown only to:` and the lock
at the foot of the topic. An indirect lock, `` @<object>/<lock> ``, shows as the object's
name and the lock's: `@Jobs/staff` reads `Shown only to: Jobs staff`.

**See also:** [[write|help:plus-help.write]] · [[sources|help:plus-help.sources]]
