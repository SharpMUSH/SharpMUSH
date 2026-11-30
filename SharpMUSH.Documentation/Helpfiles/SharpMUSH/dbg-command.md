<!-- help-article
{
  "corpus": "help",
  "id": "dbg-command",
  "lookup": "dbg",
  "aliases": [],
  "sections": [
    {
      "id": "dbg-examples",
      "heading": "dbg examples",
      "lookup": "dbg examples"
    }
  ],
  "redirects": {
    "dbg2": "dbg examples"
  }
}
-->
# dbg

`dbg[/verbose][/puppet] <command>`<br>
`dbg/stop`

`dbg` runs `<command>` and shows you the DEBUG output of every object you control that the command reaches. No flag is set on any object. The trace follows everything the command queues: `@dolist`, `@wait`, `@trigger`, `$`-commands and `@force`.

- `/verbose` also shows each command those objects run, as VERBOSE does.
- `/puppet` also shows what those objects hear, as `Name> text`, as PUPPET does. Players are left out.
- `/stop` ends the trace you have running.

While the trace runs, everything you are told goes only to the connection you typed `dbg` on. Your other connections hear none of it.

The trace ends when nothing the command queued is left to run, and you are told `Debug trace finished.` It also ends after 5 minutes, or when you start another trace or type `dbg/stop`. Anything still queued then runs as usual, but shows nothing more.

You see output only from objects you control, the same objects whose DEBUG output would go to you as their owner.

::: seealso
- [DEBUG]
- [VERBOSE]
- [PUPPET]
- [}]
:::

## dbg examples

```sharp
> &cmd Test=$wc *: @dolist %0=@pemit %#=[strlen(##)]
> dbg wc one three
#14! [strlen(##)] :
#14!  ## => one
#14! [strlen(##)] => 3
3
#14! [strlen(##)] :
#14!  ## => three
#14! [strlen(##)] => 5
5
Debug trace finished.
```

Output: the DEBUG lines of both `@dolist` entries, then the trace's end.

```sharp
> dbg/verbose @wait 1=think [add(1,2)]
#5] think [add(1,2)]
#5! [add(1,2)] :
#5! [add(1,2)] => 3
3
Debug trace finished.
```

Output: the queued command, its evaluation, and the end a second later.
