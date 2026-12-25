![Adventure Tiles logo](logo.webp)

# Adventure Tiles

A lost jungle and a wasteland, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-adventure/lost-jungle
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

## Lost Jungle

Jungle, a stepped temple, ruins, huts and a volcano.

![Jungle, a stepped temple, ruins, huts and a volcano.](shots/lost-jungle.webp)

Palettes: Night, Otherworld.

For a sky effect: Parrots, Butterflies.

Four places in a square are drawn as one large picture for: `pyramid`, `volcano`.

On a map of rooms: rooms are clearings joined by paths, with jungle around them.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | light-forest, thicket |
| `jungle` | jungle, forest, wood, woods, rainforest |
| `swamp` | swamp, marsh, bog, mangrove |
| `palms` | palm, palms, oasis, coast |
| `ruins` | ruins, ruin |
| `idol` | idol, statue, shrine |
| `pyramid` | pyramid, temple, tomb |
| `village` | village, hamlet, settlement, town, city |
| `camp` | camp, campfire, expedition |
| `volcano` | volcano, crater |
| `rock` | mountain, mountains, rock, peak |
| `paving` | plaza, square, paving, causeway |
| `road` | road, path, trail |
| `bridge` | road, path, trail |

## Wasteland

Cracked desert, ruined towers, scrap towns and wrecks on a broken road.

![Cracked desert, ruined towers, scrap towns and wrecks on a broken road.](shots/wasteland.webp)

Palettes: Night, Fallout, Otherworld.

For a sky effect: Vultures, Tumbleweed.

Four places in a square are drawn as one large picture for: `fort`.

On a map of rooms: rooms are stops along cracked roads, with shacks and scrap between them.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, dunes |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | forest, wood, woods |
| `cracked` | wasteland, desert, badlands, barren, dry-lake |
| `dead` | dead-forest, burned, blight |
| `craters` | crater, craters, glow |
| `scrap` | scrap, junk, junkyard, dump |
| `wrecks` | wreck, wrecks |
| `pump` | pump, fuel, outpost |
| `village` | village, town, camp, settlement, shacks |
| `fort` | fort, castle, stronghold, base |
| `rock` | mountain, mountains, rock, peak |
| `slab` | paving, plaza, square, parking |
| `city` | city, downtown |
| `rubble` | ruins, ruin, rubble |
| `road` | road, highway, street |
| `trail` | path, trail |
| `bridge` | road, highway, street, path, trail |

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
