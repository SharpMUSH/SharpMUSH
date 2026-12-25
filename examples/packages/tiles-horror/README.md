![Horror Tiles logo](logo.webp)

# Horror Tiles

A moor with bare woods, graveyards and a manor, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-horror/gothic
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

## Gothic Moor

Moors, bare woods, graveyards and a manor on the hill.

![Moors, bare woods, graveyards and a manor on the hill.](shots/gothic.webp)

Palettes: Night, Blood moon, Otherworld.

For a sky effect: Bats, Will-o'-the-wisps.

Four places in a square are drawn as one large picture for: `manor`.

On a map of rooms: rooms are street corners joined by cobbled streets, with crooked cottages and lamps between them.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, stream |
| `sand` | sand, beach, shore, desert |
| `grass` | grass, plains, plain, field, grassland, meadow |
| `hills` | hill, hills, highland |
| `forest` | forest, wood, woods |
| `marsh` | swamp, marsh, bog, fen |
| `dead-wood` | dead-forest, haunted, blight |
| `graveyard` | graveyard, cemetery, graves, barrow |
| `crypt` | crypt, tomb, mausoleum |
| `village` | village, town, hamlet, settlement |
| `manor` | manor, castle, estate, asylum |
| `church` | church, chapel, cathedral, abbey |
| `rock` | mountain, mountains, rock, peak |
| `paving` | city, street, plaza, square, paving |
| `road` | road, path, trail |
| `bridge` | road, path, trail |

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
