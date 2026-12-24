![Fantasy Tiles logo](logo.webp)

# Fantasy Tiles

Pixel art lands, caverns and dungeons, a painted land, a blossom valley and islands in the void, for painted World maps. It comes with the World map package.

To use a set, open a painted map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-fantasy/overworld
```

A terrain type of your own is drawn as one of a set's grounds when the map's legend says so:

```
&MAP`LEGEND`SHRINE`TILE Westmarch=<ground>
```

A type the set does not know stays plain.

## Overworld

Coasts, forests, hills and mountains with towns, castles and roads, in four seasons.

![Coasts, forests, hills and mountains with towns, castles and roads, in four seasons.](shots/overworld.webp)

Palettes: Autumn, Winter, Night.

For a sky effect: Gulls, Crows, Falling leaves, Snow.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `village` | village, town, hamlet, settlement |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, rock, peak |
| `paving` | city, street, plaza, square, paving |
| `road` | road, path, trail |
| `lane` | road, path, trail |
| `bridge` | road, path, trail |

## Painted Land

Painted land in full colour that blends from one ground into the next, for a map that should not look like pixel art.

![Painted land in full colour that blends from one ground into the next, for a map that should not look like pixel art.](shots/land.webp)

Palettes: Autumn, Winter, Night.

For a sky effect: Gulls, Crows, Dragon, Falling leaves.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `village` | village, hamlet, settlement |
| `town` | town |
| `forest` | forest, wood, woods, jungle |
| `rock` | mountain, mountains, rock, peak |
| `cliffs` | cliff, cliffs, plateau, mesa |
| `paving` | city, street, plaza, square, paving |
| `road` | road, path, trail |
| `bridge` | road, path, trail |

## Cavern

Caves with torches, lava, crystals and glowing mushrooms.

![Caves with torches, lava, crystals and glowing mushrooms.](shots/cavern.webp)

For a sky effect: Bats, Dripping water.

| Drawn as | Terrain types |
|---|---|
| `chasm` | chasm, pit, abyss, void |
| `lava` | lava, magma |
| `pool` | water, pool, lake, river, stream |
| `floor` | cave, floor, cavern, tunnel, ground |
| `torch` | torch, camp, campfire |
| `mushrooms` | mushroom, mushrooms, fungus |
| `crystals` | crystal, crystals, gem, gems |
| `stalagmites` | stalagmite, stalagmites, rubble |
| `rock` | rock, wall, stone |
| `path` | path, road, trail |
| `planks` | path, road, trail |

## Dungeon

Rooms and passages of stone, with torches, tombs, cells, a treasury and a throne.

![Rooms and passages of stone, with torches, tombs, cells, a treasury and a throne.](shots/dungeon.webp)

Palettes: Torchlight, Frozen halls, Otherworld.

For a sky effect: Bats, Wisps.

Four places in a square are drawn as one large picture for: `throne`.

| Drawn as | Terrain types |
|---|---|
| `pit` | pit, chasm, abyss, void |
| `lava` | lava, fire, magma |
| `water` | water, river, lake, sewer, pool |
| `cave` | cave, cavern, tunnel, mine |
| `floor` | floor, corridor, passage, room, dungeon, ruins |
| `moss` | garden, moss, overgrown, swamp |
| `hall` | hall, great-hall, plaza |
| `fungus` | forest, mushrooms, fungus |
| `treasury` | treasure, treasury, vault, hoard |
| `crypt` | crypt, tomb, grave, catacomb |
| `cells` | cell, prison, jail, gaol |
| `throne` | throne, court, boss |
| `altar` | altar, shrine, temple, chapel |
| `armoury` | armoury, armory, barracks, guard |
| `library` | library, study, archive, laboratory |
| `trap` | trap, spikes |
| `stairs` | stairs, entrance, exit |
| `door` | door, gate |
| `portal` | portal, teleporter, rift |
| `wall` | wall, rock, mountain, stone |
| `bridge` | path, road, trail, bridge |
| `runner` | path, road, trail |

## Blossom Valley

Rice fields, bamboo, blossom trees, pagodas and a red gate by the sea.

![Rice fields, bamboo, blossom trees, pagodas and a red gate by the sea.](shots/blossom.webp)

Palettes: Night, Otherworld.

For a sky effect: Petals, Cranes.

Four places in a square are drawn as one large picture for: `castle`.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | forest, wood, woods |
| `rice` | rice, paddy, farm, farmland, field-wet |
| `cherry` | cherry, blossom, orchard, grove |
| `maple` | maple, autumn |
| `bamboo` | bamboo, jungle |
| `pond` | pond, lilies, garden |
| `village` | village, hamlet, settlement |
| `shrine` | shrine, temple, church |
| `gate` | gate, torii |
| `pagoda` | pagoda, tower, monastery |
| `castle` | castle, palace, fortress |
| `rock` | mountain, mountains, rock, peak |
| `paving` | plaza, square, paving, street |
| `city` | city, town, market |
| `road` | road, path, trail |
| `bridge` | road, path, trail |

## Far Shores

Islands in the void with floating rocks, spiral houses and an eye on a tower.

![Islands in the void with floating rocks, spiral houses and an eye on a tower.](shots/far-shores.webp)

Palettes: Night, Fever, Otherworld.

For a sky effect: Sky whales, Lanterns.

Four places in a square are drawn as one large picture for: `watcher`, `island`.

| Drawn as | Terrain types |
|---|---|
| `void` | void, sky, abyss, nothing, astral, dream |
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | forest, wood, woods |
| `mushrooms` | mushroom, mushrooms, fungus, swamp, marsh |
| `spires` | crystal, crystals, spire, spires, ice |
| `door` | door, gate, portal, rift |
| `stairs` | stairs, ruins, ruin, tower |
| `watcher` | watcher, temple, shrine, oracle, castle, palace |
| `village` | village, hamlet, settlement |
| `rock` | mountain, mountains, rock, peak |
| `paving` | paving, plaza, square, street |
| `city` | city, town, market |
| `island` | island, islands, floating |
| `road` | road, path, trail |
| `bridge` | road, path, trail |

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
