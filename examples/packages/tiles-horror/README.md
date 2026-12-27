![Horror Tiles logo](logo.webp)

# Horror Tiles

A moor with bare woods, graveyards and a manor, and dead land in a stormy sky, for World maps. It comes with the World map package.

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
