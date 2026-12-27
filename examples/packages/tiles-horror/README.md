![Horror Tiles logo](logo.webp)

# Horror Tiles

A moor with bare woods, graveyards and a manor, a foggy town with rooms inside its buildings, and dead land in a stormy sky, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-horror/gothic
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

## Gothic Moor

Moors, bare woods, graveyards and a manor on the hill.

![Moors, bare woods, graveyards and a manor on the hill.](shots/gothic.webp)

Palettes: Night, Blood moon, Otherworld.

For a sky effect: Bats, Will-o'-the-wisps.

Four places in a square are drawn as one large picture for: `manor`.

On a map of rooms: rooms are street corners joined by cobbled streets, with crooked cottages and lamps between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `marsh` | swamp, marsh, bog, fen |
| `dead-wood` | dead-forest, haunted, blight |
| `graveyard` | graveyard, cemetery, graves, barrow |
| `crypt` | crypt, tomb, mausoleum |
| `village` | town, village, hamlet, settlement |
| `manor` | manor, castle, estate, asylum |
| `church` | church, chapel, cathedral, abbey |
| `rock` | mountain, mountains, peak, rock |
| `paving` | city, street, plaza, square, paving |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, market, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `boat` | boat, boats, ship, ships |
| `road` | road, path, trail |
| `bridge` | road, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Candle Lane

A town of slate roofs, gas lamps and fog, drawn large enough to walk from room to room: crooked timber houses, a church and its graves, a laboratory with a lightning rod and a circus that came by night. Buildings of several rooms have a roof that opens when you step inside.

![A town of slate roofs, gas lamps and fog, drawn large enough to walk from room to room: crooked timber houses, a church and its graves, a laboratory with a lightning rod and a circus that came by night. Buildings of several rooms have a roof that opens when you step inside.](shots/candle-lane.webp)

Palettes: Night, Thick fog, Blood moon, Old photograph.

For a sky effect: Ravens, Bats.

On a map of rooms: rooms joined by exits, with an indoor terrain such as `inside`, make a building: a timber or brick house with a slate roof, or a shop, a public hall or a works with a level one. The insides are drawn with Candle Lane Rooms. A room with a building's landmark, such as `church`, and an outdoor terrain gets the whole building in one picture.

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
| `paving` | city, square, courtyard, plaza, paving, floor |
| `home` | home, house, houses, cottage, residential, town, village, suburb, suburbs, building |
| `villa` | villa, estate, mansion, haunted-house |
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
| `barracks` | barracks, garrison, armory, armoury, bunker, castle, fort, fortress |
| `prison` | prison, jail, cells, asylum |
| `laboratory` | laboratory, lab, observatory, antenna |
| `farm-yard` | stable, stables, barn, farmhouse, ranch, greenhouse, nursery, florist |
| `temple` | temple, church, chapel, shrine, cathedral, mosque, synagogue |
| `tower` | tower, water-tower, spire, lighthouse, radio |
| `arena` | arena, stadium, sports, circus, carnival, fairground |
| `baths` | baths, bathhouse, gym, spa, swimming-pool |
| `cars` | car, cars, vehicle, taxi, wreck, cart, wagon, hearse, parking, parking-lot, car-park |
| `yard` | street-furniture |
| `patch` | allotment, back-garden, backyard, kitchen-garden |
| `playground` | playground, play-park, camp |
| `graves` | graveyard, cemetery, graves |
| `vault` | tomb, mausoleum, crypt |
| `market` | market, bazaar, farmers-market, fair |
| `fountain` | fountain, well |
| `monument` | monument, memorial, triumphal-arch, statue, gate |
| `gallows` | gallows, scaffold |
| `lamps` | lamp, lantern, streetlight, street-lamp, torch |
| `street-trees` | street-tree, arcade-of-trees |
| `dock` | harbour, harbor, port, dock, docks, pier, marina |
| `boats` | boat, boats, ship, ships |
| `ruins` | ruins, ruin, rubble |
| `cave` | cave, cavern, tunnel, mine, underground, catacomb, sewer, dungeon, subway |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `road` | road, street, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `bridge` | bridge |

## Candle Lane Rooms

The rooms inside the buildings of Candle Lane, by candlelight: a parlour with a piano, a laboratory with a patient, a crypt, an attic full of sheets, a séance table, a throne room and more.

![The rooms inside the buildings of Candle Lane, by candlelight: a parlour with a piano, a laboratory with a patient, a crypt, an attic full of sheets, a séance table, a throne room and more.](shots/candle-lane-rooms.webp)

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
| `paper` | patterned-carpet |
| `check` | checkered-floor |
| `rug` | blue-carpet |
| `stone` | stone-floor |
| `dark` | dark-boards |
| `tiles` | tiled-floor |
| `brick` | brick-floor |
| `earth` | earth-floor |
| `red` | red-carpet |
| `straw` | straw-floor |
| `grave` | grave-slabs |
| `sand` | sand-floor |
| `green` | green-carpet |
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
| `ward` | hospital, clinic, healer, infirmary, surgery, sickroom, morgue, asylum |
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
| `storage` | warehouse, storage, storeroom, cellar, basement, vault, dock, port, harbour, harbor |
| `attic` | attic, loft, haunted-room |
| `gym` | arena, stadium, sports, gym, dojo, court, circus, carnival |
| `theatre` | theatre, theater, cinema, playhouse, stage, auditorium |
| `chapel` | temple, church, shrine, chapel, cathedral, mosque, synagogue |
| `crypt` | crypt, tomb, mausoleum, catacomb, ossuary |
| `ritual` | ritual-chamber, ritual-room, seance, sanctum, witch, coven |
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

## Storm Sky

Islands of dead land among thunderclouds, with lightning, graveyards, broken towers, a castle and a ghost ship.

![Islands of dead land among thunderclouds, with lightning, graveyards, broken towers, a castle and a ghost ship.](shots/storm-sky.webp)

Palettes: Night, Blood storm, Otherworld.

For a sky effect: Ravens, Ghosts.

Four places in a square are drawn as one large picture for: `castle`, `island`, `ship`.

On a map of rooms: rooms are broken stone squares that hang in the air, joined by plank bridges, with old houses, clouds and small islands between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `sky` | air, sky, void, water, sea, ocean |
| `cloud` | cloud, clouds, fog, mist |
| `water` | lake, river, pond, stream, swamp, marsh, pool |
| `storm` | storm, lightning, thunder, thunderhead, danger |
| `eye` | eye, horror, watcher |
| `sand` | beach, sand, shore, waste |
| `grass` | field, grass, plains, plain, grassland, meadow, farm |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods, jungle |
| `graves` | tomb, graveyard, graves, cemetery |
| `village` | village, hamlet, settlement |
| `rock` | mountain, mountains, peak, rock |
| `paving` | paving, plaza, square, street, market, floor |
| `city` | city, town, home, house |
| `church` | temple, church, shrine, chapel |
| `castle` | castle, keep, fort, palace, manor, haunted |
| `ruins` | ruins, ruin, dungeon |
| `altar` | altar, ritual, portal, gate, door |
| `island` | island, islands, floating, islet |
| `ship` | harbour, port, dock, ship, ships, airship, boat, wreck |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, town-hall |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire, lookout |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate |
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
| Grave mist | Low mist creeps over the ground, with faint lights in it. |
| Blood rain | Red rain under a dark sky. |

In the game:

```
&MAP`EFFECT`AIR Westmarch={"kind":"tiles-horror/grave-mist"}
```

The pictures are original to this package.

Uninstalling removes the sets, and maps that used them are drawn plain.
