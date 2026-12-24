![Historical Tiles logo](logo.webp)

# Historical Tiles

A classical coast, an industrial city and a front line, for painted World maps. It comes with the World map package.

To use a set, open a painted map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-historical/middle-sea
```

A terrain type of your own is drawn as one of a set's grounds when the map's legend says so:

```
&MAP`LEGEND`SHRINE`TILE Westmarch=<ground>
```

A type the set does not know stays plain.

## Middle Sea

White houses, temples, vineyards, olive trees and harbours on a warm coast.

![White houses, temples, vineyards, olive trees and harbours on a warm coast.](shots/middle-sea.webp)

Palettes: Night, Dusk, Otherworld.

For a sky effect: Gulls.

Four places in a square are drawn as one large picture for: `temple`, `arena`.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | forest, wood, woods |
| `vineyard` | vineyard, farm, farmland, orchard |
| `cypress` | cypress, grove, sacred |
| `ruins` | ruins, ruin |
| `village` | village, hamlet, settlement |
| `rock` | mountain, mountains, rock, peak |
| `paving` | plaza, square, paving, forum, agora |
| `city` | city, town, street, market |
| `temple` | temple, shrine, church, oracle |
| `arena` | arena, theatre, stadium |
| `harbour` | harbour, port, ship |
| `road` | road, path, trail |
| `lane` | road, path, trail |
| `bridge` | road, path, trail |

## Steamworks

Brick streets, factories, chimneys, railways and airships.

![Brick streets, factories, chimneys, railways and airships.](shots/steamworks.webp)

Palettes: Night, Smog, Otherworld.

For a sky effect: Airships.

Four places in a square are drawn as one large picture for: `station`.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | forest, wood, woods |
| `village` | village, hamlet, settlement |
| `rock` | mountain, mountains, rock, peak |
| `paving` | plaza, square, paving, street, market |
| `city` | city, town, houses, slum |
| `works` | factory, works, industry, foundry, mill, gasworks |
| `clock` | clock, tower, hall, palace |
| `station` | station, terminus, depot |
| `rail` | rail, railway, tracks, train |
| `road` | road, path, trail |
| `track` | road, path, trail |
| `bridge` | road, path, trail |

## Front Line

Trenches, wire, craters, ruined towns and camps.

![Trenches, wire, craters, ruined towns and camps.](shots/front-line.webp)

Palettes: Night, Newsreel, Otherworld.

For a sky effect: Planes.

Four places in a square are drawn as one large picture for: `hangar`.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | forest, wood, woods |
| `field` | farm, farmland, wheat, crops |
| `mud` | mud, no-mans-land, battlefield, wasteland |
| `wire` | wire, barricade |
| `crater` | crater, craters |
| `tanks` | tank, tanks, armour |
| `bunker` | bunker, pillbox, fort, base |
| `gun` | gun, battery, flak, artillery |
| `camp` | camp, tents, headquarters |
| `ruins` | ruins, ruin, rubble |
| `village` | village, town, city, hamlet, settlement |
| `rock` | mountain, mountains, rock, peak |
| `airfield` | airfield, runway, plaza, square, paving, street |
| `parked` | plane, planes, aircraft |
| `hangar` | hangar, warehouse, depot |
| `trench` | trench, trenches, dugout |
| `road` | road, path, trail |
| `bridge` | road, path, trail |

## Light, weather and air

The package adds these to the kinds of effect in a map's settings, for any map, painted with these sets or others:

| Kind | What it shows |
|---|---|
| Smog | Brown air and soot over chimneys. |
| Barrage | Flashes on the horizon, smoke, and sparks on the wind. |

In the game:

```
&MAP`EFFECT`AIR Westmarch={"kind":"tiles-historical/smog"}
```

The pictures are original to this package.

Uninstalling removes the sets, and maps that used them are drawn plain.
