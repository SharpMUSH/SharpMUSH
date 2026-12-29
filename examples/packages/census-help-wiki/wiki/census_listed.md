Staff can take a value off the list, such as a theme the game no longer accepts. `+census` then leaves
out the characters who hold it, and a line under the box says how many. The characters keep the value.

- `+census theme` and `+census theme=star*` leave unlisted values out.
- `+census theme=Marvel`, an exact name with no `*` or `?`, finds the characters even when it is unlisted.
- `+census/unlisted <dimension>` shows its unlisted values, if staff let everyone see them.

Staff (the softcode.census.staff permission) also have:

- `+census/unlist <dimension>=<value>` takes a value off the list. `*` and `?` match several of the
  values characters hold.
- `+census/list <dimension>=<value>` puts it back.
- `+census/all <query>` counts every character, whatever is listed.

Only a dimension that compares as `text` has unlisted values.

Example:

```
> +census/unlist theme=Marvel
> +census/unlisted theme
```

Output: a line saying Marvel is unlisted, then a box with a row per unlisted value: how many
characters hold it and the day staff unlisted it. `new` marks a value that waits for staff, see
`+help census dimensions`.
