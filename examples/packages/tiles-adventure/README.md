![Adventure Tiles logo](logo.webp)

# Adventure Tiles

A lost jungle, a wasteland, a scrap town with rooms inside its buildings, and jungle islands in the air, for World maps. It comes with the World map package.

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

## Tin Town

A town built from the scrap of an old city, drawn large enough to walk from room to room: shacks, buses, containers and cracked streets. Buildings of several rooms have a roof that opens when you step inside.

![A town built from the scrap of an old city, drawn large enough to walk from room to room: shacks, buses, containers and cracked streets. Buildings of several rooms have a roof that opens when you step inside.](shots/tin-town.webp)

Palettes: Night, Dust storm, Toxic haze, Ash winter.

For a sky effect: Vultures, Dust.

On a map of rooms: rooms joined by exits, with an indoor terrain such as `inside`, make a building: a shack with a pitched roof, or a home made of a bus, a trading post, a works or an old concrete building with a level one. The insides are drawn with Tin Town Rooms. A room with a building's landmark, such as `hospital`, and an outdoor terrain gets the whole building in one picture.

| Drawn as | Terrain types |
|---|---|
| `water` | water, sea, ocean, river, lake, stream, pond |
| `sand` | beach, sand, shore, desert, dunes |
| `grass` | field, grass, plains, plain, grassland, pasture |
| `meadow` | meadow, garden, flowers, flowerbed |
| `soil` | farmland, farm, crops |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, peak, rock, stone, cliff |
| `bushes` | bushes, shrubs, undergrowth, hedge |
| `paving` | city, square, plaza, paving, floor |
| `home` | home, house, houses, cottage, residential, town, village, suburb, suburbs, building |
| `caravan` | caravan, trailer, camper, mobile-home |
| `flats` | apartments, tenement, dormitory, tower-block |
| `offices` | office, offices, skyscraper, high-rise, bank |
| `inn` | inn, hotel, motel, hostel |
| `shop` | shop, shops, store, bakery, boutique, mall, supermarket |
| `diner` | restaurant, diner, cafe, canteen, food-court |
| `club` | nightclub, bar, pub, tavern, club, casino |
| `clinic` | hospital, clinic, healer, infirmary, surgery |
| `precinct` | police, sheriff, guard |
| `firehouse` | fire-station, firehouse |
| `academy` | school, academy, university, college, kindergarten |
| `hall` | hall, town-hall, city-hall, government, courthouse, court, palace, manor |
| `library` | library, archive, museum, gallery |
| `theatre` | theatre, theater, cinema, playhouse, stage |
| `station` | station, bus-station, train-station, depot, terminal, airport |
| `factory` | factory, warehouse, industry, industrial, plant, works, mill, scrapyard |
| `garage` | garage, smithy, workshop, mechanic, forge |
| `barracks` | barracks, garrison, armory, armoury, bunker |
| `prison` | prison, jail, cells, castle, fort, fortress |
| `laboratory` | laboratory, lab, observatory, antenna |
| `growhouse` | stable, stables, barn, farmhouse, ranch, greenhouse, nursery, florist |
| `shrine` | temple, church, chapel, shrine, cathedral, mosque, synagogue |
| `tower` | tower, water-tower, spire, lighthouse, radio |
| `arena` | arena, stadium, sports, gym |
| `fuel` | gas-station, petrol-station, service-station, fuel |
| `cars` | car, cars, vehicle, taxi, wreck |
| `yard` | street-furniture |
| `lot` | parking, parking-lot, car-park |
| `patch` | allotment, back-garden, backyard, kitchen-garden |
| `playground` | playground, play-park, camp |
| `graves` | graveyard, cemetery, graves, tomb |
| `market` | market, bazaar, farmers-market, fair |
| `fountain` | fountain, monument, memorial, statue, well |
| `lamps` | lamp, lantern, streetlight, street-lamp |
| `street-trees` | street-tree, arcade-of-trees |
| `dock` | harbour, harbor, port, dock, docks, pier, marina |
| `boats` | boat, boats, ship, ships |
| `ruins` | ruins, ruin, rubble |
| `cave` | cave, cavern, tunnel, mine, underground, catacomb, crypt, sewer, dungeon, subway |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `road` | road, street, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `bridge` | bridge |

## Tin Town Rooms

The rooms inside the buildings of Tin Town, furnished with car seats, drums, doors and road signs: homes, a bar, a kitchen, a clinic, a school, a works and more.

![The rooms inside the buildings of Tin Town, furnished with car seats, drums, doors and road signs: homes, a bar, a kitchen, a clinic, a school, a works and more.](shots/tin-town-rooms.webp)

Palettes: Evening.

For a sky effect: Specks in the light.

On a map of rooms: rooms are the rooms of a building, joined by doors. The landmark of a room chooses its furniture.

| Drawn as | Terrain types |
|---|---|
| `lawn` | garden, grass, field, park, outside, plains, meadow |
| `flowers` | flowers, flowerbed, farmland, farm |
| `forest` | forest, wood, woods, trees |
| `pond` | water, pond, river, lake, sea |
| `floor` | hall, hallway, corridor, passage, room, inside, floor, side-door, lobby, foyer, gallery-hall, city, plaza |
| `mat` | mat-floor |
| `tile` | tile-floor |
| `clean` | clinic-floor |
| `grate` | grate-floor |
| `marble` | marble |
| `boards` | board-floor |
| `ring` | court-floor |
| `plush` | red-carpet |
| `earth` | earth-floor |
| `living` | home, house, houses, cottage, living-room, lounge, parlour, common-room, town, village, residential, apartments, tenement, dormitory, suburb, building, fireplace, hearth |
| `kitchen` | kitchen, pantry, scullery, canteen-kitchen |
| `laundry` | laundry, laundromat, utility-room |
| `bedroom` | bedroom, quarters, guest-room, inn, hotel, motel, hostel, suite |
| `bath` | bathroom, bath, washroom, restroom, toilet, bathhouse |
| `diner` | restaurant, diner, cafe, canteen, dining, dining-room, food-court, bakery |
| `club` | nightclub, bar, pub, tavern, club, casino, disco, taproom |
| `arcade` | arcade, game-room, playroom, playground |
| `shop` | shop, shops, store, stores, market, trade, boutique, mall, supermarket, florist |
| `office` | office, offices, skyscraper, high-rise, bank, reception, headquarters |
| `ward` | hospital, clinic, healer, infirmary, surgery, sickroom, morgue |
| `classroom` | school, classroom, academy, university, college, kindergarten |
| `library` | library, archive, study, records, bookshop |
| `museum` | museum, gallery |
| `laboratory` | laboratory, lab, observatory, antenna, server-room, power-plant |
| `police` | police, sheriff, guard, guardroom, garrison |
| `firehouse` | fire-station, firehouse |
| `cells` | prison, jail, cell, cells, brig, dungeon, castle, fort, fortress |
| `barracks` | barracks, armory, armoury, bunker, tower, spire |
| `garage` | garage, smithy, forge, workshop, mechanic, mine, gas-station, scrapyard |
| `factory` | factory, industry, industrial, plant, works, mill |
| `storage` | warehouse, storage, storeroom, cellar, basement, vault, attic, dock, port, harbour, harbor |
| `gym` | arena, stadium, sports, gym, dojo, court |
| `theatre` | theatre, theater, cinema, playhouse, stage, auditorium |
| `chapel` | temple, church, shrine, chapel, cathedral, mosque, synagogue |
| `station` | station, bus-station, train-station, depot, terminal, airport, waiting-room, checkpoint |
| `hall-of-state` | town-hall, city-hall, government, courthouse, court-room, palace, manor, throne, throne-room, great-hall |
| `barn` | stable, stables, barn, farmhouse, ranch, greenhouse, nursery |
| `steps` | stairs, staircase, stairway, stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `door` | door, doorway |
| `front-door` | front-door, entrance, porch, gate |
| `window` | window |
| `wall` | rock, mountain, wall |
| `path` | path, road, trail, street |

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
