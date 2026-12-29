`+welcome` shows your getting-started checklist: what to do first on this game, and how. It keeps track as you go.

- `+welcome` shows the list, each step numbered.
- `+welcome <number>` tells you more about that step: why it matters and how to do it. `+welcome <step>` works too, such as `+welcome basics`.
- `+welcome/done <step>` ticks off a step you have done, by number or name. Some steps tick themselves off: setting a description, joining a channel, getting approved.
- `+welcome/undo <step>` opens one you ticked off again.
- `+welcome/hide` stops the list showing at login. `+welcome/show` brings it back.

The list shows each time you log in while a step is open, unless the game shows it only once.

Example:

```
> +welcome/done basics
[WELCOME] Done: Learn the basics. 3 steps to go.
```

Output: one line naming the step and how many are left.
