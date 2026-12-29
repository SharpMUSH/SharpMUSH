`+config groups` shows the game's settings for groups, and `+config groups/<setting>=<value>` changes one:

- `player-groups`: how many groups one player may start with `+group/create`. 0 by default, so only staff start groups. A player can delete a group they started while they are at rank 1 in it.
- `max-subgroups`: how many subgroups one group may have. 10.
- `leader-channels`: `yes` lets members with the `manage` permission make channels for their group. `no` by default.
- `show-second`: `yes` adds a column to the lists of groups and subgroups with who is at rank 2. `no` by default. Screens narrower than 60 characters leave it out.
- `descriptions`: `wiki` or `group`, where `+group/set <group>/description` writes. `wiki` by default: a wiki page named after the group, which only those with the group's `manage` permission can edit. With `group`, the text is kept on the group, and a linked wiki page is shown only when there is none. Descriptions already written stay where they are.
- `logo-side`: `right` or `left`, the side of the description a group's logo is on. `right` by default.
- `page`: `yes` lets players show the portal's Characters page by group. `no` by default. It needs the `groups-profile` package. Hidden groups and private member lists stay so there.
- `categories`: the categories a group can be given, with `|` between them, in the order `+group` lists them. Empty by default: a group then takes any category, and they are listed alphabetically.

## Example

```
> +config groups/categories=Military|Guilds|Families
> +group/set navy/category=Military
```

Output: `+group` lists the Navy under Military, before the groups under Guilds.
