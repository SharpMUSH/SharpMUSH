<!-- help-article
{
  "corpus": "help",
  "id": "id-sets",
  "lookup": "id sets",
  "since": "unreleased",
  "aliases": ["id set"],
  "sections": [
    {"id": "command", "heading": "@ids", "lookup": "@ids", "since": "unreleased", "aliases": ["@ids/add", "@ids/remove", "@ids/owner", "@ids/quiet"]},
    {"id": "ids", "heading": "ids()", "lookup": "ids()", "since": "unreleased", "aliases": []},
    {"id": "idscan", "heading": "idscan()", "lookup": "idscan()", "since": "unreleased", "aliases": []},
    {"id": "writing", "heading": "Writing ids", "lookup": "id syntax", "aliases": []},
    {"id": "places", "heading": "Places such as x/y/z", "lookup": "id places", "aliases": []},
    {"id": "output", "heading": "What comes back", "lookup": "id output", "aliases": []},
    {"id": "access", "heading": "Who controls a set", "lookup": "id set access", "aliases": []},
    {"id": "errors", "heading": "Limits and errors", "lookup": "id set errors", "aliases": []},
    {"id": "examples", "heading": "Examples", "lookup": "id set examples", "aliases": []}
  ]
}
-->
# Id Sets

An id set is a named set of whole numbers, or of places such as x/y/z, kept on an object. It answers questions such as "has Mira read this post" and "which of these places have they seen", and stays small and quick with a great many ids in it.

An object can have any number of sets. They are not attributes, so they do not count against attribute limits and `@decompile` does not show them. A set goes with its object when that is destroyed. Copies made with [@clone] have none, and children do not inherit them.

- [@ids]: makes, changes and shows sets
- [ids()]: reads one set
- [idscan()]: compares sets
- [id syntax]: ranges, `all` and more
- [id places]: places in two to six dimensions
- [id output]: ranges, a list, a count, the first or the last
- [id set access]
- [id set errors]
- [id set examples]

## @ids

`@ids <object>`

`@ids[/add | /remove][/quiet] <object>/<set>[=<ids>]`

`@ids/owner[/quiet] <object>/<set>[=<owner>]`

`@ids` with an object lists its sets, and with a set shows what is in it. A set begins with the first ids put in it, and is gone when the last one is taken out.

- `@ids <object>/<set>=<ids>`: the set holds these ids and no others. Nothing after the `=` empties it
- `/add`: puts ids in. Those already there stay
- `/remove`: takes ids out. `all` takes out every one
- `/owner`: gives the set to another object, or shows whose it is. See [id set access]
- `/quiet`: does not say what changed

A set's name is any word without a space or a slash. Capitals make no difference. See [id syntax] for `<ids>`.

```sharp
> @ids/add me/seen=1 2 4 5
> @ids/remove me/seen=2
> @ids me/seen
```

Output:
```
Mira/SEEN - 4 added.
Mira/SEEN - 1 removed.
Mira/SEEN (3): 1 4:5
```

## ids()

`ids(<object>)`

`ids(<object>/<set>[, <ids>[, <output>]])`

With an object, returns the names of its sets that you control.

With a set, returns the ids in it. `<ids>` narrows that to the ones asked for; left out or empty, it is every one. `<output>` is one of the forms in [id output].

```sharp
> think ids(me)
> think ids(me/seen)
> think ids(me/seen, 1:4)
> think ids(me/seen, 5, count)
```

Output:
```
SEEN
1 4:5
1 4
1
```

## idscan()

`idscan(<sets>, with|without, <sets>[, <ids>[, <output>]])`

Returns the ids in any of the first sets that are also in any of the second (`with`), or that are in none of them (`without`). Each list of sets is `<object>/<set>`, with spaces between, so name an object whose name has a space by its dbref. A set nobody made is an empty one.

`<ids>` and `<output>` are as for [ids()]. An empty `<ids>` is every id in the first sets.

```sharp
> think idscan(News/posts, without, me/seen)
> think idscan(News/posts Trade/posts, without, me/seen, , count)
> think idscan(News/posts, with, me/seen, 2075:)
```

Output:
```
2080 2090
3
2075 2081
```

## Writing ids

Ids are whole numbers from 0 up. Give one or several, with spaces between:

- `5`: one id
- `1:5`: 1 to 5, both included
- `5:`: 5 and everything after it
- `:5`: everything up to 5
- `70~5`: 70 and the five on either side, so `65:75`
- `all`: every id, and every place

The order does not matter, and naming an id twice is the same as once. Only ids that are in a set are ever returned, so `all` and `5:` never list ids that nobody put there.

## Places such as x/y/z

A place is two to six numbers with `/` between, such as `70/37/0`. Each number takes any form in [id syntax] except `all`, which is `:` here, so a range on each side makes a box, and no sums are needed to turn a place into an id:

- `70/37/0`: one place
- `60:80/30:40/0`: a box, 21 wide and 11 high, on level 0
- `70~10/37~8/0`: what is around 70/37/0, ten either way and eight up and down
- `:/:/0`: everything on level 0

Numbers may be negative. A place with fewer numbers can use larger ones:

| Numbers | Smallest       | Largest        |
|---------|----------------|----------------|
| 2       | -1073741824    | 1073741823     |
| 3       | -1048576       | 1048575        |
| 4       | -16384         | 16383          |
| 5       | -2048          | 2047           |
| 6       | -512           | 511            |

Ids, x/y places and x/y/z places never match each other, though one set can hold them all. Put the numbers that change most first, as x and y are: places close together on those take the least room.

## What comes back

`<output>` for [ids()] and [idscan()] is one of:

- `ranges` (the default): the ids in order, runs as `<first>:<last>`, then places as boxes. [@ids] and both functions read this form back
- `list`: every id or place on its own
- `count`: how many there are
- `first`: the first one. For places, the lowest level, then the lowest y, then the lowest x
- `last`: the last one

Nothing found is an empty string, and a `count` of 0.

```sharp
> @ids/quiet me/walked=10~1/20~1/0 12/21/0
> think ids(me/walked)
> think ids(me/walked, :/19/0, list)
> think ids(me/walked, 12/21/0, count)
```

Output:
```
9:11/19:20/0 9:12/21/0
9/19/0 10/19/0 11/19/0
1
```

## Who controls a set

A set belongs to an object, and whoever controls that object may read and change the set. Nobody else may do either. Attributes, their flags and their locks have no say in it, even one with the same name. While `protection_flags` is on, the sets of an object set NOMODIFY can be read but not changed.

A set belongs to the object it is on until it is given to another with `@ids/owner`. You need control of the set and of the object it goes to. Nothing after the `=` gives it back. It stays given when it is emptied, and goes back to the object it is on if its owner is destroyed.

Give a player's set to the object whose softcode keeps it, and that softcode can read and change it while the player cannot:

```sharp
> @ids/owner *Mira/board-seen=News
> @ids/owner *Mira/board-seen
```

Output:
```
Mira/BOARD-SEEN - Belongs to News now.
Mira/BOARD-SEEN belongs to News.
```

To let others see what is in a set, have softcode on its owner answer for it.

A character's sets are on that character. For one set across all of an account's characters, name [account()] as the object.

## Limits and errors

One command can put in at most 1,048,576 ids or places, so `/add` does not take `all` or `5:`. A set can hold any number, and `/remove` takes out any number. A set's name is at most 256 bytes: 256 plain letters, or fewer with accents. The functions write at most 10,000 ranges, boxes or listed ids; ask for part of the set, or for `count`, when there are more.

- `#-1 INVALID IDS`: ids that are not as in [id syntax], such as `5:1`
- `#-1 INVALID OUTPUT`: an output that is not in [id output]
- `#-1 CHOOSE ONE OPERATION`: more than one of `/add`, `/remove` and `/owner`
- `#-1 INVALID SET NAME`: no set named, or a name a set cannot have
- `#-1 USE WITH OR WITHOUT`: another word as the second argument of [idscan()]
- `#-1 TOO MANY IDS`: more put in at once than the limit
- `#-1 TOO MANY RESULTS`: more to write than the limit
- `#-1 PERMISSION DENIED`: a set you do not control, or an owner you do not control

[memo()] does not notice a set changing, so give it what changes, such as a `count`, as an argument.

## Examples

A board keeps the ids of its posts, and each player the ids they have read. A new post, a deleted one and a read one:

```sharp
> @ids/add News/posts=2091
> @ids/remove News/posts=2080
> @ids/add me/seen=2090
> think Unread: [idscan(News/posts, without, me/seen, , count)], first [idscan(News/posts, without, me/seen, , first)]
```

Output:
```
News/POSTS - 1 added.
News/POSTS - 1 removed.
Mira/SEEN - 1 added.
Unread: 1, first 2091
```

A map marks what each explorer has seen, and draws only that. The first line runs as they arrive, the second gives the part of the view they know:

```sharp
> @ids/add/quiet me/wilds=70~2/37~1/0
> think ids(me/wilds, 72~10/37~8/0)
```

Output: 68:72/36:38/0

::: seealso
- [setdiff()]
- [setinter()]
- [memo()]
- [account()]
:::
