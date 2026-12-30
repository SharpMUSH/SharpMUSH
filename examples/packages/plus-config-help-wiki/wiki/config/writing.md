A system gets settings by declaring them on its own object, then registering that object.
The values stay on that object, and its code reads one with `v()`, whether or not `+config` is
installed.

Each setting is an attribute under `` DATA`CONFIG `` holding the value, with leaves under it:

```
&DATA`CONFIG obj=What these settings change, in one line.
&DATA`CONFIG`HOURS obj=14400
&DATA`CONFIG`HOURS`TYPE obj=duration
&DATA`CONFIG`HOURS`DEFAULT obj=14400
&DATA`CONFIG`HOURS`MIN obj=600
&DATA`CONFIG`HOURS`DESCRIPTION obj=How long a status lasts.
```

Output: nothing; the leaves are data.

The leaves are `TYPE` (required), `DEFAULT`, `DESCRIPTION`, `LABEL` (a display name such as
Idle after), `EXAMPLE` (a value as typed, shown as an example), `MIN` and `MAX` (numbers, durations
in seconds, a text's length, a list's size), `CHOICES` (for a choice, or a list's allowed
words), `PATTERN` (a text, or each word of a list), `DELIMITER` (what splits a list's items,
when not a space), `OBJECTTYPE` (ROOM, PLAYER, THING, EXIT),
`PERMISSION` (who may change it, instead of config.admin) and `CHECK` (the name of an attribute
on the same object: it gets the value as `%0` and the setting as `%1`, and returns nothing when
the value is fine or the reason it is not). Write `DEFAULT` and the value in stored form.

A `table` keeps its entries on the `STORE` object (the system's own when unset; same owner, and
`NO_COMMAND` or a no_command `PATH` attribute) under `PATH`: `` <PATH>`<ENTRY> `` holds the
`ENTRY` field and each other field is a leaf beneath it. Declare each field as
`` DATA`CONFIG`<table>`FIELD`<field> `` leaves, list them in order in `FIELDS`, limit new names
with `KEYPATTERN`, and set `FIXED` to 1 to stop entries being added or removed. A `CHECK` on a
field also gets the entry as `%2` and the field as `%3`.

Staff with `config.admin` register the object: `+config/register <system>=<object>`. A package
registers by filling the `plus-config/systems` slot with a `` SYSTEM`<system> `` attribute whose value is
the object, and the package manager adds and removes it. After a change the object's `ACONFIG` attribute, if it has one, is
triggered with `%<setting>`, `%<value>`, `%<previous>`, `%<by>` and `%<action>` (`set`, or
for a table `add` or `remove`, with `%<entry>` and `%<field>`). For `remove`, `%<removed>` holds the
entry's other fields as they were, a JSON object of strings such as `{"covers":"top"}`.

`` DATA`CONFIG`LABEL `` is the system's display name, so no setting may be called `label`.
