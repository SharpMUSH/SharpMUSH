![Modern Tiles logo](logo.webp)

# Modern Tiles

A present-day city and the rooms of a great house, for World maps. It comes with the World map package.

To use a set, open a map on the World map page, choose **Edit map**, pick the set under **Tile set** in the map's settings, and apply. The map shows each choice before it is applied. In the game, name the set on the map:

```
&MAP`TILES Westmarch=tiles-modern/city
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

## City

Streets with crossings and lamps, office towers, shops, houses, parks and a harbour.

![Streets with crossings and lamps, office towers, shops, houses, parks and a harbour.](shots/city.webp)

Palettes: Night, Noir.

For a sky effect: Pigeons.

On a map of rooms: rooms are squares joined by roads, with towers, shops, lamps and street trees between them.

| Drawn as | Terrain types |
|---|---|
| `water` | water, river, lake, sea, ocean, harbour, canal |
| `sand` | sand, beach, shore |
| `grass` | grass, plains, plain, meadow, park, garden |
| `field` | field, farm, farmland |
| `hills` | hill, hills, highland |
| `suburb` | village, suburb, suburbs, residential, houses |
| `forest` | forest, wood, woods |
| `rock` | mountain, mountains, rock, peak |
| `lot` | parking, lot, garage |
| `paving` | plaza, square, paving, street-market |
| `city` | city, town, downtown, offices, apartments |
| `shops` | shop, shops, mall, market, bar, club, restaurant, diner |
| `works` | factory, warehouse, industry, industrial, docks, dock, plant |
| `church` | church, chapel, cathedral, temple |
| `hospital` | hospital, clinic |
| `school` | school, university, library, museum |
| `hall` | hall, courthouse, government, bank, police |
| `road` | road, street, highway, avenue, path |
| `road-bridge` | road, street, highway, avenue, path |
| `rail` | rail, railway, tracks, train, tram |

## Manor House

The rooms of a great house and its garden: a library, a dining room, a grand staircase, a cellar and a hedge maze.

![The rooms of a great house and its garden: a library, a dining room, a grand staircase, a cellar and a hedge maze.](shots/manor-house.webp)

Palettes: Evening, Old photograph, Otherworld.

For a sky effect: Moths, Dust in the light.

Four places in a square are drawn as one large picture for: `dining`, `stairs`.

On a map of rooms: rooms are the rooms of the house, joined by hallways, with the garden around the house.

| Drawn as | Terrain types |
|---|---|
| `lawn` | garden, grass, park, plains, outside |
| `maze` | hedge, maze, forest |
| `fountain` | fountain, water, pond |
| `rosebed` | flowers, conservatory, greenhouse |
| `floor` | hall, hallway, corridor, passage, room, foyer, gallery |
| `rug` | parlour, parlor, lounge, drawing-room, sitting-room |
| `green` | library, archive |
| `tiled` | kitchen, pantry, scullery |
| `stone` | cellar, basement, vault, crypt |
| `study` | study, office |
| `bedroom` | bedroom, bedchamber, guest-room, nursery |
| `bathroom` | bathroom, bath, washroom |
| `hearth` | hearth, fireplace, smoking-room |
| `dining` | dining, dining-room, ballroom, banquet |
| `stairs` | stairs, staircase, stairway |
| `wall` | wall, rock, mountain |
| `gravel` | path, drive, road, trail |
| `runner` | path, drive, road, trail |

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
