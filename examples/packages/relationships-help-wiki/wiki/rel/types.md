The types are a `+config` table, `relationships/types`. Each has a label and two fields:

- `pair`: the type the other side takes. Parent's is `child`. Empty when both sides take the same type.
- `tone`: the colour the type is drawn in, a `tone()` name such as `green` or `warning`.

- `+config relationships/types` lists them, and `+config relationships/types/<type>` shows one.
- `+config/add relationships/types/cousin=Cousin` adds a Cousin type.
- `+config relationships/types/cousin/tone=purple` changes one field.
- `+config/remove relationships/types/cousin` takes it away.

Taking a type away leaves the relationships that use it, shown by their key. The types are kept on the Relationships object in the master room, as `` DATA`TYPE`<KEY> `` with `` `PAIR `` and `` `TONE `` under it.
