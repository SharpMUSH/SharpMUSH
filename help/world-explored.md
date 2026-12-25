<!-- help-article
{
  "corpus": "help",
  "id": "world-explored",
  "lookup": "world explored",
  "since": "unreleased",
  "aliases": ["explored land", "fog of war", "map`explore"],
  "listedIn": ["@world"],
  "sections": [
    {"id": "setting", "heading": "Turning it on", "lookup": "world explored setting"},
    {"id": "hidden", "heading": "What stays hidden", "lookup": "world explored hidden"},
    {"id": "reveal", "heading": "Marking places as seen", "lookup": "@world reveal", "aliases": ["@world/reveal"]},
    {"id": "forget", "heading": "Marking places as not seen", "lookup": "@world forget", "aliases": ["@world/forget"]},
    {"id": "share", "heading": "Copying what a character has seen", "lookup": "@world share", "aliases": ["@world/share"]},
    {"id": "worldexplored", "heading": "worldexplored()", "lookup": "worldexplored()"}
  ]
}
-->
# World Explored

A world map can show each character only the places they have seen. The rest of the map stays blank for them, in the portal, in the [world functions] and in the pictures of [mapimage()].

- [world explored setting]: turn this on for a map
- [world explored hidden]: what a character is not told, and what everyone can still see
- [@world reveal]: mark places as seen, for one character or for everyone
- [@world forget]: mark places as not seen
- [@world share]: copy what one character has seen to others
- [worldexplored()]: check whether a character has seen a place, or how much of the map they have seen

In the portal, pick Edit map. The setting is in the map's settings, and the Explored land section marks places as seen or not seen.

::: seealso
- [@world]
- [world sight]
- [world realities]
:::

## Turning it on

`` &MAP`EXPLORE <map>=<number of places> ``

Shows each character only the places they have seen. The number, from 1 to 20, is how many places far a character can see. When a character arrives at a place or leaves it, every place they can see from there is marked as seen by them.

Terrain, walls and ground height block the view as in [world sight]. On a graph map, a character sees the places they can reach in that many moves.

Clear the attribute to show everyone the whole map again. The marks are kept.

```sharp
> &MAP`EXPLORE Vale=3
```

Set this on the map itself. The setting of a map around it does not apply. It can be different in one reality: see [world realities]. Each reality has its own marks.

## What stays hidden

For a place they have never seen, a character is not told its terrain, name, sides, data or room.

For a place they have seen but cannot see from where they are, the map shows its terrain and name as they are today. It does not show who is there.

Everyone can still see how large the map is and what its levels are called. Whoever may examine the map sees all of it, so softcode on an object that may examine the map does too.

## Marking places as seen

- `@world/reveal <map>=<character>[,<character> ...]`
- `@world/reveal <map>/<x>,<y>[,<z>][:<x2>,<y2>]=<character>[,<character> ...]`

Marks places as seen by the characters. Without places, marks every painted place of the map. With nothing after `=`, marks them as seen by everyone, including characters made later.

Needs control of the map, as [@world forget] and [@world share] do. To mark places in one reality, name it after the map, as in `Vale/umbra`.

```sharp
> @world/reveal Vale/0,0:8,2=Mira
> @world/reveal Vale/0,0
```

Output:
```
Marked 27 places on Vale as seen by Mira.
Marked 0,0,0 on Vale as seen by everyone.
```

## Marking places as not seen

- `@world/forget <map>[/<places>]=<character>[,<character> ...]`
- `@world/forget <map>[/<places>]`

The first form marks places as not seen by the characters. They see them again the next time they come near. The second form undoes [@world reveal] for everyone. Characters keep the places they have seen themselves.

```sharp
> @world/forget Vale/3,0:8,2=Mira
> @world/forget Vale
```

Output:
```
Marked 18 places on Vale as not seen by Mira.
Stopped showing all of Vale to everyone. Characters still see the places they have seen themselves.
```

## Copying what a character has seen

`@world/share <map>[/<places>]=<from>,<to>[,<to> ...]`

Marks every place the first character has seen as seen by the others too. Use it when someone hands over a chart. They keep the places they had seen before.

```sharp
> @world/share Vale=Mira,Tomas
```

Output: Marked the places Mira has seen on Vale as seen by Tomas.

## worldexplored()

- `worldexplored(<map>, <character>, <place>)`
- `worldexplored(<map>[, <character>[, <fields>[, <osep>]]])`

With a place, returns 1 if the character has seen it or can see it now, and 0 if not. The place is `<x> <y>` or `<x> <y> <z>`.

Without a place, tells how much of the map the character has seen. `<fields>` are:

- `count`: how many painted places they have seen. This is the default
- `total`: how many painted places the map has
- `percent`: the same as a percentage, rounded down

For several fields see [world output], and for `json` see [world json]. The character is you when left out. To ask about someone else, you must be able to examine the map. If the map shows everyone the whole map, every place counts as seen.

```sharp
> think worldexplored(Vale, *Mira, 1 1)/[worldexplored(Vale, *Mira, 5 1)]
> think worldexplored(Vale, *Mira, count total percent)
```

Output:
```
1/0
9|27|33
```
