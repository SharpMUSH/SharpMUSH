`+rel` keeps the relationships between characters. Both players confirm one before anyone else sees it.

- `+rel` lists yours, then anyone asking you and anyone you are waiting on.
- `+rel <name>` shows that character's card: a few of their `+finger` fields, the relationship between you, your note about them, and the relationships of theirs you may see.
- `+rel/types` lists the types.

## Asking and confirming

- `+rel/set <name>=<type>` says what someone is to you: `+rel/set Wren=sibling`. A type is named by its key or its label.
- The other player is told, with links to answer. `+rel/confirm <name>` takes the other side of it: when you say Wren is your Parent, Wren confirms that you are their Child.
- `+rel/decline <name>` turns down what they asked.
- `+rel/set` on a confirmed relationship changes your side. The other player confirms it again.
- `+rel/end <name>` ends it on both sides, whatever state it is in.

Until both have confirmed, only the two of you see it.

## About a relationship

- `+rel/text <name>=<text>` adds a line about it, shown beside it: `+rel/text Wren=Raised her after the fire`. Nothing after the `=` clears it.
- `+rel/hide <name>` keeps your side to the two of you and staff. Either side hidden hides the relationship. `+rel/unhide <name>` shows it again.

## Your notes

`+rel/note <name>=<text>` keeps a note about anyone, related or not, that only you see. It shows on their card, in the game and in the portal. Nothing after the `=` clears it.

What you type is evaluated as you, as `say` is.

**Subtopics:** [[card|help:relationships.rel_card]]
