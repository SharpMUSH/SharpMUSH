![Modern Tiles logo](logo.webp)

# Modern Tiles

A present-day country, a city, a town with rooms inside its buildings, a great house and skyscraper roofs above the clouds, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-modern/city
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

In the 2.5D and 3D views, most buildings and furniture are solid, so you can turn the map and see their sides and backs. Trees, people, round towers and houses drawn at an angle are flat pictures that face you. So are the buildings of Long Highway.

## City

Streets with crossings and lamps, office towers, shops, houses, parks and a harbour.

![Streets with crossings and lamps, office towers, shops, houses, parks and a harbour.](shots/city.webp)

Palettes: Night, Noir.

For a sky effect: Pigeons.

On a map of rooms: rooms are squares joined by roads, with towers, shops, lamps and street trees between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, harbour, canal |
| `sand` | beach, sand, shore |
| `grass` | grass, plains, plain, meadow, park, garden |
| `field` | field, farm, farmland |
| `hills` | hills, hill, highland |
| `suburb` | village, residential, houses, suburb, suburbs |
| `forest` | forest, wood, woods |
| `rock` | mountain, mountains, peak, rock |
| `lot` | parking, lot, garage |
| `paving` | plaza, square, paving, street-market |
| `city` | city, town, apartments, downtown, offices |
| `shops` | shop, shops, market, bar, mall, club, restaurant, diner |
| `works` | docks, dock, factory, warehouse, industry, industrial, plant |
| `church` | temple, church, chapel, cathedral |
| `hospital` | hospital, clinic |
| `school` | school, university, museum |
| `hall` | hall, government, courthouse, bank |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `inn` | inn, tavern, pub, hotel |
| `smithy` | smithy, forge, blacksmith, workshop, repairs |
| `library` | library, archive, study |
| `barracks` | barracks, guard, garrison, police, fire-station |
| `tower` | tower, spire, lookout, broadcast |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `tower-north` | tower-north |
| `shop-north` | shop-north |
| `boat` | boat, boats, ship, ships |
| `road` | road, street, highway, path |
| `road-bridge` | road, street, highway, path |
| `rail` | rail, railway, tracks, train, tram |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Long Highway

A country of cities, suburbs, towns, farms and desert, joined by highways and railways, where one square is miles across.

![A country of cities, suburbs, towns, farms and desert, joined by highways and railways, where one square is miles across.](shots/long-highway.webp)

Palettes: Night, Autumn, Winter, Old postcard.

For a sky effect: Gulls, Airliners.

Four places in a square are drawn as one large picture for: `city`, `stadium`, `airport`. A larger city has a few of these among its other blocks.

On a map of rooms: rooms are places in open country joined by roads, with suburbs and towns between them. A city stands beside its room, and farmland, wind farms and oil fields spread over theirs. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, sea, ocean, river, lake, stream, pond |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, pasture |
| `meadow` | meadow, garden, flowers, flowerbed |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, peak, rock, stone, cliff |
| `desert` | desert, dunes, wasteland |
| `canyon` | badlands, canyon, mesa, cliffs |
| `snow` | snow, ice, tundra, glacier |
| `marsh` | swamp, marsh, bog, wetland, fen |
| `bushes` | bushes, shrubs, undergrowth, hedge |
| `paving` | square, plaza, paving, parking |
| `town` | town, village, hamlet, settlement |
| `suburb` | suburb, suburbs, residential, houses, home, neighbourhood |
| `city` | city, downtown, metropolis, capital, offices, apartments |
| `diner` | shop, shops, diner, restaurant, kitchen, store, petrol-station, gas-station |
| `motel` | inn, hotel, motel, bar, tavern, pub |
| `mall` | market, mall, bazaar, marketplace |
| `church` | temple, church, chapel, cathedral, shrine |
| `hospital` | hospital, clinic, apothecary, healer |
| `campus` | library, school, university, college, academy, archive |
| `capitol` | hall, government, courthouse, town-hall, capitol, palace, museum, bank |
| `stadium` | stadium, arena, colosseum, sports |
| `fair` | fairground, amusement-park, circus, carnival, theatre |
| `monument` | monument, statue, fountain, well, memorial |
| `airport` | airport, airfield, airstrip, spaceport, landing-pad |
| `station` | station, railway-station, train-station, terminal |
| `port` | harbour, harbor, port, dock, docks, pier |
| `ship` | boat, boats, ship, ferry |
| `lighthouse` | lighthouse |
| `farm` | farmland, farm, crops, field-crops, vineyard, orchard |
| `ranch` | ranch, stable, stables, corral |
| `factory` | factory, warehouse, industry, industrial, plant, mill, smithy, forge, workshop, refinery |
| `power` | power-plant, power-station, reactor, engine |
| `turbines` | wind-farm, turbines, windmill |
| `mine` | mine, cave, cavern, tunnel, underground, quarry, dungeon, catacomb, crypt, sewer |
| `oil` | oil-field, oil, wells |
| `base` | barracks, base, army, garrison, guard, camp-military, police |
| `prison` | prison, jail, penitentiary |
| `fort` | castle, fort, fortress, keep, stronghold, manor |
| `radio` | tower, spire, broadcast, radio-tower, lookout, observatory |
| `camp` | camp, campsite, campground, encampment |
| `ghost-town` | ruins, ruin, ghost-town, rubble, abandoned, graveyard, tomb |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `road` | road, street, path, trail |
| `lane` | road, street, path, trail |
| `span` | road, street, path, trail |
| `bridge` | bridge |
| `avenue` | avenue, boulevard, highway, motorway |
| `avenue-bridge` | avenue, boulevard, highway, motorway |
| `alley` | alley, track |
| `alley-bridge` | alley, track |
| `rail` | rail, railway, tracks |

## Main Street

A town of streets, shops, houses and gardens, drawn large enough to walk from room to room. Buildings of several rooms have a roof that opens when you step inside.

![A town of streets, shops, houses and gardens, drawn large enough to walk from room to room. Buildings of several rooms have a roof that opens when you step inside.](shots/main-street.webp)

Palettes: Night, Autumn, Winter, Noir.

For a sky effect: Pigeons, Leaves.

On a map of rooms: rooms joined by exits, with an indoor terrain such as `inside`, make a building: a house with a pitched roof, or a shop, an office or a workshop with a level one. The insides are drawn with Main Street Rooms. A room with a building's landmark, such as `school`, and an outdoor terrain gets the whole building in one picture.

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
| `flats` | apartments, tenement, dormitory, tower-block |
| `offices` | office, offices, skyscraper, high-rise, bank |
| `inn` | inn, hotel, motel, hostel |
| `shop` | shop, shops, store, bakery, boutique, mall, supermarket |
| `diner` | restaurant, diner, cafe, canteen, food-court |
| `club` | nightclub, bar, pub, tavern, club, casino |
| `hospital` | hospital, clinic, healer, infirmary, surgery |
| `police` | police, sheriff, guard |
| `firehouse` | fire-station, firehouse |
| `school` | school, academy, university, college, kindergarten |
| `hall` | hall, town-hall, city-hall, government, courthouse, court, palace, manor |
| `library` | library, archive, museum, gallery |
| `theatre` | theatre, theater, cinema, playhouse, stage |
| `station` | station, bus-station, train-station, depot, terminal, airport |
| `factory` | factory, warehouse, industry, industrial, plant, works, mill, scrapyard |
| `garage` | garage, smithy, workshop, mechanic, forge |
| `barracks` | barracks, garrison, armory, armoury, bunker |
| `prison` | prison, jail, cells, castle, fort, fortress |
| `laboratory` | laboratory, lab, observatory, antenna |
| `barn` | stable, stables, barn, farmhouse, ranch |
| `church` | temple, church, chapel, shrine, cathedral, mosque, synagogue |
| `tower` | tower, water-tower, spire, lighthouse, radio |
| `arena` | arena, stadium, sports, gym |
| `petrol` | gas-station, petrol-station, service-station, fuel |
| `cars` | car, cars, vehicle, taxi |
| `yard` | street-furniture |
| `lot` | parking, parking-lot, car-park |
| `patch` | allotment, back-garden, backyard, kitchen-garden |
| `playground` | playground, play-park, camp |
| `graves` | graveyard, cemetery, graves, tomb |
| `market` | market, bazaar, farmers-market, fair |
| `fountain` | fountain, monument, memorial, statue |
| `glasshouse` | greenhouse, nursery, florist |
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

## Main Street Rooms

The rooms inside the buildings of Main Street: homes, a diner, a night club, shops, offices, a hospital, a school, a police station and more.

![The rooms inside the buildings of Main Street: homes, a diner, a night club, shops, offices, a hospital, a school, a police station and more.](shots/main-street-rooms.webp)

Palettes: Evening.

For a sky effect: Dust in the light.

On a map of rooms: rooms are the rooms of a building, joined by doors. The landmark of a room chooses its furniture.

| Drawn as | Terrain types |
|---|---|
| `lawn` | garden, grass, field, park, outside, plains, meadow |
| `flowers` | flowers, flowerbed, farmland, farm |
| `forest` | forest, wood, woods, trees |
| `pond` | water, pond, river, lake, sea |
| `floor` | hall, hallway, corridor, passage, room, inside, floor, side-door, lobby, foyer, gallery-hall, city, plaza |
| `carpet` | carpet |
| `lino` | lino, kitchen-floor |
| `clean` | clinic-floor |
| `concrete` | concrete, garage-floor |
| `marble` | marble |
| `dance` | dance-floor |
| `pitch` | court-floor |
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

## Manor House

The rooms of a great house and its garden: a library, a dining room, a grand staircase, a cellar and a hedge maze.

![The rooms of a great house and its garden: a library, a dining room, a grand staircase, a cellar and a hedge maze.](shots/manor-house.webp)

Palettes: Evening, Old photograph, Otherworld.

For a sky effect: Moths, Dust in the light.

Four places in a square are drawn as one large picture for: `dining`, `stairs`.

On a map of rooms: rooms are the rooms of the house, joined by doors and hallways, with windows to the garden around the house. A garden room beside the house has a path to its door.

| Drawn as | Terrain types |
|---|---|
| `lawn` | grass, plains, garden, park, outside |
| `maze` | forest, hedge, maze |
| `fountain` | water, pond, fountain |
| `rosebed` | flowers, conservatory, greenhouse |
| `floor` | hall, hallway, corridor, passage, room, foyer, gallery, side-door |
| `rug` | parlour, parlor, lounge, drawing-room, sitting-room |
| `green` | library, archive |
| `tiled` | kitchen, scullery, pantry |
| `stone` | cellar, vault, crypt, basement |
| `study` | study, office |
| `bedroom` | bedroom, bedchamber, guest-room, nursery |
| `bathroom` | bath, bathroom, washroom |
| `hearth` | hearth, fireplace, smoking-room |
| `dining` | dining, dining-room, ballroom, banquet |
| `stairs` | stairs, staircase, stairway, stairs-up, upstairs |
| `door` | door, doorway |
| `front-door` | front-door, entrance, porch |
| `window` | window |
| `wall` | rock, mountain, wall |
| `gravel` | path, drive, road, trail |
| `runner` | path, drive, road, trail |
| `steps-down` | stairs-down, downstairs |

## Skyline

Skyscraper roofs above the clouds, joined by glass bridges, with roof gardens, helipads, an airport and balloons.

![Skyscraper roofs above the clouds, joined by glass bridges, with roof gardens, helipads, an airport and balloons.](shots/skyline.webp)

Palettes: Night, Sunset, Smog.

For a sky effect: Airliners, Balloons.

Four places in a square are drawn as one large picture for: `downtown`, `helipad`, `airport`, `works`, `lone`, `plane`.

On a map of rooms: rooms are roofs above the clouds, joined by glass bridges, with office towers, clouds and balloons between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `sky` | air, sky, void, water, sea, ocean |
| `cloud` | cloud, clouds, fog, mist |
| `water` | lake, river, pond, stream, pool, waterfall |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow, farm, park, garden |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, peak, rock |
| `roof` | paving, plaza, square, street, market, floor, roof, rooftop |
| `deck` | deck, terrace, balcony |
| `homes` | village, hamlet, home, house, suburb, apartment, penthouse |
| `city` | city, town, office, block |
| `downtown` | tower, downtown, skyscraper, headquarters |
| `bar` | bar, tavern, cafe, restaurant, club |
| `signs` | billboard, sign, cinema, theatre |
| `helipad` | helipad, landing, heliport, pad |
| `airport` | harbour, port, dock, airport, terminal |
| `station` | station, stop, platform |
| `mast` | mast, antenna, radio, studio |
| `works` | construction, site, crane, works, factory |
| `lone` | spire, island, islands, islet |
| `plane` | plane, planes, airliner, aircraft, airship, ship, boat |
| `balloon` | balloon, balloons |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop, repairs |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `temple` | temple, church, shrine, chapel |
| `barracks` | barracks, guard, garrison, police, fire-station |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `tower-north` | tower-north |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `rail` | rail, railway, train, monorail, tram |
| `road` | road, path, trail |
| `bridge` | road, path, trail, bridge, skybridge |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |

## Light, weather and air

The package adds these to the kinds of effect in a map's settings, for any map, painted with these sets or others:

| Kind | What it shows |
|---|---|
| City haze | A warm haze lies low over the streets. |
| Falling leaves | Leaves blow down and across. |
| Dust in the light | Shafts of light with slow dust, for rooms with tall windows. |

In the game:

```
&MAP`EFFECT`AIR Westmarch={"kind":"tiles-modern/dusk-haze"}
```

The pictures are original to this package.

Uninstalling removes the sets, and maps that used them are drawn plain.
