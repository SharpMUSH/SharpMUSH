Staff set what `+census` counts by in `+config census/dimensions`, a table. Each dimension has a
name players type, a `label`, a `kind` that says how a character's value is read, a `path` the kind
reads, how values `compare`, who sees it (`access`) and an `order`.

- `attribute`: the attribute the path names, such as `` APP`THEME ``.
- `role`: the highest role they hold among those the path names, any role when it is empty. Players can count only by those, and an empty path leaves out the roles of `+group`.
- `offline`, `created`: how long since they were last on, or were made. Compare as `duration`.
- `alts`: how many characters are on their account. Compare as `number`.

A new dimension is seen only by staff (the softcode.census.staff permission) until its access is
`everyone`. Everyone then sees its values, as the census reads them, unless an attribute is mortal_dark.

With the census-profile package installed, a dimension whose `page` is on is also a way to arrange the
portal's Characters page. It is off for every dimension until staff turn it on. The dimension has to
be of kind `attribute` or `role`, compared as `text`.

Two more settings decide which values are listed, see [[census/listed|help:census.census/listed]]:

- `new`: `listed` counts a new value at once. `unlisted` leaves it out until staff run `+census/list`.
- `unlisted`: whether `everyone` or only `staff` may see the unlisted values with `+census/unlisted`.

Example:

```
> +config/add census/dimensions/theme=Theme
> +config census/dimensions/theme/path=APP`THEME
> +config census/dimensions/theme/access=everyone
```

Output: one line from `+config` for each change, then `+census theme` counts by theme.

On a big game, `` @attribute/index APP`THEME `` makes a filter such as `theme=Marvel` read the index.
