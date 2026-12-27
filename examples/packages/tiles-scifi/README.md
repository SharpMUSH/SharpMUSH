![Science Fiction Tiles logo](logo.webp)

# Science Fiction Tiles

A star map, a planet seen from space, a space station, a frontier world, a neon city, its streets with rooms inside the buildings, and a colony in the clouds, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-scifi/star-map
```

A terrain type of your own is drawn as one of a set's grounds when the map's legend says so:

```
&MAP`LEGEND`SHRINE`TILE Westmarch=<ground>
```

A type the set does not know stays plain.

A map made of rooms and exits is drawn as streets or indoor rooms along its exits. A room is drawn from its terrain, the `ENVIRONMENT` attribute, and its landmark, ``MAP`LANDMARK``, or as the ground or picture you choose for it in **Edit map**. A room with an exit to another level gets stairs, except in Star Map. To choose the picture in the game, name it on the room:

```
&MAP`TILE here=<ground>
```

The `ENVIRONMENT` attribute of an exit chooses the kind of street or path it is drawn as, in most outdoor sets: `alley` for a narrow one, `avenue` for a wide one. In the portal, choose it under **Streets and paths** in **Edit map**.

In the 2.5D and 3D views, most buildings and furniture are solid, so you can turn the map and see their sides and backs. Trees, people, round towers and houses drawn at an angle are flat pictures that face you.

## Star Map

Stars, planets, asteroids, nebulae, stations, jump gates and a black hole, joined by routes.

![Stars, planets, asteroids, nebulae, stations, jump gates and a black hole, joined by routes.](shots/star-map.webp)

Palettes: Star chart, Dying stars.

For a sky effect: Ships, Comets.

Four places in a square are drawn as one large picture for: `star`, `station`, `hole`.

On a map of rooms: rooms are places in space joined by dotted lanes.

| Drawn as | Terrain types |
|---|---|
| `space` | space, void, water, plains, vacuum, deep-space |
| `nebula` | cloud, forest, nebula |
| `haze` | haze, gas, ion-storm, anomaly |
| `star` | star, sun |
| `planet` | city, village, planet, world, colony |
| `giant` | gas-giant, giant |
| `moon` | moon, dwarf |
| `asteroids` | rock, mountain, hills, asteroids, asteroid, belt |
| `debris` | ruins, debris, wreck, wreckage |
| `station` | port, dock, station, starbase, outpost |
| `gate` | gate, jumpgate, wormhole, portal |
| `hole` | black-hole, singularity |
| `fleet` | fleet, ship, ships |
| `lane` | lane, route, road, path, trail |

## From Orbit

A whole planet seen from space: oceans, deserts, jungles and ice caps, with cities, spaceports, volcanoes and storms.

![A whole planet seen from space: oceans, deserts, jungles and ice caps, with cities, spaceports, volcanoes and storms.](shots/from-orbit.webp)

Palettes: Night side, Red world, Ice age, Poisoned world, Tactical display.

For a sky effect: Clouds, Satellites, Shuttles.

On a map of rooms: the rooms stand on plains, and exits are travel routes between them. A room with the landmark `city` has a city beside it, `spaceport` a spaceport.

| Drawn as | Terrain types |
|---|---|
| `space` | space, void, vacuum, stars |
| `ocean` | water, sea, ocean, lake, pond |
| `reef` | reef, shallows, lagoon, coral, bay |
| `desert` | desert, dunes, beach, sand, shore |
| `rust` | red-desert, mars, regolith, dust |
| `savanna` | savanna, veldt, scrub, bushes |
| `steppe` | steppe, prairie, meadow, flowers, garden |
| `plains` | field, grass, plains, plain, grassland, pasture, temperate |
| `farmland` | farmland, farm, crops, fields, orchard |
| `wetland` | swamp, marsh, wetland, delta, bog |
| `forest` | forest, wood, woods, park |
| `jungle` | jungle, rainforest, tropics |
| `taiga` | taiga, boreal, pine-forest |
| `xeno` | alien, xenoflora, spores, fungus |
| `waste` | wasteland, barren, ash, blight, dead-zone |
| `salt` | salt-flat, salt, playa |
| `tundra` | tundra, permafrost |
| `ice` | ice, snow, glacier, ice-cap, polar |
| `lava` | lava, magma, volcanic |
| `highland` | hills, hill, highland, plateau, upland |
| `badlands` | badlands, canyon, mesa, cliffs |
| `mountains` | mountain, mountains, rock, peak, stone, cliff, range |
| `sprawl` | megacity, ecumenopolis, urban, street, square, plaza, paving, floor, inside, corridor |
| `volcano` | volcano, caldera |
| `islands` | island, islands, archipelago, atoll |
| `crater` | crater, impact, sinkhole |
| `city` | city, metropolis, downtown, building, buildings, home, apartments |
| `settlement` | town, village, settlement, colony, suburb |
| `capital` | capital, arcology, citadel, palace, hall |
| `dome` | dome, dome-city, greenhouse, habitat, biodome |
| `spaceport` | spaceport, airport, airfield, station, landing-pad, launch-site, terminal |
| `elevator` | space-elevator, elevator, tether, tower, spire |
| `fortress` | castle, fortress, fort, stronghold, garrison, barracks, prison, bunker |
| `outpost` | outpost, camp, base, scout-post, trading-post |
| `array` | antenna, observatory, radio, telescope, laboratory, research |
| `factory` | factory, industry, industrial, refinery, foundry, warehouse, works, scrapyard, shipyard |
| `reactor` | reactor, power-plant, power-station, engine, shield-generator |
| `solar` | solar-farm, solar, collectors |
| `mine` | mine, quarry, excavation, cave, cavern, underground, tunnel |
| `temple` | temple, shrine, church, monastery, pyramid, monument, academy, library, school |
| `ruins` | ruins, ruin, rubble, ghost-town, graveyard |
| `wreck` | wreck, crash-site, derelict, debris |
| `harbour` | port, harbour, harbor, dock, docks |
| `sea-city` | sea-city, platform, oil-rig, rig, underwater |
| `ship` | ship, ships, boat, boats, navy, ferry |
| `crystals` | crystal, crystals, gems |
| `hive` | hive, nest, spawning-ground, lair, dungeon |
| `cyclone` | storm, hurricane, cyclone, whirlpool, maelstrom |
| `river` | river, stream |
| `route` | road, route, highway, path, trail |
| `rail` | rail, railway, maglev, tracks, monorail |

## Space Station

The inside of a space station: corridors, a bridge, a reactor, quarters, a hangar and a garden.

![The inside of a space station: corridors, a bridge, a reactor, quarters, a hangar and a garden.](shots/station.webp)

Palettes: Red alert, Power down, Otherworld.

For a sky effect: Drones.

Four places in a square are drawn as one large picture for: `bridge`, `reactor`, `hangar`.

On a map of rooms: rooms are the rooms of the station, joined by corridors, with space around it.

| Drawn as | Terrain types |
|---|---|
| `space` | space, void, vacuum, outside |
| `floor` | corridor, passage, room, hall, plaza, street, deck, concourse, side-door |
| `carpeted` | quarters, cabin, lounge, office, home, bedroom |
| `clean` | medbay, infirmary, hospital, clinic, bath |
| `laboratory` | lab, laboratory, science, library, study |
| `machine` | workshop, engineering, engine, maintenance, industrial |
| `garden` | farm, garden, hydroponics, park, arboretum, forest, field, grass, flowers |
| `blue-deck` | observation, foyer |
| `bridge` | bridge, command, control, operations |
| `reactor` | reactor, core, power |
| `cargo` | cargo, storage, warehouse, hold, cellar, vault |
| `mess` | mess, restaurant, cafe, galley, kitchen, inn |
| `bar` | bar, market, shop, club, casino, promenade |
| `airlock` | dock, port, airlock, gate |
| `lift` | lift, elevator, transporter, teleporter |
| `brig` | prison, brig, cell, jail |
| `hangar` | hangar, bay, shuttle, landing |
| `door` | door, doorway, hatch |
| `porthole` | porthole, window |
| `wall` | mountain, rock, wall, bulkhead, hull |
| `strip` | path, road, tube, conduit |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Frontier World

A colony on another world, with domes, landing pads, mesas and strange plants.

![A colony on another world, with domes, landing pads, mesas and strange plants.](shots/frontier.webp)

Palettes: Night, Ice world, Green world, Otherworld.

For a sky effect: Skiffs, Sky rays.

Four places in a square are drawn as one large picture for: `wreck`, `port`, `base`.

On a map of rooms: rooms are paved lots joined by roads, with domes and spires between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow, scrub |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `salt` | ice, snow, salt, flats, dry-lake |
| `mesa` | badlands, cliffs, mesa, canyon |
| `crystals` | crystal, crystals, mine |
| `farm` | farmland, farm, vaporator, vaporators |
| `wreck` | ruins, ruin, wreck, wreckage |
| `village` | village, hamlet, settlement, homestead |
| `rock` | mountain, mountains, peak, rock |
| `paving` | paving, plaza, square |
| `city` | city, town, market, colony |
| `port` | harbour, port, spaceport, starport, landing |
| `base` | castle, base, fort, outpost |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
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
| `road` | road, path, trail, street |
| `bridge` | road, path, trail, street |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Neon City

Towers and bars under neon signs, slums, a rail line and flying cars.

![Towers and bars under neon signs, slums, a rail line and flying cars.](shots/neon-city.webp)

Palettes: Wet night, Dawn, Otherworld.

For a sky effect: Flying cars.

Four places in a square are drawn as one large picture for: `corp`.

On a map of rooms: rooms are squares joined by roads, with towers, slums, bars and lamps between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, harbour, canal |
| `waste` | beach, sand, shore, desert, wasteland, hills, hill, plains, plain, field, rock, mountain, mountains |
| `park` | grass, meadow, forest, wood, woods, park, garden |
| `paving` | plaza, square, paving, parking |
| `city` | city, town, apartments, downtown, offices |
| `slum` | village, residential, slum, slums, undercity |
| `bar` | bar, shop, shops, club, restaurant, arcade |
| `market` | market, bazaar, stalls |
| `corp` | tower, hall, palace, government, corporation, corp |
| `pad` | port, pad, landing, airport |
| `works` | docks, factory, works, industry, plant |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `inn` | inn, tavern, pub, hotel |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `temple` | temple, church, shrine, chapel |
| `barracks` | barracks, guard, garrison, police |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `tower-north` | tower-north |
| `slum-north` | slum-north |
| `bar-north` | bar-north |
| `boat` | boat, boats, ship, ships |
| `road` | road, street, highway, path, trail |
| `bridge` | road, street, highway, path, trail |
| `rail` | rail, train, tram, metro |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Neon Row

The streets of a neon city, drawn large enough to walk from room to room: stacked homes, noodle bars, towers and wet asphalt. Buildings of several rooms have a roof that opens when you step inside.

![The streets of a neon city, drawn large enough to walk from room to room: stacked homes, noodle bars, towers and wet asphalt. Buildings of several rooms have a roof that opens when you step inside.](shots/neon-row.webp)

Palettes: Night, Rain, Smog, Clear day.

For a sky effect: Drones, Rain.

On a map of rooms: rooms joined by exits, with an indoor terrain such as `inside`, make a building with a level roof: homes, shops, offices or works. The insides are drawn with Neon Row Rooms. A room with a building's landmark, such as `hospital`, and an outdoor terrain gets the whole building in one picture.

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
| `noodles` | restaurant, diner, cafe, canteen, food-court |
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
| `charger` | gas-station, petrol-station, service-station, fuel |
| `cars` | car, cars, vehicle, taxi |
| `yard` | street-furniture |
| `lot` | parking, parking-lot, car-park |
| `patch` | allotment, back-garden, backyard, kitchen-garden |
| `playground` | playground, play-park, camp |
| `graves` | graveyard, cemetery, graves, tomb |
| `market` | market, bazaar, farmers-market, fair |
| `fountain` | fountain, monument, memorial, statue |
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

## Neon Row Rooms

The rooms inside the buildings of Neon Row: sleeping capsules, a noodle bar, a night club, a clinic, a data library, a workshop for hoverbikes and more.

![The rooms inside the buildings of Neon Row: sleeping capsules, a noodle bar, a night club, a clinic, a data library, a workshop for hoverbikes and more.](shots/neon-row-rooms.webp)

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
| `dance` | dance-floor |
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

## Cloud Colony

A colony that floats over a giant planet: platforms, domes, landing pads and refineries in a pink and amber sky.

![A colony that floats over a giant planet: platforms, domes, landing pads and refineries in a pink and amber sky.](shots/cloud-colony.webp)

Palettes: Night, Ice giant, Storm.

For a sky effect: Skiffs, Gas rays.

Four places in a square are drawn as one large picture for: `grating`, `capital`, `biodome`, `pad`, `aerostat`.

On a map of rooms: rooms are platforms held up by engines, joined by bridges, with homes, clouds and balloon stations between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `sky` | air, sky, void, water, sea, ocean |
| `cloud` | cloud, clouds, fog, mist |
| `water` | lake, river, pond, stream, pool |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow, park, garden |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods, jungle |
| `thunderhead` | thunderhead, column |
| `rock` | mountain, mountains, peak, rock, asteroid |
| `grating` | mine, grating, factory, works, refinery |
| `deck` | paving, plaza, square, street, market, floor, deck, platform |
| `homes` | village, hamlet, settlement, home, house, colony, habitat |
| `city` | city, town, office |
| `capital` | capital, headquarters |
| `biodome` | farm, biodome, dome, greenhouse, hydroponics |
| `pad` | harbour, port, dock, pad, landing, spaceport, airport |
| `dish` | dish, antenna, radio, sensor, observatory |
| `reactor` | reactor, generator, power, portal, gate |
| `aerostat` | aerostat, balloon, island, islands, islet, station |
| `ship` | ship, ships, shuttle, skiff, airship, boat |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `temple` | temple, church, shrine, chapel |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire, lookout |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `tube` | tube, rail, railway, train, tram |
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
| Neon rain | Rain that catches blue and pink light, for a city at night. |
| Spores | Pale spores rise and wander. |
| Meteors | Burning streaks cross and come down. |

In the game:

```
&MAP`EFFECT`AIR Westmarch={"kind":"tiles-scifi/neon-rain"}
```

The pictures are original to this package.

Uninstalling removes the sets, and maps that used them are drawn plain.
