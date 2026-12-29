![Character directory logo](logo.webp)

# profile-handler

The read-only **character directory and profile API**, delivered as an
attach-mode package that **requires** [`http-handler`](../http-handler/).

Its routes are backtick children of `http-handler`'s `GET` verb:

- `GET /http/characters` → `` GET`CHARACTERS `` — JSON array of visible players,
  `{name, objid, created, category, image}` per row
- `GET /http/online` → `` GET`ONLINE `` — the connected subset, same row shape
- `GET /http/characters/views` → `` GET`CHARACTERS`VIEWS `` — the ways this reader can arrange
  the Characters page (see [Views of the Characters page](#views-of-the-characters-page))
- `GET /http/characters/view?key=theme` → `` GET`CHARACTERS`VIEW `` — one of those views
- `GET /http/profile?objid=#1:123` → `` GET`PROFILE `` — one character's public profile
- `GET /http/profile/schema` → `` GET`PROFILE`SCHEMA `` — the portal's field schema

Plus redefinable helpers (`` FUN`PROFILE`CHARACTERCATEGORY `` categorization, `` FUN`PROFILE`CHARACTERVISIBLE ``
visibility, …). Because it depends on `http-handler`, the package manager
installs the verbs first and blocks uninstalling `http-handler` while this is
present. Disable the directory/profile API independently by uninstalling just
`profile-handler` — the verb routers stay.

## Kept rows

Both list routes build each row through `` FUN`PROFILE`KEPTENTRY ``, which calls
`` FUN`PROFILE`ENTRY `` through `memo()` (`help memo()`). A route asked again
answers from the kept rows instead of building each one again: with 1,000
players, `/http/characters` makes 2 function calls a player instead of 32.

`memo()` drops a kept row when anything the row looked at changes: the
character's name, flags, roles or location, or an attribute the row read, such
as `IMAGE`.

If you redefine `` FUN`PROFILE`CHARACTERCATEGORY `` or a visibility rule:

- One that searches the game, such as `lsearch()`, or asks for the `CONNECTED`
  flag is not kept, and its rows are built on every request.
- One that reads the clock or connections, such as `conn()` or `idle()`, is
  refused by `memo()`, and every row reads `#-1 MEMO REFUSES NONDETERMINISTIC
  FUNCTIONS`. Make both routes call `` FUN`PROFILE`ENTRY `` instead.

### Kept lists

The finished answer of each list route is kept in the server's memory for
`` DATA`PROFILE`CACHEWINDOW `` seconds (30), with `@respond/cache`
(`help @respond cache`), and given to everyone who asks. A rename, a role, an
image made private, a login or logout, or a player turning DARK can show that
much later. With 0, each request builds its list.

### Large games

One queue entry cannot build a row for each of thousands of players: it runs
out of function calls or time, and everyone's commands wait for it. A game with
more than `` DATA`PROFILE`PARTSFROM `` players (500) has its directory built in
parts of `` DATA`PROFILE`PARTSIZE `` players (100), one queue entry each, so
commands run in between.

- The finished list is kept in `` CACHE`PROFILE`CHARACTERS `` on the handler,
  also across a restart. `GET /http/characters` answers it while the next one is
  built.
- A request starts the next build once the list is older than the window, or
  than ten times as long as it took to build if that is longer. Building it for
  10,000 players took 6 to 10 seconds on a test machine, so a list that people
  keep opening is built again every minute or two.
- Before the first list is finished, and when the last one is more than an hour
  old, the route answers `503` with `Retry-After: 2`. The portal waits and asks
  again.
- 10,000 players without pictures take about 1 MB. That needs the handler to be
  owned by a wizard, whose attributes may hold
  `max_wizard_attribute_value_length` bytes (2 MB by default).
- If a row is an error, or the list is too long to keep, the error is in
  `` CACHE`PROFILE`ERROR ``. The last list is still answered for up to an hour;
  after that the route answers `500` with the error.
- Above 5,000 players the rows are built without `memo()`, which does not hold
  that many at its default size.

## Images and colour (1.5)

Every row carries `image`, and a profile's `fields` carry `image`, `banner` and
`color` in the same `{value, visible}` shape as the rest. They are read, never
evaluated, from the seeded image attributes (`help IMAGE`) and the opt-in
`` PROFILE`COLOR ``:

| Key | Attribute | Blank means |
|---|---|---|
| `image` | `IMAGE` | the portal draws its letter avatar |
| `banner` | `` IMAGE`BANNER `` | the portal draws its hue gradient |
| `color` | `` PROFILE`COLOR `` | the portal's default name colour |

Only a `visual` image attribute is published (`` FUN`PROFILE`PICTURE ``): the routes are
unauthenticated and the handler is a wizard, so an `IMAGE` its owner made
private — set before the seeded flags existed, or with `@set me/IMAGE=!visual`
— reads as blank, and so does a visual `` IMAGE`BANNER `` under that private
`IMAGE`. The banner never falls back to `IMAGE`: the avatar and the banner are
separate pictures, and a character with no banner gets the hue gradient rather
than its avatar stretched across the page.

None of the three is declared in the schema: the page reads them directly, so a
character that has set nothing renders no blank rows. A player sets them with
`&IMAGE me=/assets/chars/tomas.jpg` and `` &PROFILE`COLOR me=#ffb454 ``; on a
game with the portal gallery, `IMAGE` / `` IMAGE`BANNER `` follow the gallery's
icon and banner entries instead.

## Filter points (1.3)

Another package changes the profile without editing these routes: it adds an
attribute named after itself below one of two filter points on the HTTP handler,
and uninstalling it takes the attribute away again. Each filter gets the JSON so
far as `%0` and returns the JSON to use instead; they run in name order through
`chain()`.

| Attribute | `%0` | Then |
|---|---|---|
| `` FILTER`PROFILE`SCHEMA`<NAME> `` | the schema | `%1` the character reading it, empty for a visitor |
| `` FILTER`PROFILE`DATA`<NAME> `` | the profile | `%1` the character, `%2` the character reading it |

A filter that adds a section to the schema adds the fields it names to the
profile too. [`finger-profile`](../finger-profile/) is one: it adds the
`+finger` fields. The schema the builder edits is
`` DATA`PROFILE`SCHEMA `` as it is stored, before any filter.

## Views of the Characters page

The portal's Characters page lists every character. A package can add a way to arrange them, such as
by theme or by group, by filling the `profile-handler/character-views` slot. The page then offers it
under "Show by" and as a filter. [`census-profile`](../census-profile/) is one.

A contribution is an attribute with one leaf:

| Attribute | Gets | Returns |
|---|---|---|
| `` CHARACTERS`<NAME> `` | `%0` the reader's objid, empty for a visitor | A JSON array of the views it offers them, each `{key, label, order}`, and `note`, the name of what a member's note is, such as `Rank`. `key` can't be `q`, `online`, `new`, `by` or `sort` |
| `` CHARACTERS`<NAME>`ENTRIES `` | `%0` a view's key, `%1` the reader | A JSON array of the view's cards |

A card is an object. Only `key`, `label` and `members` are needed:

| Field | What it is |
|---|---|
| `key` | Names the card in the page's address. An empty key is the card of characters with no value, shown last |
| `label` | The card's title |
| `members` | An array of `[objid, note]`, the note being something like a rank. `null` when the reader may not see who is in it |
| `heading` | The heading the card stands under |
| `parent` | The key of the card it is shown inside |
| `text` | A sentence or two about it |
| `picture` | The address of a picture |
| `page` | The title of a wiki page about it, such as `Lore:The Navy`, or `<page>#<heading>`. The card links to it, and shows its opening paragraph when `text` is empty, for readers who can read that page on the wiki |

Cards under headings keep the order they are returned in. Members are grouped by their note, in the order the notes first
appear. A character who isn't in `GET /http/characters` is left out.

Check what the reader may see with the objid the attribute is given. `%#` is the HTTP handler, a wizard.

```yaml
contributes:
  - slot: profile-handler/character-views
    object: views
    attribute: CHARACTERS`HOUSES

objects:
  - ref: views
    target: "{{$http_handler}}"
    attributes:
      CHARACTERS`HOUSES: |-
        lit([{"key":"house","label":"House","order":30}])
      CHARACTERS`HOUSES`ENTRIES: |-
        json(array,json(object,key,json(string,oak),label,json(string,House Oak),members,json(array,json(array,json(string,objid(#1)),json(string,Founder)))))
```

## A richer schema

The shipped schema declares only what every character has from the moment it is
created: its creation date and its objid. A schema field with no data behind it
still renders, as an empty row, so declaring full name, age or faction out of the
box would give every character a profile of blank labels. Those fields are a
game's choice. To adopt them, replace both the data route and the schema, or the portal renders labels with nothing behind
them.

Players fill the fields in with `` &PROFILE`FULLNAME me=Gandalf the Grey `` and the
like; `` FUN`PROFILE`FIELD `` reads `` PROFILE`<key> `` with `get()`, never `u()`.
Set `show_when_empty: false` on an element if you would rather an unfilled field
vanished than rendered blank.

The values, as a manifest that attaches to the http handler writes them (set them on the
handler in place of the shipped ones):

```yaml
objects:
  - ref: handler
    target: "{{$http_handler}}"
    attributes:
      DATA`TEMPLATE`GET`PROFILE: |-
        {"character":"","objid":"","dbref":"","fields":{"created":null,"objid":null,"image":null,"banner":null,"color":null,"fullname":null,"alias":null,"age":null,"concept":null,"faction":null,"description":null}}
      GET`PROFILE: |-
        @assert cand(isdbref(%q<form.objid>),hastype(%q<form.objid>,player))=@respond 404 NO SUCH CHARACTER; @respond/type application/json; think chain(lattr(me/FILTER`PROFILE`DATA`*),json_fill(v(DATA`TEMPLATE`GET`PROFILE),/character,name(%q<form.objid>),/objid,objid(%q<form.objid>),/dbref,num(%q<form.objid>),/fields/created,u(FUN`PROFILE`VALUE,ctime(%q<form.objid>)),/fields/objid,u(FUN`PROFILE`VALUE,objid(%q<form.objid>)),/fields/image,u(FUN`PROFILE`VALUE,u(FUN`PROFILE`PICTURE,%q<form.objid>,IMAGE)),/fields/banner,u(FUN`PROFILE`VALUE,u(FUN`PROFILE`PICTURE,%q<form.objid>,IMAGE`BANNER)),/fields/color,u(FUN`PROFILE`VALUE,u(FUN`PROFILE`COLOR,%q<form.objid>)),/fields/fullname,u(FUN`PROFILE`FIELD,%q<form.objid>,fullname),/fields/alias,u(FUN`PROFILE`FIELD,%q<form.objid>,alias),/fields/age,u(FUN`PROFILE`FIELD,%q<form.objid>,age),/fields/concept,u(FUN`PROFILE`FIELD,%q<form.objid>,concept),/fields/faction,u(FUN`PROFILE`FIELD,%q<form.objid>,faction),/fields/description,u(FUN`PROFILE`FIELD,%q<form.objid>,description)),objid(%q<form.objid>),%<viewer>)
      DATA`PROFILE`SCHEMA: |-
        {"kind":"view","schema_version":1,"pages":[{"key":"profile","order":1,"sections":[{"name":"Demographics","order":1,"elements":[{"kind":"field","key":"fullname","label":"Full Name","type":"text","visible_to":"public"},{"kind":"field","key":"alias","label":"Alias","type":"text","visible_to":"public"},{"kind":"field","key":"age","label":"Age","type":"text","visible_to":"public"},{"kind":"field","key":"concept","label":"Concept","type":"text","visible_to":"public"}]},{"name":"Status","order":2,"elements":[{"kind":"field","key":"faction","label":"Faction","type":"text","visible_to":"public"}]},{"name":"Description","order":3,"elements":[{"kind":"field","key":"description","label":"Description","type":"mstring","visible_to":"public"}]}]}]}
```

The admin portal's profile page resets both to the shipped ones.
