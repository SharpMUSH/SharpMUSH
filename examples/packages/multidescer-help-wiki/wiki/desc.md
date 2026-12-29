`+desc` keeps more than one description for your character and changes between them.

- `+desc <name>=<text>` saves a description. `+desc/save <name>=<text>` does the same.
- `+desc/save <name>` saves the description you have now, written with `@describe` or any other way, code and all.
- `+desc <name>` wears it: your description becomes that text.
- `+desc` on its own lists what you have saved and what you are wearing.

When you wear something and your description was written another way, such as with `@describe`, it is saved first, as `original` the first time and as `kept-<number>` after that, so nothing is lost.

What you type is evaluated as you, as `say` is. To keep `[`, `]` or `%` as they are, put a `\` before each.

Example:

```
> +desc winter=A tall woman bundled in grey wool.
[DESC] Saved the description 'winter'. +desc winter wears it.
> +desc winter
[DESC] You now wear winter.
```

Output: one line for each command, and `look me` shows the new description.

## Combining

`+desc <name> + <name>` wears several together, joined in the order of the slots they are in. Two whole descriptions are joined by a space.

## Pieces and slots

A description can be put together from pieces, each in a slot: `body`, `hair`, `top`, `feet` and so on. `+desc/slots` lists your slots and the order they come in.

- `+desc/save <slot>/<name>=<text>` saves a piece in a slot. A piece saved without a slot is in `whole`, which comes first.
- `+wear <name>` puts a piece on over what you are wearing. See [[+help wear|help:multidescer.wear]].
- Slots in the same paragraph are joined by a space; a new paragraph starts after a blank line.

Example:

```
> +desc/save body/build=She is broad-shouldered and quick.
> +desc/save top/shirt=A linen shirt is rolled to the elbows.
> +desc build + shirt
[DESC] You now wear build and shirt.
```

Output: your description is the two pieces, `build` and then `shirt`, each in its own paragraph.

## Your slots

Everyone starts with the game's slots. The first time you change one, you get a list of your own, and only you change it after that.

- `+desc/addslot <slot>=<after>` adds a slot right after another, in the same paragraph. Without `=<after>` it comes last.
- `+desc/slot <slot>/after=<slot>` moves a slot.
- `+desc/slot <slot>/paragraph=<name>` puts it in a paragraph. Slots with the same paragraph run on together. `none` makes it a paragraph of its own.
- `+desc/slot <slot>/hides=<slots>` hides your pieces in those slots while one of its pieces is worn. `none` hides nothing. A slot cannot hide one that already hides it.
- `+desc/slot <slot>/max=<number>` sets how many pieces it holds at once, from 0 to 100. `0` or `none` is no limit.
- `+desc/slot <slot>/name=<new name>` renames it. Its pieces, and the markers for it, go with it.
- `+desc/delslot <slot>` takes a slot away. Its pieces stay saved, and come last when worn. A slot that hid it hides what it hid instead.
- `+desc/resetslots` goes back to the game's slots.

The `whole` slot always comes first and keeps its name. Its hides and max change. A slot's name is one word of letters, digits and `_`, starting with a letter.

Example:

```
> +desc/addslot scars=face
[DESC] Added the slot 'scars' after 'face', in the body paragraph. +desc/save scars/<name>=<text> saves a piece in it.
> +desc/slot outer/hides=top scars
[DESC] While you wear a piece in 'outer', your pieces in 'top' and 'scars' do not show.
```

Output: one line for each change, and your description changes at once.

## A slot's place in a whole description

A whole description can hold a slot's place. Write the slot's name in angle brackets, such as `<face>`, and the pieces you wear in that slot are read there instead of in their own place. With nothing worn in the slot, the marker reads as nothing. `+desc/view` shows the markers as written.

A marker counts wherever it is written, even inside code that a look does not reach. Put a marker only where it is always read, or the slot's pieces show nowhere.

Example:

```
> +desc/save tall=A tall woman with <face>.
> +desc/save face/eyes=grey eyes
> +desc tall + eyes
```

Output: `look me` shows `A tall woman with grey eyes.`

## Outfits

`+desc/outfit <name>` saves the pieces you are wearing as an outfit. `+desc <outfit>` wears exactly those pieces, and `+wear <outfit>` adds them. Saving over an outfit's name replaces it.

## Changing what is saved

- `+desc/view <name>` shows a piece, or an outfit put together, as `look` would.
- `+desc/replace <name>=<text>` gives a piece new text. `+desc/replace <slot>/<name>=<text>` moves it to another slot too. A piece you are wearing changes your description at once.
- `+desc/rename <name>=<new name>` renames a piece or outfit.
- `+desc/delete <name>` deletes one. A deleted piece comes off and out of every outfit. A deleted outfit's pieces stay.

A name is letters, digits, spaces, `_`, `'` and `-`, up to 30 characters unless the game sets another limit. To wear or view one, you can type the start of a name when only one starts that way. Replace, rename and delete need the whole name.

## Telling the room

Add `/noisy` to `+desc`, `+wear` or `+remove` and the room is told, such as `Mira changes into winter.` Without it only you are told.

## In the portal

When the game has the Descriptions page, it is under Play in the portal. It shows what you wear now, your pieces by slot and your outfits, and it writes, changes, wears and deletes them as these commands do. Its slots page moves, adds, changes and takes away your slots. Text written there is kept exactly as written, unless you tick that it is code.
