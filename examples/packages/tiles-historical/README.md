![Historical Tiles logo](logo.webp)

# Historical Tiles

A classical coast, an industrial city, a front line and the first years of flight, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-historical/middle-sea
```

A terrain type of your own is drawn as one of a set's grounds when the map's legend says so:

```
&MAP`LEGEND`SHRINE`TILE Westmarch=<ground>
```

A type the set does not know stays plain.

A map made of rooms and exits is drawn as streets or indoor rooms along its exits. A room is drawn as the type in its `ENVIRONMENT` attribute, or as the ground or picture you choose for it in **Edit map**. In the game, name that on the room:

```
&MAP`TILE here=<ground>
```

## Middle Sea

White houses, temples, vineyards, olive trees and harbours on a warm coast.

![White houses, temples, vineyards, olive trees and harbours on a warm coast.](shots/middle-sea.webp)

Palettes: Night, Dusk, Otherworld.

For a sky effect: Gulls.

Four places in a square are drawn as one large picture for: `temple`, `arena`.

On a map of rooms: rooms are paved squares joined by roads, with villas, vines and cypresses between them.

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

On a map of rooms: rooms are paved squares joined by streets, with brick terraces and lamps between them.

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

On a map of rooms: rooms are open places in the mud joined by trenches, with barbed wire between them.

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
| `village` | village, town, city, street, hamlet, settlement |
| `rock` | mountain, mountains, rock, peak |
| `airfield` | airfield, runway, plaza, square, paving |
| `parked` | plane, planes, aircraft |
| `hangar` | hangar, warehouse, depot |
| `trench` | trench, trenches, dugout |
| `road` | road, path, trail |
| `bridge` | road, path, trail |

## Air Age

The first years of flight: airships at their towers, biplanes, balloons and mountain villages high over farmland.

![The first years of flight: airships at their towers, biplanes, balloons and mountain villages high over farmland.](shots/air-age.webp)

Palettes: Night, Postcard, Evening.

For a sky effect: Biplanes, Eagles.

Four places in a square are drawn as one large picture for: `hangar`, `monastery`, `tower`, `dock`, `ship`.

On a map of rooms: rooms are cobbled squares high over farmland, joined by roads and bridges, with chalets, clouds and balloons between them.

| Drawn as | Terrain types |
|---|---|
| `sky` | sky, air, void, water, sea, ocean |
| `cloud` | cloud, clouds, fog, mist |
| `water` | lake, river, pond, stream, pool, waterfall |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, grassland, meadow, farm, pasture |
| `hills` | hill, hills, highland |
| `mill` | mill, windmill |
| `village` | village, hamlet, settlement |
| `forest` | forest, wood, woods, jungle |
| `field` | airfield, field, runway, landing, aerodrome |
| `hangar` | hangar, airport, workshop, works, factory |
| `rock` | mountain, mountains, rock, peak |
| `monastery` | monastery, abbey, temple, castle |
| `observatory` | observatory, dome, laboratory, library |
| `paving` | paving, plaza, square, street, market, floor |
| `city` | city, town, home, house, shop, inn, tavern, hotel |
| `chapel` | chapel, church, shrine |
| `tower` | tower, monument, landmark, spire |
| `dock` | dock, port, harbour, station, mast, pier |
| `ship` | ship, ships, airship, zeppelin |
| `balloon` | balloon, balloons, island, islands, islet |
| `plane` | plane, planes, biplane, aircraft |
| `cable` | cable, rail, railway, train, tram |
| `road` | road, path, trail |
| `bridge` | road, path, trail, bridge |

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
