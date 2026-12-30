Wizards, and anyone holding the `softcode.achievements.admin` permission, make plaques and award them. The Achievements page on the website does all of this too.

## Making plaques

- `+achievements/create <name>=<description>` makes a plaque. It gets a number, which never changes.
- `+achievements/describe <plaque>=<description>` changes its description.
- `+achievements/rename <plaque>=<name>` renames it. Everyone holding it keeps it.
- `+achievements/destroy <plaque>` destroys it. One someone holds needs `+achievements/destroy <plaque>=yes`, and is taken from them.

A name is no longer than `+config achievements/name-length` allows, holds no `/`, `=`, `` ` `` or line break, and is not a number. Rename and destroy need the whole name or the number.

Example:

```
> +achievements/create Hero of the Siege=Held the north gate through the night.
[ACHIEVEMENTS] Done: Plaque 1, Hero of the Siege, is made. +achievements/award <player>=1 awards it.
```

Output: one line naming the new plaque and its number.

## How a plaque looks

- `+achievements/colour <plaque>=<text>/<background>` gives the pill its colours. Each is `#rrggbb` or a name such as `+gold`. Nothing after the `=` gives it the theme's colours.
- `+achievements/style <plaque>=<styles>` sets its style: any of `bold`, `italic` and `underline`. Nothing after the `=` is plain. A terminal shows bold and underline; the website shows all three.
- `+achievements/typeface <plaque>=<typeface>` sets its typeface on the website: `title` or `mono`, the theme's own title and monospace faces, which change with the theme, or `serif`, `sans` or `script`, the same in every theme. Nothing after the `=` gives it the theme's. A terminal keeps its own font.
- `+achievements/css <plaque>=<declarations>` is optional: CSS of its own for the pill on the website, such as `letter-spacing: 0.1em; border: 1px solid #c9a227`. Nothing after the `=` clears it.

The two colours go together, and they must be far enough apart in lightness to read: a contrast of 4.5:1 or more. Lightness is what every kind of colour vision sees, so a pair that passes reads for everyone, in every portal theme. The name is always written, so the colours never carry the meaning alone.

CSS is declarations only, each `property: value`, up to 500 characters. It cannot set colours or the face, which have their own commands, or move, hide or lay the pill over the page, and it cannot load anything. The command evaluates what you type, as every command does; the website's form keeps it as written.

Example:

```
> +achievements/colour hero=#f5e9c8/#1b3a5c
[ACHIEVEMENTS] Done:  Hero of the Siege  is #f5e9c8 on #1b3a5c now.
> +achievements/colour hero=#777777/#888888
[ACHIEVEMENTS] Warning: Those colours are too close to read: 1.3:1, and a plaque needs 4.5:1. Make one lighter or darker.
> +achievements/css hero=color: red
[ACHIEVEMENTS] Warning: A plaque's CSS cannot set color: colours come from /colour, where their contrast is checked, the face from /typeface, and the pill stays where it is drawn.
```

Output: one line saying how it looks now, or why the change will not do.

## Awarding

- `+achievements/award <player>=<plaque>` awards a plaque. They are told.
- `+achievements/award <player>=<plaque>/<citation>` says why. The citation shows under the plaque.
- `+achievements/revoke <player>=<plaque>` takes it back.

Example:

```
> +achievements/award Ada=hero/For holding the north gate
[ACHIEVEMENTS] Done: Ada holds Hero of the Siege now.
```

Output: one line for you, and Ada is told about the award.

An award names the plaque by a number that never changes, so renaming the plaque or the character keeps it. An award is kept on the character, in their `ACHIEVEMENT` attributes, with who gave it and why; only wizards can change those, so nobody can give themselves a plaque. The plaques themselves are kept on the Achievements Store, inside the Achievements object in the master room.

## Settings

`+config achievements` lists them and `+config achievements/<setting>=<value>` changes one:

- `featured`: how many plaques a character may feature. 3; 0 turns featuring off.
- `name-length`: the longest name of a plaque. 40.
- `text-length`: the longest description or citation. 1000.
