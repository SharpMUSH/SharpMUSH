![Info files and journals logo](logo.webp)

# Info files and journals

`+info` keeps files about a character that anyone can read, such as a background or a list of contacts.
`+pinfo` keeps private ones that only the character and staff read, and each character has a journal whose
entries can be shared.

![An info file read with `+info Ashe/Background`](shots/info.webp)

*An info file read with `+info Ashe/Background`.*

## Commands

- `+info` lists your files; `+info <player>` lists someone else's, and `+info <player>/<file>` reads one.
- `+info <file>=<text>` saves a file, and `+info/write <file>` writes a long one a line at a time.
- `+info/summary <file>=<text>` says in a line what a file is about, and the list shows it.
- `+info/order <file>=<number>` and `+info/reorder <file>|<file>` choose the order of the list.
- `+info/all <player>` reads every file at once.
- `+info/rename` and `+info/delete` tidy them up. `+pinfo` takes the same switches.
- Staff keep a file from being changed with `+info/lock <player>/<file>`, or all of them with `+info/lockall <player>`.

## More kinds of file

`+info` and `+pinfo` are two kinds of file. A game can have more, each with a command of its own, such as
`+spell` for a character's spells. They work as `+info` files do: every switch, the locks, the pages and the
settings are the same.

### In the game

With `info-config` installed, staff add a kind in the `kinds` table of `+config info`. This one keeps spells,
gives each a rank that staff set with `+spell/value`, and leaves them to staff once the character is approved:

```
+config/add info/kinds/spell=Spells
+config info/kinds/spell/noun=spell
+config info/kinds/spell/value=Rank
+config info/kinds/spell/approval=lock
```

The entry's name is the command word. The other fields are `aliases` (more words for the same files),
`private` (only the character and staff read them) and `order`. `+config/remove info/kinds/spell` takes the
command away and leaves the files on the characters, so a kind added again under that name has them back.

### In a package

A package fills the `info/kinds` slot and adds the command. This is the same kind of file:

```yaml
format: "1.28"
package: spells
title: "Spells"
version: 1.0.0
depends:
  - package: info
    version: ">=1.9"
contributes:
  - slot: info/kinds
    object: info_files
    attribute: KIND`SPELLS
commands:
  - name: "+spell"
    object: info_files
    attribute: CMD`SPELL
objects:
  - ref: info_files
    target: "{{info/info}}"
    attributes:
      KIND`SPELLS: |-
        Files that describe spells.
      KIND`SPELLS`SPELL: |-
        Spells
      KIND`SPELLS`SPELL`NOUN: |-
        spell
      KIND`SPELLS`SPELL`VALUE: |-
        Rank
      KIND`SPELLS`SPELL`APPROVAL: |-
        lock
      CMD`SPELL:
        value: |-
          $(?is)^\+spell(/\S*)?(?\: +(.*))?$:@include/args %!/API`COMMAND=word,spell,switches,%1,argument,%2
        flags: [regexp, cmdsyntax]
```

One package can add several kinds, a branch each. The branch is named for the word passed to ``API`COMMAND``,
its value is the title of the list, and its leaves are:

- `NOUN`: what one file is called in messages. `file` when left out.
- `PRIVATE`: `1` when only the character and staff read the files.
- `APPROVAL`: `lock` leaves the files to staff once the character is approved, and `open` never does. Left
  out, the `approval-lock` setting decides.
- `VALUE`: the heading of a whole number staff give each file. Left out, the files have none.
- `ORDER`: a number that puts the kinds in order for ``API`KINDS``.
- `ON`: what holds the files when that is not a character, in a word, such as `theme` or `room`. Three leaves
  under it hold code. `FIND` gets the name a player typed, or nothing for their own, and the player, and returns
  `<objid>/<attribute>`: the object that holds the files and the attribute they go under, or nothing. `NAME` and
  `MAY` get that and return its name, and `1` when the player (`%1`) may change the files. Approval locks no
  such file.

Code on an object of level `admin` reads the files with `u()`. Each answers for the player who ran the
command, so a private file is only there for its owner and staff:

- ``API`KINDS``: the words of the added kinds, in order. ``API`TITLE`` with a word gives its title.
- ``API`FILES`` with a word and a character, or what holds the files: the ids of the files, in the order of the list.
- ``API`FIND`` with a word, a character and a typed name: the id of that file.
- ``API`LEAF`` with a word, a character, an id and `NAME`, `TEXT`, `SUMMARY`, `VALUE`, `ORDER`, `SET`, `BY` or
  `LOCKED`: what the file holds. The text is never evaluated.
- ``API`SHOWN`` with a text: the text as a file shows it.

## Add-ons

- `info-config`
- `info-help`
