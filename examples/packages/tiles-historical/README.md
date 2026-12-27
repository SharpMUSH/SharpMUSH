![Historical Tiles logo](logo.webp)

# Historical Tiles

A classical coast, an ancient city with rooms inside its buildings, an industrial city, a front line and the first years of flight, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-historical/middle-sea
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

## Middle Sea

White houses, temples, vineyards, olive trees and harbours on a warm coast.

![White houses, temples, vineyards, olive trees and harbours on a warm coast.](shots/middle-sea.webp)

Palettes: Night, Dusk, Otherworld.

For a sky effect: Gulls.

Four places in a square are drawn as one large picture for: `temple`, `arena`.

On a map of rooms: rooms are paved squares joined by roads, with villas, vines and cypresses between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `vineyard` | farmland, farm, vineyard, orchard |
| `cypress` | cypress, grove, sacred |
| `ruins` | ruins, ruin |
| `village` | village, hamlet, settlement |
| `rock` | mountain, mountains, peak, rock |
| `paving` | plaza, square, paving, forum, agora |
| `city` | city, street, town, market |
| `temple` | temple, shrine, church, oracle |
| `arena` | arena, theatre, stadium |
| `harbour` | harbour, port, ship, ships, boat, boats |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire |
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
| `lane` | road, path, trail |
| `bridge` | road, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Colonnade

A city of the ancient world, drawn large enough to walk from room to room: tiled houses with courtyards, tall blocks of flats, temples, baths and an arena on paved streets. Buildings of several rooms have a roof that opens when you step inside.

![A city of the ancient world, drawn large enough to walk from room to room: tiled houses with courtyards, tall blocks of flats, temples, baths and an arena on paved streets. Buildings of several rooms have a roof that opens when you step inside.](shots/colonnade.webp)

Palettes: Night, Golden evening, Winter rain, Fresco.

For a sky effect: Swallows, Petals.

On a map of rooms: rooms joined by exits, with an indoor terrain such as `inside`, make a building: a house or a block of flats with a tiled roof, or a shop, a public hall or a works with a level one. The insides are drawn with Colonnade Rooms. A room with a building's landmark, such as `temple`, and an outdoor terrain gets the whole building in one picture.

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
| `paving` | city, square, forum, plaza, paving, floor |
| `home` | home, house, houses, cottage, residential, town, village, suburb, suburbs, building |
| `villa` | villa, estate, mansion |
| `flats` | apartments, tenement, dormitory, tower-block, insula |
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
| `factory` | factory, warehouse, industry, industrial, plant, works, mill |
| `garage` | garage, smithy, workshop, mechanic, forge, gas-station |
| `barracks` | barracks, garrison, armory, armoury, bunker |
| `prison` | prison, jail, cells, castle, fort, fortress |
| `laboratory` | laboratory, lab, observatory, antenna |
| `farm-yard` | stable, stables, barn, farmhouse, ranch, greenhouse, nursery, florist |
| `temple` | temple, church, chapel, shrine, cathedral, mosque, synagogue |
| `tower` | tower, water-tower, spire, lighthouse, radio |
| `arena` | arena, stadium, sports |
| `baths` | baths, bathhouse, gym, spa, swimming-pool |
| `cars` | car, cars, vehicle, taxi, wreck, cart, wagon |
| `yard` | street-furniture |
| `lot` | parking, parking-lot, car-park |
| `patch` | allotment, back-garden, backyard, kitchen-garden |
| `playground` | playground, play-park, camp |
| `graves` | graveyard, cemetery, graves, tomb |
| `market` | market, bazaar, farmers-market, fair |
| `fountain` | fountain, well |
| `monument` | monument, memorial, triumphal-arch, statue, gate |
| `lamps` | lamp, lantern, streetlight, street-lamp, torch |
| `street-trees` | street-tree, arcade-of-trees |
| `dock` | harbour, harbor, port, dock, docks, pier, marina |
| `boats` | boat, boats, ship, ships |
| `ruins` | ruins, ruin, rubble |
| `cave` | cave, cavern, tunnel, mine, underground, catacomb, crypt, sewer, dungeon, subway |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `road` | road, street, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `bridge` | bridge |

## Colonnade Rooms

The rooms inside the buildings of Colonnade, with mosaic floors, painted walls and furniture of their own: dining couches, jars of oil and wine, a loom, a wine bar, baths, a throne and more.

![The rooms inside the buildings of Colonnade, with mosaic floors, painted walls and furniture of their own: dining couches, jars of oil and wine, a loom, a wine bar, baths, a throne and more.](shots/colonnade-rooms.webp)

Palettes: Evening.

For a sky effect: Dust in the light.

On a map of rooms: rooms are the rooms of a building, joined by doors. The landmark of a room chooses its furniture.

| Drawn as | Terrain types |
|---|---|
| `lawn` | garden, grass, field, park, outside, plains, meadow |
| `flowers` | flowers, flowerbed, farmland, farm |
| `forest` | forest, wood, woods, trees |
| `pond` | water, pond, river, lake, sea |
| `floor` | hall, hallway, corridor, passage, room, inside, floor, side-door, lobby, foyer, gallery-hall, atrium, city, plaza |
| `stars` | star-mosaic |
| `sea` | fish-mosaic |
| `waves` | wave-mosaic |
| `tiles` | brick-floor |
| `marble` | marble |
| `green` | green-marble |
| `boards` | board-floor |
| `stone` | stone-floor |
| `sand` | sand-floor |
| `earth` | earth-floor |
| `purple` | purple-carpet |
| `living` | home, house, houses, cottage, living-room, lounge, parlour, common-room, town, village, residential, apartments, tenement, dormitory, suburb, building, fireplace, hearth, villa |
| `kitchen` | kitchen, pantry, scullery, canteen-kitchen |
| `laundry` | laundry, laundromat, utility-room |
| `bedroom` | bedroom, quarters, guest-room, inn, hotel, motel, hostel, suite |
| `bath` | bathroom, bath, baths, washroom, restroom, toilet, bathhouse, spa, swimming-pool |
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
| `hall-of-state` | town-hall, city-hall, government, courthouse, court-room, palace, manor, throne, throne-room, great-hall, senate |
| `barn` | stable, stables, barn, farmhouse, ranch, greenhouse, nursery |
| `steps` | stairs, staircase, stairway, stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `door` | door, doorway |
| `front-door` | front-door, entrance, porch, gate |
| `window` | window |
| `wall` | rock, mountain, wall |
| `path` | path, road, trail, street |

## Steamworks

Brick streets, factories, chimneys, railways and airships.

![Brick streets, factories, chimneys, railways and airships.](shots/steamworks.webp)

Palettes: Night, Smog, Otherworld.

For a sky effect: Airships.

Four places in a square are drawn as one large picture for: `station`.

On a map of rooms: rooms are paved squares joined by streets, with brick terraces and lamps between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `village` | village, hamlet, settlement |
| `rock` | mountain, mountains, peak, rock |
| `paving` | plaza, square, paving, street |
| `city` | city, town, market, houses, slum |
| `works` | factory, works, industry, foundry, mill, gasworks |
| `clock` | clock |
| `station` | station, terminus, depot |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `temple` | temple, church, shrine, chapel |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `boat` | boat, boats, ship, ships |
| `rail` | rail, railway, tracks, train |
| `road` | road, path, trail |
| `track` | road, path, trail |
| `bridge` | road, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Front Line

Trenches, wire, craters, ruined towns and camps.

![Trenches, wire, craters, ruined towns and camps.](shots/front-line.webp)

Palettes: Night, Newsreel, Otherworld.

For a sky effect: Planes.

Four places in a square are drawn as one large picture for: `hangar`.

On a map of rooms: rooms are open places in the mud joined by trenches, with barbed wire between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `field` | farmland, farm, wheat, crops |
| `mud` | wasteland, mud, no-mans-land, battlefield |
| `wire` | wire, barricade |
| `crater` | crater, craters |
| `tanks` | tank, tanks, armour |
| `bunker` | fort, base, bunker, pillbox |
| `gun` | gun, battery, flak, artillery |
| `camp` | camp, tents, headquarters |
| `ruins` | ruins, ruin, rubble |
| `village` | town, village, hamlet, settlement, city, street |
| `rock` | mountain, mountains, peak, rock |
| `airfield` | plaza, square, paving, airfield, runway |
| `parked` | plane, planes, aircraft |
| `hangar` | hangar, warehouse, depot |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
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
| `trench` | trench, trenches, dugout |
| `road` | road, path, trail |
| `bridge` | road, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `boat` | boat, boats, ship, ships |

## Air Age

The first years of flight: airships at their towers, biplanes, balloons and mountain villages high over farmland.

![The first years of flight: airships at their towers, biplanes, balloons and mountain villages high over farmland.](shots/air-age.webp)

Palettes: Night, Postcard, Evening.

For a sky effect: Biplanes, Eagles.

Four places in a square are drawn as one large picture for: `hangar`, `monastery`, `tower`, `dock`, `ship`.

On a map of rooms: rooms are cobbled squares high over farmland, joined by roads and bridges, with chalets, clouds and balloons between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `sky` | air, sky, void, water, sea, ocean |
| `cloud` | cloud, clouds, fog, mist |
| `water` | lake, river, pond, stream, pool, waterfall |
| `sand` | beach, sand, shore |
| `grass` | grass, plains, plain, grassland, meadow, pasture, farm |
| `hills` | hills, hill, highland |
| `mill` | mill, windmill |
| `village` | village, hamlet, settlement |
| `forest` | forest, wood, woods, jungle |
| `field` | field, airfield, runway, landing, aerodrome |
| `hangar` | workshop, hangar, airport, works, factory |
| `rock` | mountain, mountains, peak, rock |
| `monastery` | temple, castle, monastery, abbey |
| `observatory` | observatory, dome, laboratory |
| `paving` | paving, plaza, square, street, market, floor |
| `city` | city, town, home, house |
| `chapel` | chapel, church, shrine |
| `tower` | tower, spire, monument, landmark |
| `dock` | harbour, dock, port, pier, station, mast |
| `ship` | ship, ships, airship, zeppelin, boat |
| `balloon` | balloon, balloons, island, islands, islet |
| `plane` | plane, planes, biplane, aircraft |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `cable` | cable, rail, railway, train, tram |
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
| Smog | Brown air and soot over chimneys. |
| Barrage | Flashes on the horizon, smoke, and sparks on the wind. |

In the game:

```
&MAP`EFFECT`AIR Westmarch={"kind":"tiles-historical/smog"}
```

The pictures are original to this package.

Uninstalling removes the sets, and maps that used them are drawn plain.
