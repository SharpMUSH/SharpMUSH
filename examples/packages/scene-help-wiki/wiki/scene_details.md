A scene's **details** say what it is about beyond its title and pitch: the verse it is set in, the
canon it draws on, a content warning, the era, anything its owner wants to note. They show on the
scene's card, at the top of its log and on its page in the portal, and you can list scenes by them.

- `+scene/set <detail>=<value>` — set one on your focused scene
- `+scene/set <id>/<detail>=<value>` — set one on a scene you own without focusing it
- `+scene/set <detail>=` — clear it
- `+scene/details` — the details this game lists, if any, and what goes in each

For example:

`+scene/set verse=Marvel`

Output: `[SCENE] Done: Scene 1: Verse is now Marvel.`

A detail is a word of letters, digits, `-` and `_`, starting with a letter, and can't be one of a
scene's own fields, such as `title` or `status`. Split several values with `|`:
`+scene/set canon=Marvel|X-Men`. Only the scene's owner, or staff, can set its details.

A game can list the details it uses, with a name and a hint for each, and some only take certain
values; `+scene/details` says which. The `scene-safety` package lists a content warning; see
`+help scene warning` when it is installed.

## Finding scenes by detail

Give a detail and a value after `+scene/list`, `+scene/old` or `+scene/mine`. Case does not
matter, and `*` matches anything:

- `+scene/old verse=Marvel` — finished scenes set in Marvel
- `+scene/old/2 canon=*Fate*` — the second page of finished scenes drawing on anything Fate

In softcode, `scene(<id>,verse)` reads a scene's verse, and `scene(<id>,details)` lists the
details it has.

## Listing details

Staff holding the `layout.admin` permission decide which details the game lists:

- `+scene/detail <detail>` — one detail in full
- `+scene/detail/add <detail>=<name>` — list a new one
- `+scene/detail/set <detail>/<field>=<value>` — one field:
  - `label` — its name
  - `hint` — one line saying what goes in it
  - `choices` — the values it allows, split by `|`; empty for any text
  - `many` — `yes` when a scene may give several values
  - `listed` — `yes` to show it beside the title in lists and on the portal's scene cards
  - `tone` — the theme colour its values show in, such as `warning`; empty for none
  - `order` — its place, lowest first
- `+scene/detail/remove <detail>` — stop listing it. Scenes keep their values

For example:

`+scene/detail/add era=Era`

Output: `[SCENE] Done: Added scene detail era. +scene/detail/set era/<field>=<value> changes it.`

Players may set details the game does not list unless staff turn the scene `open-details` setting off.

**See also:** [[scene pitch|help:scene.scene_pitch]] · [[scene types|help:scene.scene_types]]
