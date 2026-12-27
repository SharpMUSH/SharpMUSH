![Fantasy Tiles logo](logo.webp)

# Fantasy Tiles

Pixel art lands, streets with houses to step into, caverns and dungeons, a painted land, a walled city, a blossom valley, islands in the void and cities in the sky, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-fantasy/overworld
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

In the 2.5D and 3D views, most buildings and furniture are solid, so you can turn the map and see their sides and backs. Trees, people, round towers and houses drawn at an angle are flat pictures that face you. So are most buildings of Overworld.

## Overworld

Coasts, forests, hills and mountains with towns, castles and roads, in four seasons.

![Coasts, forests, hills and mountains with towns, castles and roads, in four seasons.](shots/overworld.webp)

Palettes: Autumn, Winter, Night.

For a sky effect: Gulls, Crows, Falling leaves, Snow.

On a map of rooms: rooms are street corners in a town, joined by paved streets, with rows of cottages, gardens, lamps and boats between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `village` | town, village, hamlet, settlement |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, peak, rock |
| `paving` | city, street, plaza, square, paving |
| `home` | home, house, cottage, residence |
| `shop` | shop, shops, store |
| `bakery` | kitchen, bakery |
| `apothecary` | apothecary, healer, alchemist |
| `inn` | inn, tavern, pub |
| `smithy` | smithy, forge, blacksmith |
| `mill` | mill, windmill |
| `temple` | temple, church, chapel, shrine |
| `hall` | hall, town-hall, guildhall |
| `market` | market, marketplace, bazaar |
| `fountain` | fountain |
| `well` | well |
| `statue` | statue, monument |
| `lighthouse` | lighthouse |
| `boat` | boat, boats, ship, ships |
| `lamps` | lamp, lamps |
| `cottages` | houses, cottages |
| `garden` | farm, garden, gardens |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `library` | library, archive, study |
| `barracks` | barracks, guard, garrison |
| `tower` | tower, spire, lookout |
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

## Painted Land

Painted land in full colour that blends from one ground into the next, for a map that should not look like pixel art.

![Painted land in full colour that blends from one ground into the next, for a map that should not look like pixel art.](shots/land.webp)

Palettes: Autumn, Winter, Night.

For a sky effect: Gulls, Crows, Dragon, Falling leaves.

On a map of rooms: rooms are street corners joined by roads, with houses and fenced plots between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean |
| `sand` | beach, sand, shore, desert |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `village` | village, hamlet, settlement |
| `town` | town |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, peak, rock |
| `cliffs` | cliff, cliffs, plateau, mesa |
| `paving` | city, street, plaza, square, paving |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, market, shops |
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
| `road` | road, path, trail |
| `bridge` | road, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Walled City

A city inside its wall, close enough that each place is a row of houses, a market, a fountain or a street.

![A city inside its wall, close enough that each place is a row of houses, a market, a fountain or a street.](shots/walled-city.webp)

Paint `houses` in blocks. Neighbouring places join into rows, with roofs that go on round the corners. Leave `flowers` or `garden` inside a block for a courtyard.

Palettes: Autumn, Winter, Night.

For a sky effect: Gulls, Crows, Dragon, Falling leaves.

On a map of rooms: rooms are street corners joined by cobbled streets, with rows of houses along them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean |
| `sand` | beach, sand, shore, desert |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, peak, rock |
| `cliffs` | cliff, cliffs, plateau, mesa |
| `paving` | city, street, plaza, square, paving |
| `village` | houses, house, home, residence, village, town, hamlet, settlement |
| `cottages` | cottage, cottages |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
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
| `market` | market, marketplace, bazaar, stall, stalls |
| `fountain` | fountain |
| `well` | well |
| `statue` | statue, monument |
| `lamp` | lamp, lamppost, streetlight |
| `garden` | garden, gardens, park |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `boat` | boat, boats, ship, ships |
| `road` | road, path, trail |
| `street` | road, path, trail |
| `bridge` | road, path, trail |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-street` | alley |
| `avenue-street` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |

## Cavern

Caves with torches, lava, crystals and glowing mushrooms.

![Caves with torches, lava, crystals and glowing mushrooms.](shots/cavern.webp)

For a sky effect: Bats, Dripping water.

On a map of rooms: rooms are caves joined by tunnels, with solid rock around them.

| Drawn as | Terrain types |
|---|---|
| `chasm` | void, chasm, pit, abyss |
| `lava` | lava, magma |
| `pool` | water, lake, river, stream, pool |
| `floor` | cave, cavern, tunnel, floor, ground, room, hall, corridor, passage |
| `torch` | torch, camp, campfire |
| `mushrooms` | mushroom, mushrooms, fungus, forest |
| `crystals` | crystal, crystals, gem, gems |
| `stalagmites` | rubble, stalagmite, stalagmites |
| `rock` | rock, stone, wall |
| `path` | path, road, trail |
| `planks` | path, road, trail |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Dungeon

Rooms and passages of stone, with torches, tombs, cells, a treasury and a throne.

![Rooms and passages of stone, with torches, tombs, cells, a treasury and a throne.](shots/dungeon.webp)

Palettes: Torchlight, Frozen halls, Otherworld.

For a sky effect: Bats, Wisps.

Four places in a square are drawn as one large picture for: `throne`.

On a map of rooms: rooms are stone chambers joined by corridors.

| Drawn as | Terrain types |
|---|---|
| `pit` | void, pit, chasm, abyss |
| `lava` | lava, magma, fire |
| `water` | water, river, lake, sewer, pool |
| `cave` | cave, cavern, tunnel, mine |
| `floor` | floor, room, corridor, passage, dungeon, ruins, side-door |
| `moss` | swamp, garden, moss, overgrown |
| `hall` | hall, plaza, great-hall |
| `fungus` | forest, mushrooms, fungus |
| `treasury` | vault, treasure, treasury, hoard |
| `crypt` | crypt, tomb, catacomb, grave |
| `cells` | prison, cell, cells, jail, gaol |
| `throne` | throne, court, boss |
| `altar` | temple, shrine, chapel, altar |
| `armoury` | barracks, guard, armoury, armory |
| `library` | library, study, archive, laboratory |
| `trap` | trap, spikes |
| `steps-up` | stairs, stairs-up, upstairs, entrance, exit |
| `steps-down` | stairs-down, downstairs |
| `door` | door, gate |
| `portal` | portal, teleporter, rift |
| `doorway` | doorway |
| `wall` | rock, stone, mountain, wall |
| `bridge` | path, road, trail, bridge |
| `runner` | path, road, trail |

## Blossom Valley

Rice fields, bamboo, blossom trees, pagodas and a red gate by the sea.

![Rice fields, bamboo, blossom trees, pagodas and a red gate by the sea.](shots/blossom.webp)

Palettes: Night, Otherworld.

For a sky effect: Petals, Cranes.

Four places in a square are drawn as one large picture for: `castle`.

On a map of rooms: rooms are street corners joined by paved streets, with houses, blossom trees and lanterns between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `rice` | farmland, farm, rice, paddy, field-wet |
| `cherry` | cherry, blossom, orchard, grove |
| `maple` | maple, autumn |
| `bamboo` | jungle, bamboo |
| `pond` | pond, lilies, garden |
| `village` | village, hamlet, settlement |
| `shrine` | temple, shrine, church |
| `gate` | gate, torii |
| `pagoda` | tower, pagoda, monastery |
| `castle` | castle, fortress, palace |
| `rock` | mountain, mountains, peak, rock |
| `paving` | plaza, square, paving, street |
| `city` | city, town, market |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate |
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

## Far Shores

Islands in the void with floating rocks, spiral houses and an eye on a tower.

![Islands in the void with floating rocks, spiral houses and an eye on a tower.](shots/far-shores.webp)

Palettes: Night, Fever, Otherworld.

For a sky effect: Sky whales, Lanterns.

Four places in a square are drawn as one large picture for: `watcher`, `island`.

On a map of rooms: rooms are street corners joined by roads, with spiral houses between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `void` | void, sky, abyss, nothing, astral, dream |
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods |
| `mushrooms` | swamp, marsh, mushroom, mushrooms, fungus |
| `spires` | crystal, crystals, spire, ice, spires |
| `door` | door, gate, portal, rift |
| `stairs` | ruins, ruin, stairs |
| `watcher` | shrine, watcher, oracle |
| `village` | village, hamlet, settlement |
| `rock` | mountain, mountains, peak, rock |
| `paving` | paving, plaza, square, street |
| `city` | city, town, market |
| `island` | island, islands, floating |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, palace, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `tower` | tower |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `castle` | castle, fort, fortress, keep |
| `temple` | temple, church, chapel |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate |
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

## Skylands

Green islands and marble cities in a blue sky, with banks of cloud, waterfalls, rainbow bridges and flying ships.

![Green islands and marble cities in a blue sky, with banks of cloud, waterfalls, rainbow bridges and flying ships.](shots/skylands.webp)

Palettes: Night, Sunset, Storm.

For a sky effect: Gulls, Dragons.

Four places in a square are drawn as one large picture for: `temple`, `castle`, `island`, `ship`.

On a map of rooms: rooms are marble squares that hang in the air, joined by paths and bridges, with houses, clouds and small ships between them. A `gatehouse` room puts a wall around the town.

| Drawn as | Terrain types |
|---|---|
| `sky` | air, sky, void, water, sea, ocean |
| `cloud` | cloud, clouds, fog, mist |
| `water` | lake, river, pond, stream, pool, waterfall |
| `sand` | beach, sand, shore |
| `grass` | field, grass, plains, plain, grassland, meadow, farmland, crops |
| `hills` | hills, hill, highland |
| `forest` | forest, wood, woods, jungle |
| `village` | village, hamlet, settlement, farm |
| `mill` | mill, windmill |
| `nest` | nest, lair, den, eyrie |
| `rock` | mountain, mountains, peak, rock |
| `paving` | paving, plaza, square, street, market, floor |
| `city` | city, town, home, house |
| `tower` | tower, spire, wizard |
| `temple` | temple, shrine, church, oracle |
| `castle` | castle, fort, keep, palace |
| `gate` | gate, portal, door, rift |
| `island` | island, islands, floating, islet |
| `ship` | harbour, port, dock, ship, ships, airship, boat |
| `flowers` | flowers, flowerbed, wildflowers, heath |
| `bushes` | bushes, shrubs, scrub, undergrowth, heathland |
| `desert` | desert, dunes |
| `inn` | inn, tavern, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `library` | library, archive, study |
| `hall` | hall, town-hall, manor |
| `barracks` | barracks, guard, garrison |
| `stable` | stable, stables |
| `prison` | prison, jail |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `house-north` | house-north |
| `house-east` | house-east |
| `house-west` | house-west |
| `rainbow` | rainbow |
| `road` | road, path, trail |
| `bridge` | road, path, trail, bridge |
| `alley` | alley |
| `avenue` | avenue, boulevard |
| `alley-bridge` | alley |
| `avenue-bridge` | avenue, boulevard |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |

## Oak and Thatch

Cobbled streets, woods and farmland seen close up, with timber houses whose roof comes off when you step in.

![Cobbled streets, woods and farmland seen close up, with timber houses whose roof comes off when you step in.](shots/oak-and-thatch.webp)

Palettes: Night, Autumn, Winter.

For a sky effect: Swallows, Leaves.

On a map of rooms: rooms outdoors are squares, woods and fields, joined by streets and paths. Rooms with an indoor terrain, such as `inside` or `kitchen`, share one roof when exits join them. The roof is thatch, tiles, shingles or slate. A player in one of the rooms sees the inside of that building, drawn with Oak and Thatch Rooms, and roofs on the others. A `gatehouse` room puts a wall around the town.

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
| `paving` | city, street, square, plaza, paving, floor |
| `home` | home, house, houses, cottage, residential, apartments, town, village, settlement, hamlet, building |
| `inn` | inn, tavern, bar, pub, hotel |
| `shop` | shop, store, shops |
| `smithy` | smithy, forge, blacksmith, workshop |
| `temple` | temple, church, shrine, chapel |
| `library` | library, archive, study |
| `hall` | hall, palace, manor, government |
| `barracks` | barracks, guard, garrison, prison, jail |
| `stable` | stable, stables |
| `castle` | castle, fort, fortress, keep, stronghold |
| `tower` | tower, spire, lighthouse |
| `dock` | harbour, harbor, port, dock, docks, pier |
| `ruins` | ruins, ruin, rubble |
| `cave` | cave, cavern, tunnel, mine, underground, catacomb, crypt, tomb, sewer, dungeon |
| `yard` | yard |
| `patch` | allotment, kitchen-garden |
| `market` | market, bazaar |
| `fountain` | fountain, monument |
| `well` | well |
| `lamps` | lamp, lantern |
| `boats` | boat, boats, ship, ships |
| `steps-up` | stairs-up, upstairs |
| `steps-down` | stairs-down, downstairs |
| `town-wall` | wall, town-wall, rampart, palisade |
| `gatehouse` | gatehouse, city-gate, gate |
| `wall-tower` | wall-tower, turret, watchtower |
| `road` | road, path, trail |
| `lane` | road, path, trail |
| `span` | road, path, trail |
| `bridge` | bridge |
| `alley` | alley |
| `alley-lane` | alley |
| `alley-span` | alley |
| `avenue` | avenue, boulevard |
| `avenue-lane` | avenue, boulevard |
| `avenue-span` | avenue, boulevard |

## Oak and Thatch Rooms

Furnished rooms with timber floors: taprooms, kitchens, bedrooms, workshops, chapels and cells.

![Furnished rooms with timber floors: taprooms, kitchens, bedrooms, workshops, chapels and cells.](shots/oak-and-thatch-rooms.webp)

Palettes: Evening.

For a sky effect: Dust in the light.

On a map of rooms: rooms are furnished for what they are, with doors where exits join them. Use it alone for the map of one large building. Oak and Thatch uses it for what is under its roofs.

| Drawn as | Terrain types |
|---|---|
| `lawn` | garden, grass, field, park, outside, plains, meadow |
| `flowers` | flowers, flowerbed, farmland, farm |
| `forest` | forest, wood, woods, trees |
| `pond` | water, pond, river, lake, sea |
| `floor` | hall, hallway, corridor, passage, room, inside, floor, lobby, foyer, gallery, city, plaza, side-door |
| `flags` | flagstones |
| `earth` | earth-floor |
| `fine` | fine-floor |
| `rug` | carpet |
| `tiles` | kitchen-floor |
| `marble` | temple-floor |
| `tavern` | inn, tavern, bar, pub, taproom, dining, dining-room |
| `hearth` | home, house, houses, cottage, living-room, lounge, parlour, hearth, fireplace, common-room, town, village |
| `kitchen` | kitchen, scullery, pantry, bakery |
| `bedroom` | bedroom, quarters, bedchamber, guest-room, dormitory |
| `bath` | bath, bathroom, washroom, bathhouse |
| `forge` | smithy, forge, blacksmith, workshop, mine, factory |
| `shop` | shop, store, shops, market, trade |
| `shrine` | temple, church, shrine, chapel |
| `study` | library, archive, study, records, school |
| `throne` | hall-of-state, throne, throne-room, castle, palace, fort, fortress, keep, government, manor, town-hall, court, great-hall |
| `guard` | barracks, guard, garrison, armory, armoury, guardroom, tower, spire |
| `stall` | stable, stables, barn |
| `cellar` | cellar, vault, basement, storage, storeroom, warehouse, harbour, harbor, port, dock |
| `cells` | prison, jail, cell, brig, dungeon |
| `steps` | stairs, staircase, stairway, stairs-up, upstairs |
| `door` | door, doorway |
| `front-door` | front-door, entrance, porch, gate |
| `window` | window |
| `wall` | rock, mountain, wall |
| `steps-down` | stairs-down, downstairs |
| `path` | path, road, trail, street |

## Light, weather and air

The package adds these to the kinds of effect in a map's settings, for any map, painted with these sets or others:

| Kind | What it shows |
|---|---|
| Petals | Petals drift down on the wind. |
| Magic motes | Violet and gold sparks rise slowly from the ground. |
| Sunbeams | Shafts of light come down and fade again, with dust in them. |

In the game:

```
&MAP`EFFECT`AIR Westmarch={"kind":"tiles-fantasy/petals"}
```

The pictures are original to this package.

Uninstalling removes the sets, and maps that used them are drawn plain.
