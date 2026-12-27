![Adventure Tiles logo](logo.webp)

# Adventure Tiles

A lost jungle, a wasteland and jungle islands in the air, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-adventure/lost-jungle
```

A terrain type of your own is drawn as one of a set's grounds when the map's legend says so:

```
&MAP`LEGEND`SHRINE`TILE Westmarch=<ground>
```

A type the set does not know stays plain.

A map made of rooms and exits is drawn as streets or indoor rooms along its exits. A room is drawn from its terrain, the `ENVIRONMENT` attribute, and its landmark, ``MAP`LANDMARK``, or as the ground or picture you choose for it in **Edit map**. A room with an exit to another level gets stairs. To choose the picture in the game, name it on the room:

```
&MAP`TILE here=<ground>
```

The `ENVIRONMENT` attribute of an exit chooses the kind of street or path it is drawn as, in most outdoor sets: `alley` for a narrow one, `avenue` for a wide one. In the portal, choose it under **Streets and paths** in **Edit map**.

In the 2.5D and 3D views, most buildings are solid, so you can turn the map and see their sides and backs. Trees, people, round towers and houses drawn at an angle are flat pictures that face you.

## Lost Jungle

Jungle, a stepped temple, ruins, huts and a volcano.

![Jungle, a stepped temple, ruins, huts and a volcano.](shots/lost-jungle.webp)

Palettes: Night, Otherworld.

For a sky effect: Parrots, Butterflies.

Four places in a square are drawn as one large picture for: `pyramid`, `volcano`.

On a map of rooms: rooms are clearings joined by paths, with jungle around them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | light-forest, thicket |
| `jungle` | jungle, rainforest, forest, wood, woods |
| `swamp` | swamp, marsh, bog, mangrove |
| `palms` | coast, palm, palms, oasis |
| `ruins` | ruins, ruin |
| `idol` | shrine, idol, statue |
| `pyramid` | temple, tomb, pyramid |
| `village` | town, village, hamlet, settlement, city |
| `camp` | camp, campfire, expedition |
| `volcano` | volcano, crater |
| `rock` | mountain, mountains, peak, rock |
| `paving` | plaza, square, paving, causeway |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, market, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire, lookout |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `road` | road, path, trail |
| `bridge` | road, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `boat` | boat, boats, ship, ships |

## Wasteland

Cracked desert, ruined towers, scrap towns and wrecks on a broken road.

![Cracked desert, ruined towers, scrap towns and wrecks on a broken road.](shots/wasteland.webp)

Palettes: Night, Fallout, Otherworld.

For a sky effect: Vultures, Tumbleweed.

Four places in a square are drawn as one large picture for: `fort`.

On a map of rooms: rooms are stops along cracked roads, with shacks and scrap between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore, dunes |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `cracked` | wasteland, badlands, barren, desert, dry-lake |
| `dead` | dead-forest, burned, blight |
| `craters` | crater, craters, glow |
| `scrap` | scrap, junk, junkyard, dump |
| `wrecks` | wreck, wrecks |
| `pump` | pump, fuel, outpost |
| `village` | town, village, settlement, camp, shacks |
| `fort` | castle, fort, stronghold, base |
| `rock` | mountain, mountains, peak, rock |
| `slab` | paving, plaza, square, parking |
| `city` | city, downtown |
| `rubble` | ruins, ruin, rubble |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, market, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `temple` | temple, church, shrine, chapel |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire, lookout |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `boat` | boat, boats, ship, ships |
| `road` | road, highway, street |
| `trail` | path, trail |
| `bridge` | road, highway, street, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Sky Isles

Jungle islands in the air, with lost temples, a volcano, a shanty town on stilts, wrecks and pirate airships.

![Jungle islands in the air, with lost temples, a volcano, a shanty town on stilts, wrecks and pirate airships.](shots/sky-isles.webp)

Palettes: Night, Sunset, Monsoon.

For a sky effect: Macaws, Sky whales.

Four places in a square are drawn as one large picture for: `wreck`, `volcano`, `temple`, `island`, `ship`.

On a map of rooms: rooms are wooden decks on stilts, joined by paths and rope bridges, with shacks, clouds, small islands and airships between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `sky` | air, sky, void, water, sea, ocean |
| `cloud` | cloud, clouds, fog, mist |
| `water` | lake, river, pond, stream, pool, waterfall, lagoon |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow, farm, clearing |
| `hills` | hills, hill, highland |
| `village` | village, hamlet, settlement, camp |
| `forest` | forest, wood, woods, jungle |
| `wreck` | wreck, shipwreck, crash |
| `treasure` | treasure, hoard, cache |
| `lighthouse` | tower, lighthouse, beacon |
| `rock` | mountain, mountains, peak, rock |
| `volcano` | lava, volcano, crater |
| `paving` | paving, plaza, square, floor |
| `temple` | temple, ruins, ruin, dungeon, pyramid |
| `idol` | shrine, idol, statue, altar |
| `boards` | harbour, dock, port, pier, market, street, boardwalk |
| `shanty` | city, town, home, house, shanty |
| `island` | island, islands, floating, islet |
| `ship` | ship, ships, airship, boat, pirate, pirates |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `road` | road, path, trail |
| `bridge` | road, path, trail, bridge |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Light, weather and air

The package adds these to the kinds of effect in a map's settings, for any map, painted with these sets or others:

| Kind | What it shows |
|---|---|
| Dust storm | Sand flies past under a brown sky. |
| Jungle steam | Warm vapour rises between the trees after rain. |

In the game:

```
&MAP`EFFECT`AIR Westmarch={"kind":"tiles-adventure/dust-storm"}
```

The pictures are original to this package.

Uninstalling removes the sets, and maps that used them are drawn plain.
