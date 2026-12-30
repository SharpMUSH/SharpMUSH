`+staff` lists everyone holding one of the roles in `+config staff/roles`, highest first. By
default these are SharpMUSH's and RhostMUSH's staff roles: `immortal wizard moderator councilor
royalty architect guildmaster helper`. A role the game does not have lists nobody. The Role
column shows the first of them each character holds.

`+config/add` adds a role to the list and `+config/remove` takes one off. Setting it with `=`
replaces the whole list.

Example:

```
> +config/add staff/roles=builder
[CONFIG] Done: staff/roles is now immortal, wizard, moderator, councilor, royalty, architect, guildmaster, helper, builder, was immortal, wizard, moderator, councilor, royalty, architect, guildmaster, helper.
```

Output: one line saying what the setting is now and what it was.

A role given to an account reaches every character on it, so each of them is listed. Give a staff
role to the staff character itself to list only that one.
