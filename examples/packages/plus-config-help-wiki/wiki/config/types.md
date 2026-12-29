Every setting has a type, which says what it accepts and how it is stored. The stored form is
what the system's code reads.

- `text`: anything; a setting can cap its length and require it to match a pattern.
- `integer`: a whole number, often between a least and a most.
- `number`: any number, the same way.
- `boolean`: `yes` or `no`; `on`, `off`, `true`, `false`, `1` and `0` work too. Stored as 1 or 0.
- `duration`: a length of time, such as `4h`, `30m`, `1d 12h` or `45` (seconds). Stored in seconds.
- `choice`: one word from a short list.
- `list`: words separated by spaces, or items separated by another mark such as `|`, each kept
  once, sometimes from a fixed set. Use `/add` and `/remove` to change a few.
- `pattern`: a regular expression.
- `object`: anything you can name or give a dbref for, sometimes only rooms or only players.
  Stored as an objid.
- `timezone`: a time zone, such as `Europe/London` or `UTC`.
- `lock`: a lock as `@lock` takes it, such as `role^staff|=*Ann`. Never empty.
- `table`: named entries, each with fields of the types above. Change one field at a time.

`+config <system>` shows, beside each setting, what it accepts.
