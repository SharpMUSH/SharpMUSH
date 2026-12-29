`+wear` and `+remove` change one piece of your description and leave the rest. Pieces are saved with `+desc/save <slot>/<name>=<text>`; see [[+help desc|help:multidescer.desc]].

- `+wear <name>` puts a piece or an outfit on over what you are wearing. `+wear <name> + <name>` puts on several.
- `+remove <name>` takes a piece off. An outfit's name takes off its pieces.
- `+remove/all` takes everything off, which leaves your description empty until you wear something.
- `+wear` on its own lists what you have, as `+desc` does.

Some slots hold one piece at a time, such as `feet`: putting on new shoes takes the old ones off. Some cover others: while something is worn in `outer`, what is worn in `top` does not show. `+desc/slots` lists each slot's rules, and [[+help desc|help:multidescer.desc]] says how to change them.

Add `/noisy` to tell the room: `Mira puts on red coat.`

Example:

```
> +wear red coat
[DESC] You put on red coat.
> +remove red coat
[DESC] You took off red coat.
```

Output: one line each, and your description changes at once.

**See also:** [[desc|help:multidescer.desc]]
