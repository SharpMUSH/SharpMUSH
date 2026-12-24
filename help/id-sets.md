<!-- help-article
{
  "corpus": "help",
  "id": "id-sets",
  "lookup": "id sets",
  "since": "unreleased",
  "aliases": ["id set"],
  "sections": [
    {"id": "command", "heading": "@ids", "lookup": "@ids", "since": "unreleased", "aliases": ["@ids/add", "@ids/remove", "@ids/quiet"]},
    {"id": "define", "heading": "Defining a set", "lookup": "@ids/define", "since": "unreleased", "aliases": ["@ids/undefine", "@ids/list"]},
    {"id": "ids", "heading": "ids()", "lookup": "ids()", "since": "unreleased", "aliases": []},
    {"id": "idscan", "heading": "idscan()", "lookup": "idscan()", "since": "unreleased", "aliases": []},
    {"id": "writing", "heading": "Writing ids", "lookup": "id syntax", "aliases": []},
    {"id": "places", "heading": "Places such as x/y/z", "lookup": "id places", "aliases": []},
    {"id": "output", "heading": "What comes back", "lookup": "id output", "aliases": []},
    {"id": "access", "heading": "Who may use a set", "lookup": "id set access", "aliases": ["ids.admin"]},
    {"id": "errors", "heading": "Limits and errors", "lookup": "id set errors", "aliases": []},
    {"id": "examples", "heading": "Examples", "lookup": "id set examples", "aliases": []}
  ]
}
-->
# Id Sets

An id set is a list of numbers stored on an object under a name. The numbers can be post numbers, or places such as x/y/z. Use one to remember which posts a player has read, or which places on a map they have seen. A set can hold millions of ids and still be fast to read.

Id sets are for softcode, not for players. A wizard defines a set and names the object that owns it, such as a bulletin board. The owner's softcode can then use that set on any player.

An object can have any number of sets. They are not attributes: they do not count against attribute limits, and `@decompile` does not show them. Destroying an object deletes its sets. [@clone] does not copy them, and children do not inherit them.

- [@ids/define]: define a set before you use it
- [@ids]: show and change sets
- [ids()]: read a set in softcode
- [idscan()]: compare sets in softcode
- [id syntax]: how to write ids, ranges and `all`
- [id places]: places in two to six dimensions
- [id output]: get ranges, a list, a count, the first or the last
- [id set access]: who may use a set
- [id set errors]
- [id set examples]

## @ids

`@ids <object>[/<set>]`

`@ids[/quiet] <object>/<set>=<ids>`

`@ids/add[/quiet] <object>/<set>=<ids>`

`@ids/remove[/quiet] <object>/<set>=<ids>`

`@ids <object>` lists the object's sets. `@ids <object>/<set>` shows the ids in one set.

- `/add`: adds ids to the set
- `/remove`: removes ids from the set. `all` removes every id
- `=<ids>` with no switch: replaces everything in the set with these ids. With nothing after the `=`, it empties the set
- `/quiet`: does not tell you how many ids changed. You still see errors

A set must be defined first: see [@ids/define]. You can only use sets whose owner you control: see [id set access]. For how to write `<ids>`, see [id syntax].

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

## Defining a set

`@ids/define[/quiet] <set>=<owner>`

`@ids/undefine[/quiet] <set>`

`@ids/list`

Define each set once, and give it an owner. The definition covers the whole game: the owner's softcode can then use a set of that name on any object or player.

- `/define`: defines a set. If it is already defined, this changes its owner and keeps the ids
- `/undefine`: deletes the definition, and deletes that set from every object
- `/list`: lists the defined sets whose owner you control
- `/quiet`: does not confirm the change. You still see errors

To define or undefine a set you need the `ids.admin` permission, which wizards have, and control of the owner. A set's name cannot contain spaces or slashes. Upper and lower case are the same.

```sharp
> @ids/define board_seen=News
> @ids/define board_posts=News
```

Output:
```
Id set BOARD_SEEN is owned by News(#12T).
Id set BOARD_POSTS is owned by News(#12T).
```

## ids()

`ids(<object>)`

`ids(<object>/<set>[, <ids>[, <output>]])`

`ids(<object>)` returns the names of the object's sets that you can read.

`ids(<object>/<set>)` returns the ids in a set. Give `<ids>` to get only those of them that are in the set: `ids(me/seen, 5, count)` is 1 if 5 is in it and 0 if not. `<output>` chooses the format: see [id output].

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

Compares sets.

- `with`: returns the ids in the first sets that are also in the second sets
- `without`: returns the ids in the first sets that are not in the second sets

Write each set as `<object>/<set>`. To give several, put spaces between them; the ids of all of them are combined. If an object's name has a space in it, use its dbref.

`<ids>` and `<output>` work as in [ids()]. Leave `<ids>` empty to compare everything.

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
- `5:`: 5 and up
- `:5`: everything up to 5
- `70~5`: 5 either side of 70, the same as `65:75`
- `all`: every id and every place

Order and repeats do not matter. When you read a set, you only get ids that are in it, so `all` and `5:` are safe to use there.

## Places such as x/y/z

A place is two to six numbers separated by `/`, such as `70/37/0`. Each number can be a range from [id syntax]. Use `:` instead of `all` for any value:

- `70/37/0`: one place
- `60:80/30:40/0`: a box, 21 wide and 11 high, on level 0
- `70~10/37~8/0`: a box around 70/37/0, 10 to each side and 8 up and down
- `:/:/0`: everything on level 0

Numbers can be negative. The limits depend on how many numbers a place has:

| Numbers | Smallest       | Largest        |
|---------|----------------|----------------|
| 2       | -1073741824    | 1073741823     |
| 3       | -1048576       | 1048575        |
| 4       | -16384         | 16383          |
| 5       | -2048          | 2047           |
| 6       | -512           | 511            |

One set can hold ids, x/y places and x/y/z places together, but they never match each other: `70/37` is not `70/37/0`. Put x and y first. Places that are close together on the first two numbers take the least space.

## What comes back

`<output>` for [ids()] and [idscan()] is one of:

- `ranges` (the default): ids in order with ranges as `<first>:<last>`, then places as boxes. You can pass this to [@ids], [ids()] and [idscan()] as `<ids>`
- `list`: every id or place, one by one
- `count`: how many there are
- `first`: the lowest one. For places: the lowest level, then the lowest y, then the lowest x
- `last`: the highest one, in the same order

If nothing is found, you get an empty string, or 0 for `count`.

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

## Who may use a set

You can read and change a set if you control its owner. That applies wherever the set is stored, on any object or player. Nobody else can use it: controlling a character does not let you see or change the sets on it. [@feed] uses the same rule.

For example, a board that owns `board_seen` can mark posts as read on every player, and does not need to be a wizard. To show players what is in a set, write softcode on the owner that tells them.

Objects with the same owner control each other (see [controls()]), so they can use each other's sets. If two objects should not share, give them different owners.

- If the set's owner is destroyed, nobody can use the set until it is defined again. The ids are kept
- If the set's owner is set NOMODIFY and `protection_flags` is on, its sets can be read but not changed
- To let someone who is not a wizard define sets, allow `ids.admin` on one of their roles ([@role]). They can still only name owners they control

A set on a character belongs to that character only. For one set shared by all of an account's characters, use [account()] as the object.

## Limits and errors

- A set can hold any number of ids
- One command can add at most 1,048,576 ids or places, so `/add` refuses `all` and `5:`. `/remove` has no limit
- [ids()] and [idscan()] return at most 10,000 ranges, boxes or ids. For a bigger set, ask for part of it or for `count`
- `@ids <object>/<set>` shows the first 200 ranges or boxes
- A set's name can be 256 bytes long, which is 256 plain letters

Errors:

- `#-1 INVALID IDS`: the ids are not written as in [id syntax], such as `5:1`
- `#-1 INVALID OUTPUT`: the output is not one in [id output]
- `#-1 CHOOSE ONE OPERATION`: you used two of `/add`, `/remove`, `/define`, `/undefine` and `/list` together
- `#-1 INVALID SET NAME`: the set's name is missing or not allowed
- `#-1 NO SUCH SET`: the set is not defined
- `#-1 USE WITH OR WITHOUT`: the second argument of [idscan()] is neither `with` nor `without`
- `#-1 TOO MANY IDS`: you tried to add more than the limit
- `#-1 TOO MANY RESULTS`: the result is over the limit
- `#-1 PERMISSION DENIED: NOT CONTROLLED`: you do not control the set's owner
- `#-1 PERMISSION DENIED: NEEDS IDS.ADMIN`: you need `ids.admin` to define a set, or the set's owner no longer exists

[memo()] does not refresh when a set changes. Do not use it on softcode that reads a set, unless you also pass it the set's ids as an argument.

## Examples

These examples use the sets `posts`, `seen` and `wilds`. They are already defined, and you control their owners.

A board stores its post numbers in `posts`, and each player has the ones they have read in `seen`. This adds a post, deletes one, marks one as read and counts what is unread:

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

A map records the places each player has seen in `wilds`. The first line marks the places around the player when they arrive. The second returns the places in view that they have seen:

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
