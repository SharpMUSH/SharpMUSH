Staff award **plaques** to characters for what they did: a name on a pill of its own colours, and a few words about it. A character can hold many.

- `+achievements` shows the plaques you hold.
- `+achievements <player>` shows someone else's.
- `+achievements/list` lists every plaque on the game and how many hold each.
- `+achievements/view <plaque>` shows one plaque and who holds it.

A plaque is named by its number or its name. The start of a name will do when only one plaque starts that way.

Example:

```
> +achievements/view hero
+=========<  Hero of the Siege  >==========+
| Held the north gate through the night.   |
+==========================================+
Held by Ada and Bo.
```

Output: the plaque, its name in its colours, then who holds it.

## Featuring

You choose which of your plaques to feature. They come first in `+achievements`, and other parts of the game show them beside your name. The game sets how many, 3 unless it changes that.

- `+achievements/feature <plaque>` features one you hold, after the others.
- `+achievements/unfeature <plaque>` stops featuring it.

Only plaques you hold can be featured, and one taken back stops showing at once.

Example:

```
> +achievements/feature hero
[ACHIEVEMENTS] Done: You feature Hero of the Siege now.
```

Output: one line saying what you feature.

The website shows every plaque on the Achievements page, and a character's plaques at the bottom of their page, as pills in their colours. Point at one to read what it is for.
