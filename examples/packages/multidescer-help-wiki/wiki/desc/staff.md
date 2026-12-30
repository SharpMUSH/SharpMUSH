Staff who can change the game's configuration (the `config.admin` permission) set the slots players start with, and the limits, with `+config`.

## Slots

Every player starts with these slots. A player who changes their own slots keeps a copy, and changes to this list no longer reach them until they type `+desc/resetslots`.

- `+config multidescer/slots` lists them, and `+config multidescer/slots/<slot>` shows one.
- `+config multidescer/slots/<slot>/order=<number>` sets where its pieces come. Lower comes first.
- `+config multidescer/slots/<slot>/paragraph=<name>` puts it in a paragraph. Slots with the same paragraph are joined by a space.
- `+config multidescer/slots/<slot>/covers=<slots>` hides the pieces of those slots while one of its pieces is worn. A slot cannot cover one that already covers it.
- `+config multidescer/slots/<slot>/max=<number>` sets how many may be worn at once. `0` is no limit, shown as none.
- `+config/add multidescer/slots/<slot>=<order>` adds one, and `+config/remove multidescer/slots/<slot>` takes one away. Pieces saved in a slot that is taken away stay, and come last in a description. A slot that covered it covers what it covered instead.

A changed slot shows the next time a player changes what they wear.

The slots are kept on the Multi-descer Store, inside the Multi-descer object in the master room, as `` SLOT`<NAME> `` holding the order, with `PARAGRAPH`, `COVERS` and `MAX` beneath.

## Settings

`+config multidescer` lists them and `+config multidescer/<setting>=<value>` changes one:

- `name-length`: the longest name of a piece or outfit. 30.
- `length`: the longest text of one piece. 8000, and never more than the game's own limit on an attribute.
- `max-entries`: how many pieces and outfits one character may keep. 100.
- `short-length`: the longest `+shortdesc`. 100.
- `max-slots`: how many slots a player may have in their own list, `whole` included. 30.

Example:

```
> +config multidescer/max-entries=50
[CONFIG] Done: multidescer/max-entries is now 50, was 100.
```

Output: one line saying what the setting is now and what it was.

A character's wardrobe is kept on the character, under `MULTIDESC`, flagged `wizard` so only the Multi-descer changes it. A player's own slots are under `` MULTIDESC`SLOT ``. The short description is `SHORTDESC` on the character.
