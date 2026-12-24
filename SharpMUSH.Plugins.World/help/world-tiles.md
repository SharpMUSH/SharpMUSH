<!-- help-article
{
  "corpus": "help",
  "id": "world-tiles",
  "lookup": "world tiles",
  "aliases": ["tile pictures", "tile maps", "map`tiles"],
  "listedIn": ["@world"],
  "sections": [
    {"id": "example", "heading": "A small island", "lookup": "world tiles example", "aliases": ["map`seed"]},
    {"id": "types", "heading": "Terrain types", "lookup": "world tile types"},
    {"id": "palettes", "heading": "Palettes", "lookup": "world palettes", "aliases": ["map`palette"]},
    {"id": "own-palettes", "heading": "Your own palettes", "lookup": "world own palettes", "aliases": ["map`palettes"]},
    {"id": "colours", "heading": "Single colours", "lookup": "world palette colours"},
    {"id": "light", "heading": "Light", "lookup": "world light"},
    {"id": "views", "heading": "3D and 2.5D", "lookup": "world tiles 3d", "aliases": ["world 3d", "2.5d"]},
    {"id": "sets", "heading": "Kinds of tile set", "lookup": "world tile sets"}
  ]
}
-->
# World Tiles

A tile set draws the painted places of a square or hex map as pictures on the portal's World map: moving water, coasts, forests, mountains, roads and towns. Text clients see the map without them.

Install a tile map package from the portal's Packages page, then name its set on the map in `` MAP`TILES ``, as `<package>/<set>`. A map without one takes that of the map it is in; `none` draws it plain.

```sharp
> &MAP`TILES Wilds=tiles-overworld/overworld
```

Output: ``Wilds/MAP`TILES - Set.``

In the portal, open the map, pick Edit map, then Map settings. It shows each choice on the map before it is applied.

- [world tiles example]: a small island from nothing
- [world tile types]: which picture a terrain type gets
- [world palettes]: seasons, night, and palettes chosen by softcode
- [world own palettes]: colours of your own
- [world light]: glow, clouds, mist and blur
- [world tiles 3d]: the same pictures in the 3D view
- [world tile sets]: pixel and smooth sets, and making one

## A small island

```sharp
> @create Isle
> @world/create Isle
> @world/paint Isle/0,0:23,15=water
> @world/paint Isle/3,3:20,12=grass
> @world/paint Isle/5,8:9,11=forest
> @world/paint Isle/14,8:18,11=mountain
> @world/paint Isle/8,4:10,6=village
> &MAP`TILES Isle=tiles-overworld/overworld
> &MAP`SEED Isle=41
```

Output: ``Isle/MAP`SEED - Set.``

Paint the lowest ground first and the rest over it. The set draws the coast, the edges and the shadows by itself.

`` MAP`SEED `` is a number that decides where single trees, houses and flowers stand. The same number always gives the same picture; another one moves them, on the same land.

## Terrain types

Each set lists the terrain types it draws, such as `water`, `sea` and `river` for its water. For a type the set does not know, name one that it does in `` MAP`LEGEND`<type>`TILE ``. A type it cannot draw stays plain.

```sharp
> @world/paint Isle/16,4:18,6=orchard
> &MAP`LEGEND`ORCHARD`TILE Isle=forest
```

Output:
```
Painted 9 places as orchard.
Isle/MAP`LEGEND`ORCHARD`TILE - Set.
```

## Palettes

A palette shows the same pictures in other colours. Each set brings some, such as `autumn` and `night`. `` MAP`PALETTE `` holds the name of the one to use; empty is the set's own colours.

It is evaluated for each player who looks, who is `%#`, as the map. It can follow the hour, the season, or what a player is.

```sharp
> &MAP`PALETTE Isle=night
> &MAP`PALETTE Isle=if(or(lt(timefmt($H),6),gte(timefmt($H),20)),night)
> &MAP`PALETTE Isle=if(hasflag(%#,BLIND),night,autumn)
```

Output: ``Isle/MAP`PALETTE - Set.``

A name that the set and the map do not have shows the set's own colours. Open maps ask again every minute.

## Your own palettes

A map can define palettes of its own. The portal's Map settings has sliders and colour pickers for them, under Your own colours. Each is kept in `` MAP`PALETTES`<name> `` as a JSON object, so softcode can write one too. A map inside another may use the palettes of the map around it.

- `name`: what the menu calls it
- `from`: the set's palette it starts from; left out, the set's own colours
- `brightness`, `contrast`, `saturation`: -100 to 100
- `hue`: turns every hue, -180 to 180
- `shadows`, `highlights`: colours that dark and light parts lean to, such as `"#2a1a4a"`
- `strength`: how far they lean, 0 to 100; 50 when left out
- `swap` and `only`: single colours, see [world palette colours]
- `light`: see [world light]

```sharp
> &MAP`PALETTES`BLOOD-MOON Isle={"name":"Blood Moon","from":"night","shadows":"#3a0a1a","highlights":"#ff8a6a","strength":60}
> &MAP`PALETTE Isle=blood-moon
```

Output:
```
Isle/MAP`PALETTES`BLOOD-MOON - Set.
Isle/MAP`PALETTE - Set.
```

A palette with a mistake in it is not used. Map settings says what is wrong with it.

## Single colours

Two parts of a palette of your own change colours one by one. They are for pixel sets; a smooth set passes them over.

- `swap`: colours of the palette it starts from, and what each becomes. Its shadow follows, and nothing else changes it.
- `only`: a list of at most 256 colours. Every colour on the map becomes the nearest of them.

```sharp
> &MAP`PALETTES`HANDHELD Isle={"name":"Handheld","only":["#0f380f","#306230","#8bac0f","#9bbc0f"]}
> &MAP`PALETTES`TEAL-SEA Isle={"swap":{"#397bd6":"#2a7a78","#295abd":"#1d5c62"}}
```

Output:
```
Isle/MAP`PALETTES`HANDHELD - Set.
Isle/MAP`PALETTES`TEAL-SEA - Set.
```

Map settings lists the colours of each ground under Change single colours.

## Light

The `light` of a palette adds light over the pictures. Each part is 0, for none, to 100.

- `glow`: lamps, lit windows and other bright spots shine past their edges
- `clouds`: shadows of clouds drift over the land
- `mist`: mist drifts over the land
- `blur`: what is nearest and furthest is out of focus, in the 2.5D view only

A palette with no `light` has that of the palette it starts from. A set may have some of its own.

```sharp
> &MAP`PALETTES`FOGGY Isle={"from":"night","light":{"glow":70,"mist":60,"blur":40}}
```

Output: ``Isle/MAP`PALETTES`FOGGY - Set.``

Clouds and mist stand still for a player who has Reduce motion on, as water and trees do.

## 3D and 2.5D

The World map's 3D view draws the same tile pictures: the ground lies flat, and trees, houses and mountains stand up on it. Palettes and light work there too.

- Tile pictures: turns the pictures on and off.
- 2.5D: looks from the south at a fixed slant, as console role-playing games do. Dragging moves the map, and higher levels are hidden.

There is nothing to set on the map. The buttons are each viewer's own.

## Kinds of tile set

A pixel set has small tiles and few colours, with hard edges. A smooth set has full-colour painted pictures, and its grounds blend into each other. Both draw square and hex maps, and are chosen the same way. A tile is 16 to 128 pixels wide, as the set says; larger ones are for maps seen close up. The portal loads smaller pictures when the map is zoomed out.

A set is a package of `kind: tile_map`: PNG or WebP pictures, and a `package.yaml` that says which terrain types each one draws. The package format reference in the SharpMUSH docs lists every key.
