<!-- help-article
{
  "corpus": "help",
  "id": "world-tiles",
  "lookup": "world tiles",
  "aliases": ["tile pictures", "tile maps", "map`tiles"],
  "listedIn": ["@world"],
  "sections": [
    {"id": "list", "heading": "Sets that come with the map", "lookup": "world tile list", "aliases": ["tile set list"]},
    {"id": "example", "heading": "A small island", "lookup": "world tiles example", "aliases": ["map`seed"]},
    {"id": "types", "heading": "Terrain types", "lookup": "world tile types"},
    {"id": "standard", "heading": "Standard types", "lookup": "world standard types", "aliases": ["room types", "terrain types"]},
    {"id": "standard-landmarks", "heading": "Standard landmarks", "lookup": "world standard landmarks", "aliases": ["landmark types"]},
    {"id": "bridges", "heading": "Bridges, roads and rivers", "lookup": "world tile bridges", "aliases": ["world bridges", "world tile roads", "world tile rivers"]},
    {"id": "walls", "heading": "Town walls", "lookup": "world tile walls", "aliases": ["world walls", "town walls", "city walls"]},
    {"id": "wall-shapes", "heading": "Shapes of town walls", "lookup": "world tile wall shapes", "aliases": ["diagonal walls", "water gate"]},
    {"id": "gatehouse", "heading": "Walled towns", "lookup": "world tile gatehouse", "aliases": ["gatehouse", "world gates"]},
    {"id": "high-ground", "heading": "High ground", "lookup": "world tile heights", "aliases": ["world cliffs", "world hills"]},
    {"id": "high-ground-roads", "heading": "Roads on hills", "lookup": "world tile heights roads", "aliases": ["world slopes", "world ramps"]},
    {"id": "high-bridges", "heading": "High bridges", "lookup": "world tile high bridges", "aliases": ["world high bridges", "world viaducts"]},
    {"id": "waterfalls", "heading": "Waterfalls", "lookup": "world tile waterfalls", "aliases": ["world waterfalls"]},
    {"id": "high-ground-example", "heading": "A hill with a road", "lookup": "world tile heights example"},
    {"id": "rooms", "heading": "Maps of rooms", "lookup": "world tiles rooms", "aliases": ["map`tile", "town pictures"]},
    {"id": "buildings", "heading": "Buildings with roofs", "lookup": "world tile buildings", "aliases": ["world roofs"]},
    {"id": "scale", "heading": "Scale", "lookup": "world tile scale", "aliases": ["world scale", "map scale"]},
    {"id": "inner", "heading": "A map inside a map", "lookup": "world tile inner maps", "aliases": ["world inner maps", "linked maps", "world map links"]},
    {"id": "streets", "heading": "Streets and paths", "lookup": "world tiles streets", "aliases": ["world tile streets", "alley", "avenue"]},
    {"id": "bends", "heading": "Bends in streets and paths", "lookup": "world tiles bends", "aliases": ["map`streets", "bending streets"]},
    {"id": "sizes", "heading": "Distance and size of rooms", "lookup": "world tiles sizes", "aliases": ["map`spacing", "room sizes"]},
    {"id": "towns", "heading": "Making towns and buildings", "lookup": "world towns", "aliases": ["world buildings", "make a town"]},
    {"id": "town-kinds", "heading": "Kinds of town", "lookup": "world town kinds", "aliases": ["special buildings"]},
    {"id": "town-streets", "heading": "Streets and walls of a made town", "lookup": "world town streets", "aliases": ["make a wall", "world town walls"]},
    {"id": "stairs", "heading": "Stairs", "lookup": "world tiles stairs", "aliases": ["world stairs"]},
    {"id": "floors", "heading": "Floors", "lookup": "world tiles floors", "aliases": ["world floors"]},
    {"id": "levels", "heading": "A tile set for one level", "lookup": "world tiles levels", "aliases": ["level tile set"]},
    {"id": "items", "heading": "Items", "lookup": "world tile items", "aliases": ["world items", "world landmarks"]},
    {"id": "own-pictures", "heading": "Your own pictures", "lookup": "world own pictures", "aliases": ["map`pictures"]},
    {"id": "picture-shapes", "heading": "Shapes of your own pictures", "lookup": "world picture shapes"},
    {"id": "palettes", "heading": "Palettes", "lookup": "world palettes", "aliases": ["map`palette"]},
    {"id": "own-palettes", "heading": "Your own palettes", "lookup": "world own palettes"},
    {"id": "colours", "heading": "Single colours", "lookup": "world palette colours"},
    {"id": "light", "heading": "Light", "lookup": "world light"},
    {"id": "effects", "heading": "Effects", "lookup": "world tile effects", "aliases": ["map`effect"]},
    {"id": "light-effects", "heading": "Light and darkness", "lookup": "world tile light", "aliases": ["world darkness"]},
    {"id": "night-effects", "heading": "Night", "lookup": "world tile night", "aliases": ["world night", "world daylight"]},
    {"id": "time-light", "heading": "Light by the time of day", "lookup": "world tile time", "aliases": ["world time"]},
    {"id": "fog-effects", "heading": "Fog", "lookup": "world fog"},
    {"id": "weather-effects", "heading": "Weather", "lookup": "world weather", "aliases": ["world rain", "world snow"]},
    {"id": "sky-effects", "heading": "Birds, bats and snow", "lookup": "world sky"},
    {"id": "edge-effects", "heading": "Past the edge", "lookup": "world tile edge", "aliases": ["world backdrop"]},
    {"id": "code-effects", "heading": "Effects from softcode", "lookup": "world tile effects softcode"},
    {"id": "package-effects", "heading": "Effects from packages", "lookup": "world tile effects packages"},
    {"id": "views", "heading": "3D and 2.5D", "lookup": "world tiles 3d", "aliases": ["world 3d", "2.5d"]},
    {"id": "sets", "heading": "Kinds of tile set", "lookup": "world tile sets"}
  ]
}
-->
# World Tiles

A tile set draws the World map as pictures, for a painted map or one of rooms. Choose one in the portal, in Edit map on the Map tab, or name it on the map. A painted map without one takes that of the map it is in; `none` draws it plain.

```sharp
> &MAP`TILES Wilds=tiles-fantasy/overworld
```

Output: ``Wilds/MAP`TILES - Set.``

- [world tile list], [world tile sets], [world tile heights]
- [world tile scale], [world tile inner maps], [world tile buildings]
- [world tiles example], [world tile heights example]: an island, a hill
- [world tile heights roads], [world tile bridges]: roads and bridges
- [world tile high bridges], [world tile waterfalls]: over valleys, cliffs
- [world tile types], [world standard types], [world tile items]
- [world standard landmarks], [world tiles rooms], [world light]
- [world towns], [world town kinds], [world town streets]: towns
- [world tiles streets], [world tiles bends], [world tiles sizes]: streets
- [world tiles stairs], [world tiles floors], [world tiles levels]: floors
- [world tile walls], [world tile wall shapes], [world tile gatehouse]
- [world palettes], [world own palettes], [world picture shapes]
- [world tiles 3d], [world tile effects], [world tile light]: views
- [world fog], [world weather], [world sky], [world own pictures]
- [world tile night], [world tile time], [world tile edge]: night, edges
- [world tile effects softcode], [world tile effects packages]

## Sets that come with the map

- `tiles-fantasy`: `overworld`, `land` (smooth), `walled-city` (smooth), `cavern`, `dungeon`, `blossom`, `far-shores`, `skylands`, `oak-and-thatch`, `oak-and-thatch-rooms`
- `tiles-modern`: `long-highway`, `city`, `main-street`, `main-street-rooms`, `manor-house`, `skyline`
- `tiles-scifi`: `star-map`, `from-orbit`, `station`, `frontier`, `neon-city`, `neon-row`, `neon-row-rooms`, `cloud-colony`
- `tiles-horror`: `gothic`, `candle-lane`, `candle-lane-rooms`, `storm-sky`
- `tiles-historical`: `middle-sea`, `colonnade`, `colonnade-rooms`, `steamworks`, `front-line`, `air-age`
- `tiles-adventure`: `lost-jungle`, `wasteland`, `tin-town`, `tin-town-rooms`, `sky-isles`

`skylands`, `skyline`, `cloud-colony`, `storm-sky`, `air-age` and `sky-isles` are for a map in the sky. In those sets `sky` is open air and `cloud` is a bank of cloud. Any land you paint over them hangs in the air, and a `road` across the air is a bridge.

The Map tab lists the sets that suit the game's `GENRE` and `SUBGENRE` first. Both are MSSP settings.

Each package's page in the portal shows its sets, with the terrain types every one draws. Some types, such as a castle, are one large picture when four places in a square have them and stand alone.

The packages can be removed like any other. A map that uses a set of a removed package is drawn plain.

## A small island

```sharp
> @create Isle
> @world/create Isle
> @world/paint Isle/0,0:23,15=water
> @world/paint Isle/3,3:20,12=grass
> @world/paint Isle/5,8:9,11=forest
> @world/paint Isle/14,8:18,11=mountain
> @world/paint Isle/8,4:10,6=village
> &MAP`TILES Isle=tiles-fantasy/overworld
> &MAP`SEED Isle=41
```

Output: ``Isle/MAP`SEED - Set.``

Paint the lowest ground first and the rest over it. The set draws the coast, the edges and the shadows by itself.

`` MAP`SEED `` is a number that decides where single trees, houses and flowers stand. The same number always gives the same picture; another one moves them, on the same land.

## Terrain types

Every tile set can draw the types in [world standard types]. Most sets have more types of their own, such as `lift` or `torii`. Most outdoor sets also draw `flowers` and `bushes`. Each package's page in the portal lists them. For a type the set does not know, name one that it does in `` MAP`LEGEND`<type>`TILE ``. A picture of another set can stand there too, by its name in [world tile items]. A type it cannot draw stays plain.

```sharp
> @world/paint Isle/16,4:18,6=orchard
> &MAP`LEGEND`ORCHARD`TILE Isle=forest
```

Output:
```
Painted 9 places as orchard.
Isle/MAP`LEGEND`ORCHARD`TILE - Set.
```

## Standard types

A room has a terrain and may have a landmark. The terrain is the ground there, in the attribute `` ENVIRONMENT ``. The landmark is what stands on it, or what a room indoors is for, in `` MAP`LANDMARK ``. Indoors it brings its own floor and furniture; a terrain that is a floor, such as `carpet`, stays. This is an inn in the snow:

```sharp
> &ENVIRONMENT here=snow
> &MAP`LANDMARK here=inn
```

Output:
```
Frost Gate/ENVIRONMENT - Set.
Frost Gate/MAP`LANDMARK - Set.
```

These are the standard words, those the MUD client MudForge draws and a few more. All tile sets know them:

- Terrain: `field farmland forest jungle swamp hills mountain rock beach desert wasteland tundra ice lava water cave underground crystal ruins air city town inside corridor`
- Landmark: `home inn temple castle school hospital factory spaceport kitchen` and many more, see [world standard landmarks]

Other words for these work too, such as `grass` for `field`, `snow` for `tundra` and `tavern` for `inn`. Edit map lists them beside each type.

A set with no picture for a word uses the nearest it has: a `smithy` is drawn as a `shop`, and `tundra` as `rock`. When it has nothing near a landmark, it draws the terrain alone. Edit map says so in the list, as `Drawn as shop` or `No picture in Overworld`.

## Standard landmarks

All tile sets know these words for `` MAP`LANDMARK ``, see [world standard types]:

- A building of a town: `home building shop inn smithy temple library hall castle barracks tower stable harbour school theatre arena graveyard healer mill camp outpost`
- A modern or future building: `hospital police fire-station office restaurant nightclub museum factory warehouse garage station airport spaceport laboratory greenhouse bunker scrapyard antenna`
- A room indoors: `kitchen bedroom bath cellar prison storage armoury dining lounge classroom ward stage control reactor airlock`

## Bridges, roads and rivers

A road painted across water is drawn as a bridge if the set has one. The water goes on under the bridge.

- A road can be several places wide. All of it is paved, and so is a bridge as wide as the road.
- A river may turn at a corner: water places that touch only at their corners are joined on a square map, in the sets that come with the map.

A place with a road, a bridge or an item has the ground of the places around it. To choose the ground yourself, write a terrain type under `ground` in the place's `render` data, see [@world data]. In the portal, open Edit map, click the place and choose **Ground under it**. The terrain type of the place stays the same, and so do walking and the text maps.

- `ground`: a terrain type that the set draws, such as `water`, or the `id` of one of the set's grounds. `null` removes it

```sharp
> @world/data/merge Isle/12,8={"render":{"ground":"water"}}
> @world/data/merge Isle/12,8={"render":{"ground":null}}
```

Output:
```
Set the data of 12,8,0.
Set the data of 12,8,0.
```

A ground that the set does not draw changes nothing.

## Town walls

Places painted `wall` join into one wall, with a tower at each corner and end. Where a road crosses the wall, there is a gate. This is a walled village with a road through it:

```sharp
> @world/paint Isle/7,3:17,7=wall
> @world/paint Isle/8,4:16,6=village
> @world/paint Isle/12,2:12,12=road
> @world/paint Isle/7,5=wall-tower
```

Output:
```
Painted 55 places as wall.
Painted 27 places as village.
Painted 11 places as road.
Painted 1 place as wall-tower.
```

- `wall`: a part of the wall
- `wall-tower`: a tower in the wall
- `gatehouse`: a gate, also where no road goes through

A gate is at most two places wide. A wider road leaves a gap in the wall. A road beside a wall has no gate.

The wall can also run diagonally and open for a river: see [world tile wall shapes].

All the sets for land and towns in [world tile list] draw such walls. A wall is a picture and stops nobody. To close the way between two places, see [@world wall].

On a map of rooms, see [world tile gatehouse].

## Shapes of town walls

A wall need not be a square. Paint its places from corner to corner and it runs diagonally:

```sharp
> @world/paint/rows Isle/7,12=w:wall c:city|2.4w/.w4cw/w6cw/w6cw/.w4cw/2.4w
```

Output: `Painted 36 places.`

- Leave the steps between them empty. A wall that fills them goes around each one.
- In Edit map, drag the brush at a slant.
- A road through a diagonal wall has a gate too.
- Water up to three places wide runs through the wall by a water gate. Wider water leaves a gap, and so does any water on a hex map. Paint the wall first and the river after it.

On a map of rooms the wall runs diagonally where the rooms at the edge of the town go up or down in steps. Rooms of water at the edge are outside it, and the wall is open there.

See also: [world tile gatehouse], [world tile rivers]

## Walled towns

On a map of rooms, set `` ENVIRONMENT `` to `gatehouse` on the room at the edge of the town:

```sharp
> &ENVIRONMENT East Gate=gatehouse
```

Output: `East Gate/ENVIRONMENT - Set.`

The town then has a wall around it, with a gate at that room. Every room that can be reached from the town without going through a gate is inside the wall, and the rooms past the gate are outside. So put a gate on each street that leaves the town, also when the street goes on to another town. Each town with a gate has its own wall, and a town without one has none. A gate between other rooms of the town, such as the one at a corner, gets a short street out through the wall when no exit leads out of it.

In the portal, select the room in Edit map and choose `gatehouse` under Landmark. To make a whole town with a wall, see [world town streets].

In `tiles-fantasy/walled-city`, rows of joined houses line the streets of the town, with or without a wall.

The sets in [world tile walls] draw this. In `cavern`, `dungeon`, `station` and `manor-house`, `wall` is the wall between rooms.

## High ground

Where two places have different heights, the tile set draws a cliff between them, and high ground throws a shadow to its right. The larger the difference, the taller the cliff. A map whose places are all of one height is drawn with no cliffs.

- `` &MAP`LEGEND`<type>`HEIGHT <map>=<number> ``: how high every place of a type is, from -1000 to 1000. The default is 0
- `@world/data/merge <map>/<x>,<y>[,<z>]={"render":{"height":<number>}}`: how high one place is, whatever its type. `null` in place of the number removes it, and the type decides again

Heights also decide what people can see: see [world sight heights].

In the portal, open Edit map. Ground height in the settings of a terrain type sets the type. For one place, select the place and set Ground height under Selection; the field shows the height of its type in grey until the place has its own.

A road that goes from one height to another climbs there, and the cliff has a gap for it: see [world tile heights roads].

The cliff is the picture the tile set has for the edge of its mountains. A set with none draws the ground itself, darker. Maps of rooms are drawn level.

For an example, see [world tile heights example].

## Roads on hills

A road slopes where it goes from a place of one height to a place of another. The ground slopes with it on both sides, and the cliff gets lower towards the road, with a gap where the road goes through. This works in every direction, up and down, on square and hex maps, in the flat, 2.5D and 3D views.

- Give the places of the road the height of the hill they are on. A road is a type of its own, with a height of 0 unless you set another. On a hill, a road of height 0 is drawn as a trench
- The road climbs on the lower ground, before it reaches the hill. A difference of 1 or 2 takes one place, and a larger one takes two if the road is straight and level there. For a gentle slope, let the height rise by 1 from place to place
- Where the road turns or meets another just before the hill, the slope goes from the middle of that place to the middle of the next
- A road that leads to a village or another landmark, or to a bridge, climbs before it. The landmark and the bridge stay level

For an example, see [world tile heights example].

## High bridges

A road over a valley is a high bridge where the ground on both sides of it is at least 2 lower than the road. There is nothing to set: give the places of the road the height of the hills it joins. The ground of the valley goes on under the bridge, and so does a river or another road that crosses there.

This makes a road from one hill to another, over a valley with a river:

```sharp
> @create Gorge
> @world/create Gorge
> &MAP`TILES Gorge=tiles-fantasy/overworld
> &MAP`LEGEND`HILLTOP`TILE Gorge=grass
> &MAP`LEGEND`HILLTOP`HEIGHT Gorge=4
> &MAP`LEGEND`ROAD`HEIGHT Gorge=4
> @world/paint Gorge/0,0:6,6=hilltop
> @world/paint Gorge/2,0:4,4=grass
> @world/paint Gorge/3,0:3,4=water
> @world/paint Gorge/0,2:6,2=road
> think iter(0 1 2 3 4 5 6, worldcell(Gorge, ##, 2, 0, height)) - [worldcell(Gorge, 3, 1, 0, height)]
```

Output of the last line: 4 4 4 4 4 4 4 - 0

- Over ground only 1 lower, the road has banks of earth
- On a square map a bridge can be up to four places wide. A single road can also turn on a bridge, or meet another bridge of the same height
- A road that changes height, or runs from corner to corner, stands on solid ground there, and so does the last place before a village

## Waterfalls

Where water comes to lower water, it falls down the cliff between them. There is nothing to set but the heights, for example with a type of its own for the upper part of the river:

```sharp
> @world/paint Gorge/3,5:3,6=highwater
> &MAP`LEGEND`HIGHWATER`TILE Gorge=water
> &MAP`LEGEND`HIGHWATER`HEIGHT Gorge=4
```

- Lava and other liquids fall in the same way, and so does the edge of an island in the sky where the water meets open air
- Water over dry land keeps the cliff, so let the river go on at the foot of it
- The higher the cliff, the higher the fall

## A hill with a road

This makes a hill on the island of [world tiles example], with a road that climbs it. `hilltop` is a type of the map's own, which the set draws as grass:

```sharp
> @world/paint Isle/13,3:18,6=hilltop
> &MAP`LEGEND`HILLTOP`TILE Isle=grass
> &MAP`LEGEND`HILLTOP`HEIGHT Isle=2
> @world/paint Isle/11,4:15,4=road
> @world/data/merge Isle/14,4={"render":{"height":1}}
> @world/data/merge Isle/15,4={"render":{"height":2}}
> think iter(12 13 14 15, worldcell(Isle, ##, 4, 0, height))
```

Output of the last line: 0 0 1 2

## Maps of rooms

On a compass or coordinates map with a `` MAP`TILES `` of its own, the tile set draws a town, a cave or a building around the rooms:

- An exit named for its direction, such as `North` or `East;e`, is drawn as a street or a corridor. Other exits stay lines over the picture.
- A room is drawn as its terrain with its landmark on it: see [world standard types]. A building stands beside the street, on the town's paving unless the room names a terrain. A landmark in `` ENVIRONMENT `` is drawn too, on the ground the set has for it.
- A room with neither, or with words the set does not list, is a plain street corner or an empty room.
- The set fills the rest with houses, gardens, trees and lamps, or with rock and walls.
- A town with a gate has a wall around it: see [world tile gatehouse].

`` MAP`TILE `` on a room chooses what it is drawn as. It holds one of the set's grounds, or the name of a picture of any set, as in [world tile items]. In the portal, select the room in Edit map and choose under Picture on the map.

```sharp
> &MAP`TILES Bellhaven=tiles-fantasy/overworld
> &MAP`LANDMARK here=smithy
> &MAP`TILE here=tiles-fantasy/overworld/statue
```

Output:
```
Bellhaven/MAP`TILES - Set.
The Forge/MAP`LANDMARK - Set.
The Forge/MAP`TILE - Set.
```

`` MAP`SEED `` on the map gives other houses and trees along the same streets.

## Buildings with roofs

`oak-and-thatch`, `main-street`, `neon-row`, `tin-town`, `colonnade` and `candle-lane` put roofs on the rooms indoors, so streets and the insides of houses are on one map. Give each room indoors an indoor terrain, and join the rooms with exits named for their directions:

```sharp
> &MAP`TILES Bellhaven=tiles-fantasy/oak-and-thatch
> &ENVIRONMENT here=inside
> &MAP`LANDMARK here=inn
```

Output:
```
Bellhaven/MAP`TILES - Set.
The Taproom/ENVIRONMENT - Set.
The Taproom/MAP`LANDMARK - Set.
```

- The indoor terrains are `inside`, `corridor`, `kitchen`, `bedroom`, `bath`, `cellar` and `prison`, and the other words for them.
- Indoor rooms that exits join are one building. A street between two of them makes two buildings.
- A landmark on any of the rooms can choose the roof. In `main-street` a `shop` has a level roof and a `home` a sloping one.
- The front has a door where an exit leads out to the south.

A player in one of the rooms sees the inside of that building and the roofs of the others. In the 2.5D and 3D views its walls stay up. In the portal, click a building to look inside. A building with its roof on shows only the entrance as a place, with the number of everyone in the building. Edit map shows every building open.

The inside is drawn with another set, which the outdoor set names. When that set is not installed, the roofs stay on.

## Scale

The scale of a set is how much ground one place covers. The Map tab shows it under the set's name, and its Scale buttons list the sets of one scale. The list of pictures can be narrowed by scale too, and so can the tile maps under Admin, Packages, Browse.

- `Galactic`: a star system in one place
- `Planetary`: a country in one place
- `Overworld`: a whole town or forest in one place
- `District`: a building with its plot in one place
- `Room`: a room, a stretch of street or a clearing in one place

Streets, woods, houses and caves can all be drawn at Room scale. The scale only helps you choose a set: it changes nothing on the map.

## A map inside a map

A town on an island can have a map of its own. On the island's map it is a picture with its name, and a click on it in the portal opens the town's map. A character's own map changes too, when they walk from one to the other.

In the portal, open the inner map, choose Edit map and its Map tab, and set Inside map. Then edit the outer map: the inner one waits below it. Drag it to its place, and choose its landmark or picture.

In the game, zone the inner map to the outer one, and give it a place:

```sharp
> @chzone Bellhaven=Orla Isle
> &MAP`COORDS`X Bellhaven=11
> &MAP`COORDS`Y Bellhaven=6
> &MAP`LANDMARK Bellhaven=castle
```

Output:
```
Zone changed.
Bellhaven/MAP`COORDS`X - Set.
Bellhaven/MAP`COORDS`Y - Set.
Bellhaven/MAP`LANDMARK - Set.
```

- `` MAP`LANDMARK `` chooses what the map looks like from outside. Without one it is a town.
- `` MAP`TILE `` names a picture of any set instead, such as `tiles-fantasy/overworld/statue`. `none` leaves only an outline.
- One larger than a place is an outline until you choose. On indoor maps, all are.

To let characters walk in, open exits between a room of the outer map and a room of the inner one.

## Streets and paths

In Edit map, select a room and choose under **Streets and paths** how each of its exits is drawn. In the game, set `` ENVIRONMENT `` on the exit:

- `alley`: narrow and plain, with no lamps
- `avenue`: wide
- another street or path that the set draws, such as `river`. The list in Edit map has them all

One street is drawn for an exit and the exit back, so one of the two is enough. An exit with none of these is an ordinary street, and so is one with a word the set does not know. Most outdoor sets have alleys and avenues; indoors, all exits are drawn alike. See [world tiles bends] for bends, and [world tiles sizes] for the length of a street.

A house beside a street has its front to that street, in the sets that have a picture of it from that side.

```sharp
> &ENVIRONMENT North=alley
> &ENVIRONMENT East=avenue
```

Output:
```
North/ENVIRONMENT - Set.
East/ENVIRONMENT - Set.
```

## Bends in streets and paths

Streets and paths are straight unless you choose bends. `` MAP`STREETS `` is `bending` or `straight`:

- on the map, for all of its rooms
- on a room, for the streets to and from that room, whatever the map has

A street bends when the rooms at both of its ends have `bending`. Give it to the rooms of a forest, and the paths between them bend while the streets of the town beside it stay straight. Rooms must be 6 or 8 tiles apart ([world tiles sizes]). At 4, all streets are straight. So are streets that go diagonally, such as northeast, and corridors indoors.

In the portal it is **Shape of streets and paths**. The map's settings have it for the whole map. In Edit map, select one room or several to choose for that part of the map.

```sharp
> &MAP`SPACING Bellhaven=8
> &MAP`STREETS Clearing=bending
> &MAP`STREETS Old Oak=bending
```

Output:
```
Bellhaven/MAP`SPACING - Set.
Clearing/MAP`STREETS - Set.
Old Oak/MAP`STREETS - Set.
```

## Distance and size of rooms

`` MAP`SPACING `` on the map is the distance from one room to the next, in tiles: `4`, `6` or `8`. It is 4 when unset. Outdoors, more distance leaves space for more houses, gardens or trees between the streets. Indoors, the rooms are larger. In the portal it is **Distance between rooms** in the map's settings.

`` MAP`SIZE`W `` and `` MAP`SIZE`H `` on a room are its width and height in places of the map. A number below 1, down to 0.25, makes an indoor room smaller than its place, such as a closet, with a longer corridor to it. Outdoors, a size below 1 changes nothing.

```sharp
> &MAP`SPACING Bellhaven=6
> &MAP`SIZE`W Closet=0.5
> &MAP`SIZE`H Closet=0.5
```

Output:
```
Bellhaven/MAP`SPACING - Set.
Closet/MAP`SIZE`W - Set.
Closet/MAP`SIZE`H - Set.
```

## Making towns and buildings

Edit map makes the rooms and exits of a whole town, or of the inside of one building. It works on compass and coordinates maps, with or without a tile set. In the portal, open the map, pick Edit map, then the Make tab:

1. Pick Choose the area and settings, and choose Town or Building.
2. Pick Draw the area on the map and drag over it, or type its position and size.
3. For a town, choose a kind of town, see [world town kinds]. Then change what you like: the shape and names of its streets, its special buildings, what stands on its square, how many shops and homes it has, and its wall, see [world town streets]. For a building, choose its type and its floors, and whether it has a cellar.
4. Pick Make the town or Make the building. The rooms show on the map. When you change the area or a setting, they are made again.
5. Pick Review and apply. The rooms are dug when you apply.

- One of a town's streets goes on from a street beside the area, and a building's front door opens on one. Rooms that are in the area already stay.
- Every room gets a name, a terrain and a landmark, see [world standard types]. You can change them afterwards like those of any room.
- Another seed gives other streets and buildings with the same settings.
- An area can have up to 256 cells, and at most 32 in one direction. A town needs at least 3 cells each way, or 5 with a wall. For a building, the cells of the area times its floors can be at most 200, and a cellar counts as a floor.

## Kinds of town

A kind of town sets the shape and names of the streets, the special buildings, the shops and the homes. The form starts with one that suits the map's tile set, such as Space colony for `tiles-scifi/frontier`. Street names you typed yourself stay.

- Older: Market town, Farming village, Port, Mining town, Garrison town, University town, Haunted village
- Modern: Modern town, City centre, Industrial district, Military base, Expedition camp
- Future: Wasteland settlement, Neon district, Space colony

A special building is any landmark: one of the [world standard landmarks], one the tile set has a picture for, or a word of your own. Pick Add a building and choose or type it. Add it twice to build two. Click a building in the list to remove it.

Each building looks for the place that suits it:

- Offices and the town hall are on the square; castles and airports are at the edge.
- A harbour, a mill or a factory stands beside water if there is any.
- Inns, stables and garages are near where a street comes into the town.
- Temples, theatres and stations stand at the end of a street.
- A smithy is near a stable; a hospital is away from a factory.
- Homes stand together, near the square and away from factories and airports.
- A word of your own goes about halfway between the square and the edge.

## Streets and walls of a made town

The Make tab in Edit map has three settings for the streets and the wall of a town, see [world towns]. The kind of town sets them first, and you can change each:

- **Wide main streets (avenues)**: the main streets, which cross at the square, are avenues. City centres and space colonies start with this on, for example
- **Narrow side streets (alleys)**: side streets that end between the houses are alleys. Market towns and ports start with this on, for example. Streets that go around a block or lead out of the town stay ordinary
- **Wall around the town**: each main street ends at a gate, and the tile set draws the wall from gate to gate, see [world tile gatehouse]. Garrison towns, military bases and wasteland settlements start with this on

A town with a wall needs at least 5 cells each way, because the outermost cells of its area are left for the wall. Exits join the town to the rest of the map only at its gates. The gates are rooms, called North Gate, East Gate, South Gate and West Gate. A main street that leads to water has no gate, and a harbour can stand there.

You can change the kind of one street before you apply the plan or later: select a room at one end of it, and choose under **Streets and paths**. To take a gate away, remove its landmark. See [world tiles streets] for what the kinds of street look like.

## Stairs

On a map of rooms, a room has stairs when one of its exits, whatever its name, leads to a room on another level. It has one picture of stairs up and one of stairs down at most.

This puts the Landing Stage, #107, on the floor over the Hall of Clocks, #106, and joins the two. The Clockhouse is a coordinates map, both rooms have the same X and Y in it, and you stand in the Hall of Clocks:

```sharp
> &MAP`TILES Clockhouse=tiles-modern/manor-house
> &MAP`COORDS`Z #107=1
> @open Up;u=#107,Down;d
```

Output:
```
Clockhouse/MAP`TILES - Set.
Landing Stage/MAP`COORDS`Z - Set.
Opened exit #109
Trying to link...
Linked exit #109 to #107
Opened exit #110
Trying to link...
Linked exit #110 to #106
```

In the portal, the stairs have a button with an arrow. It shows the other level and selects the room there; your character stays where they are. When a set has no picture of stairs, as `star-map`, or the room has no space for one, the button is in the corner of the room.

See also: [world tiles floors]

## Floors

A floor is a level of a map. Where an upper floor has no rooms, it is transparent:

- The flat map, the Map card and `mapimage()` show the floor under it there. Up to three lower floors show.
- The 3D and 2.5D views draw every level, so the lower ones show around and between the rooms.

On a map of rooms, the ground floor is level 0, or the lowest level when that is above 0. If a level under 0 has an outdoor room in an indoor tile set, such as a garden, that level is the ground floor. It has the land of its tile set around it. Under it, the rooms of `manor-house`, `station`, `cavern` and `dungeon` are in solid rock or wall. The 3D and 2.5D views leave that rock out, so that it does not darken the ground floor.

On a painted map, every level above 0 is transparent where nothing is painted. An `edge` effect puts ground there: see [world tile edge].

A level can have a tile set of its own: see [world tiles levels].

On a painted map, the terrain types `stairs-up` and `stairs-down` draw the stairs. `dungeon` has one type, `stairs`, and `star-map` has none.

## A tile set for one level

`` MAP`LEVEL`<level>`TILES `` on the map chooses the tile set of one level, such as a cellar under a town. It works on painted maps and on maps of rooms. The other levels keep the set in `` MAP`TILES ``, and `none` draws the level plain.

```sharp
> &MAP`TILES Bellhaven=tiles-fantasy/overworld
> &MAP`LEVEL`-1`TILES Bellhaven=tiles-fantasy/dungeon
```

Output:
```
Bellhaven/MAP`TILES - Set.
Bellhaven/MAP`LEVEL`-1`TILES - Set.
```

In the portal, show the level, choose Edit map and its Map tab, and open Tile set and colours. Under Tile set for, choose the level, then its set.

A map inside another map takes the set in the other map's `` MAP`TILES ``, never the set of one of its levels. `` MAP`PALETTE `` is the palette of every level. A level whose set has no palette of that name shows the set's own colours.

## Items

An item is one picture on one place, from any installed tile set: a castle, a crashed ship, a portal. In the portal, Edit map has an Items tab: choose a picture from any set, click the map to place it, then name, size, move or remove it.

Every picture has a category, such as Plants, Buildings or Vehicles, and tags such as `ruined` or `snow`. The portal's list of pictures can be narrowed by category, tags, tile set, scale and words. The game itself adds the tags `moving`, `lit` and `large`. The same list is used to choose terrain for painting, what a type of the legend or a room is drawn as, and the picture of your own marker.

It is kept in the place's data under `render`, see [@world data]. The place needs a terrain.

- `tile`: `<package>/<set>/<picture>`; `:2` after it takes the second variant, and `on sand` after a space its ground. `null` removes it
- `tile_size`: from 0.25 to 4 times its size

```sharp
> @world/data/merge Isle/12,8={"render":{"tile":"tiles-scifi/frontier/wreck","tile_size":1.5}}
> @world/place Isle/12,8=The Fallen Star
> @world/data/merge Isle/12,8={"render":{"tile":null,"tile_size":null}}
```

Output:
```
Set the data of 12,8,0.
Named 12,8,0 The Fallen Star.
Set the data of 12,8,0.
```

A picture whose package is gone is not drawn; the place stays as it was.

## Your own pictures

In the portal, upload one under Items. Each is a JSON object in `` MAP`PICTURES`<name> `` on the map, and an item names it `own/<name>`:

- `picture`: the file in the media library, `/api/wiki-assets/...`
- `tiles`: how many places wide it is, 0.25 to 6; 1 when left out
- `name`: what the list calls it
- `category`: `ground`, `water`, `roads`, `plants`, `rocks`, `homes`, `buildings`, `monuments`, `furniture`, `vehicles`, `objects` or `space`
- `tags`: a list of up to 12 words to find it by, each at most 24 letters, digits and hyphens
- `frames`: 2 or 4 when the file has that many pictures under each other, shown in turn
- `depth`, `depth_picture` or `roof`: its shape in the 2.5D and 3D views; see [world picture shapes]
- `float`: how many tiles above the ground it is, 0 to 4

```sharp
> &MAP`PICTURES`BALLOON Isle={"picture":"/api/wiki-assets/<id>/balloon.png","category":"vehicles","tags":["flying"],"float":1.25}
> @world/data/merge Isle/6,4={"render":{"tile":"own/balloon"}}
```

Output:
```
Isle/MAP`PICTURES`BALLOON - Set.
Set the data of 6,4,0.
```

Use a PNG, GIF or WebP with a see-through background. A map can have 100.

## Shapes of your own pictures

The 2.5D and 3D views can make a solid thing of a flat picture. In the portal, choose its shape when you upload it. In the JSON object, write one of:

- nothing: a flat picture that always faces the viewer, for trees, people and signs
- `depth`: a block with a front wall and a flat roof, this many tiles deep, up to 3
- `roof`: a house whose front wall is this many tiles high, up to 6. The rest of the picture is a roof that slopes up to a ridge. A house has no `float`
- `depth_picture`: any other shape, from a grey copy of the picture in the media library. Black is at the front, and white is `depth` tiles back, or 1 when `depth` is left out

```sharp
> &MAP`PICTURES`COTTAGE Isle={"picture":"/api/wiki-assets/<id>/cottage.png","tiles":1.5,"roof":1}
```

Output:
```
Isle/MAP`PICTURES`COTTAGE - Set.
```

The flat map and `mapimage()` show the picture as it is.

## Palettes

A palette shows the same pictures in other colours. Each set brings some, such as `autumn` and `night`. `` MAP`PALETTE `` holds the name of the one to use; empty is the set's own colours.

It is evaluated for each player who looks, who is `%#`, as the map. `%0` is the level. It can follow the hour, the season, or what a player is.

```sharp
> &MAP`PALETTE Isle=night
> &MAP`PALETTE Isle=if(or(lt(timefmt($H),6),gte(timefmt($H),20)),night)
> &MAP`PALETTE Isle=if(hasflag(%#,BLIND),night,autumn)
```

Output: ``Isle/MAP`PALETTE - Set.``

A name that the set and the map do not have shows the set's own colours. Open maps ask again every minute.

## Your own palettes

A map can define palettes of its own. The Map tab of Edit map has sliders and colour pickers for them, under Tile set and colours. Each is kept in `` MAP`PALETTE`<name> `` as a JSON object, so softcode can write one too. A map inside another may use the palettes of the map around it.

- `name`: what the menu calls it
- `from`: the set's palette it starts from; left out, the set's own colours
- `brightness`, `contrast`, `saturation`: -100 to 100
- `hue`: turns every hue, -180 to 180
- `shadows`, `highlights`: colours that dark and light parts lean to, such as `"#2a1a4a"`
- `strength`: how far they lean, 0 to 100; 50 when left out
- `swap` and `only`: single colours, see [world palette colours]
- `light`: see [world light]

```sharp
> &MAP`PALETTE`BLOOD-MOON Isle={"name":"Blood Moon","from":"night","shadows":"#3a0a1a","highlights":"#ff8a6a","strength":60}
> &MAP`PALETTE Isle=blood-moon
```

Output:
```
Isle/MAP`PALETTE`BLOOD-MOON - Set.
Isle/MAP`PALETTE - Set.
```

A palette with a mistake in it is not used. The Map tab says what is wrong with it.

## Single colours

Two parts of a palette of your own change colours one by one. They are for pixel sets; a smooth set passes them over.

- `swap`: colours of the palette it starts from, and what each becomes. Its shadow follows, and nothing else changes it.
- `only`: a list of at most 256 colours. Every colour on the map becomes the nearest of them.

```sharp
> &MAP`PALETTE`HANDHELD Isle={"name":"Handheld","only":["#0f380f","#306230","#8bac0f","#9bbc0f"]}
> &MAP`PALETTE`TEAL-SEA Isle={"swap":{"#397bd6":"#2a7a78","#295abd":"#1d5c62"}}
```

Output:
```
Isle/MAP`PALETTE`HANDHELD - Set.
Isle/MAP`PALETTE`TEAL-SEA - Set.
```

The Map tab lists the colours of each ground under Change single colours.

## Light

The `light` of a palette adds light over the pictures. Each part is 0, for none, to 100.

- `glow`: lamps, lit windows and other bright spots shine past their edges
- `clouds`: shadows of clouds drift over the land
- `mist`: mist drifts over the land
- `blur`: what is nearest and furthest is out of focus, in the 2.5D view only

A palette with no `light` has that of the palette it starts from. A set may have some of its own.

```sharp
> &MAP`PALETTE`FOGGY Isle={"from":"night","light":{"glow":70,"mist":60,"blur":40}}
```

Output: ``Isle/MAP`PALETTE`FOGGY - Set.``

Clouds and mist stand still for a player who has Reduce motion on, as water and trees do.

## Effects

An effect lies over the tile pictures. In the portal, pick Edit map, then the Map tab, and open Light, weather and sky. Each effect is kept in `` MAP`EFFECT`<name> `` as a JSON object with a `kind`:

- `light`: places that give off light, see [world tile light]
- `dark`, `night`: see [world tile light] and [world tile night]
- `fog`: fog that lies on the ground, see [world fog]
- `rain`, `snow`, `sand` and others: the weather, see [world weather]
- `sky`: birds, bats, leaves or snow, see [world sky]
- `edge`, `backdrop`: what lies past the map, see [world tile edge]
- `<package>/<kind>`: a kind that a package brings, see [world tile effects packages]

Each kind may have:

- `name`: what the settings call it
- `levels`: the levels it is on, such as `-1`, `"-3:-1"`, `"0:"` or `":-1"`; left out, every level

```sharp
> &MAP`EFFECT`DEEP Isle={"kind":"dark","strength":80,"levels":":-1"}
```

Output: ``Isle/MAP`EFFECT`DEEP - Set.``

A map has the effects of the map around it too. An effect of its own with the same name takes the place of that one, and `none` takes it away. Text that starts with anything else than `{` is softcode, see [world tile effects softcode]. An effect with a mistake is not drawn, and the Map tab says what is wrong.

With Reduce motion on, light and fog stand still and nothing is in the air.

## Light and darkness

A `light` effect lights the ground around places:

- `on`: a terrain type, or a list of them
- `at`, `area`: the places, as for [world fog]
- `colour`: `"#ffb45a"` when left out
- `strength`: 0 to 100; 70 when left out
- `reach`: how many places far, 0.5 to 20; 3 when left out
- `flicker`: how much it wavers, as a flame does, 0 to 100; 0 when left out

A `dark` effect has a `colour` and a `strength`. It lies on the places it names with `on`, `at` or `area`, or on the whole level when it names none. Light opens the darkness where it falls.

```sharp
> &MAP`EFFECT`DUSK Isle={"kind":"dark","strength":60}
> &MAP`EFFECT`HEARTHS Isle={"kind":"light","on":"village","reach":2.5,"flicker":30}
> &MAP`EFFECT`BEACON Isle={"kind":"light","at":[3,3],"colour":"#bfe6ff","reach":6}
```

Output:
```
Isle/MAP`EFFECT`DUSK - Set.
Isle/MAP`EFFECT`HEARTHS - Set.
Isle/MAP`EFFECT`BEACON - Set.
```

A tile set can bring light of its own: torches with a flame, lava, glowing crystals. It can bring smoke too, which leans with the wind of the weather. They need no effect.

## Night

A `night` effect changes a level's colours towards the tile set's `night` palette, in which windows and street lamps are lit:

- `strength`: 0 leaves the colours as they are, and 100 is night; 100 when left out
- `warmth`: how orange the light is, as at sunset, 0 to 100; 0 when left out

```sharp
> &MAP`EFFECT`EVENING Isle={"kind":"night","strength":40,"warmth":70}
```

Output: ``Isle/MAP`EFFECT`EVENING - Set.``

A tile set without a palette called `night`, such as a cavern, does not change. A level with several night effects is drawn with the last one. The effect also works when the map has another palette, such as `autumn`.

## Light by the time of day

With the `world-map` package installed, every map has this effect by itself. A map turns orange at sunset, dark at night, and bright after sunrise. A map page that is already open changes within a minute. Levels below 0 do not change.

Each player sees the light of the time of day in the room they are in, see [timeofday()]. It is the real time, unless a package such as `time` gives the game an IC time. `` ICTIME `` on a room gives that room a time of its own. In a scene's room copy the scene's owner sets it with `+scene/room/time`.

```sharp
> &ICTIME here=22:30
> &MAP`EFFECT`WORLD-MAP Isle=none
```

Output:
```
The Docks/ICTIME - Set.
Isle/MAP`EFFECT`WORLD-MAP - Set.
```

The second command turns the effect off on one map. `+config world-map/daylight=no` turns it off on every map, and `+config world-map/sunrise` and `+config world-map/sunset` set when the sun rises and sets.

## Fog

A `fog` effect lies on the places it names, or on the whole level when it names none:

- `on`: a terrain type, or a list of them
- `at`: a place as `[x,y]`, or a list of them
- `area`: a box as `[left,bottom,right,top]`
- `colour`: `"#d4dde2"` when left out
- `strength`: how thick, 0 to 100; 70 when left out
- `drift`: how fast it moves, 0 to 100; 30 when left out

```sharp
> &MAP`EFFECT`HILLFOG Isle={"kind":"fog","on":"mountain","strength":60}
> &MAP`EFFECT`SEAFOG Isle={"kind":"fog","area":[0,0,8,4],"colour":"#b8c8d0","drift":60}
```

Output:
```
Isle/MAP`EFFECT`HILLFOG - Set.
Isle/MAP`EFFECT`SEAFOG - Set.
```

At most four fogs are drawn on a level. Fog hides the picture, not the place: a player can still select what is under it. To hide a place, give it `hidden`, see [@world data].

## Weather

Weather lies on the places it names, or on the whole level when it names none. It has its own kinds:

- `rain`, `storm`: `storm` is heavier, with lightning now and then
- `snow`, `hail`
- `sand`, `ash`: carried by the wind, over a tinted land
- `embers`, `fireflies`, `motes`: small lights, which darkness does not dim

Each takes:

- `on`, `at`, `area`: the places, as for [world fog]
- `strength`: how much of it, 0 to 100; 70 when left out
- `wind`: -100, hard to the west, to 100, hard to the east
- `colour`: the kind's own when left out

```sharp
> &MAP`EFFECT`RAIN Isle={"kind":"rain","wind":40}
> &MAP`EFFECT`PEAKS Isle={"kind":"snow","on":"mountain"}
```

Output:
```
Isle/MAP`EFFECT`RAIN - Set.
Isle/MAP`EFFECT`PEAKS - Set.
```

At most four are drawn on a level. Softcode can choose the weather, see [world tile effects softcode].

## Birds, bats and snow

A `sky` effect puts something in the air. Birds cross the map with their shadow on the ground below them, and snow and leaves come down.

- `sprite`: one of the tile set's sky pictures; the Map tab lists them
- `count`: how many are in view at the most, 1 to 60; 3 when left out

`tiles-fantasy/overworld` has `gull`, `crow`, `leaf` and `snow`, for example, and `tiles-fantasy/cavern` has `bat` and `drop`.

```sharp
> &MAP`EFFECT`WINTER Isle={"kind":"sky","sprite":"snow","count":40}
```

Output: ``Isle/MAP`EFFECT`WINTER - Set.``

## Past the edge

An `edge` effect puts ground in every place the map leaves empty, and carries it past the outermost ones to a straight edge, on a hex map too:

- `ground`: a terrain type, or a ground of the tile set
- `reach`: how many places past the map it goes, 0 to 20; 1 when left out

A `backdrop` effect shows behind the map, where there is no ground:

- `top`, `bottom`: two colours, one going over into the other
- `picture`: a picture over them, as large as the view, from `https://` or from the game's own `/` addresses

```sharp
> &MAP`EFFECT`SEA Isle={"kind":"edge","ground":"water","reach":4}
> &MAP`EFFECT`HEAVEN Isle={"kind":"backdrop","top":"#5f93c4","bottom":"#cfdfe6"}
```

Output:
```
Isle/MAP`EFFECT`SEA - Set.
Isle/MAP`EFFECT`HEAVEN - Set.
```

A place the player may not see is filled like an empty one. A level takes one of each: the first by name.

## Effects from softcode

An effect can be softcode that gives the JSON object. It is evaluated for each player who looks: `%#` is that player, `%0` is the level, and the map is the executor. No text, or `none`, is no effect.

Fog that lifts for a player who has a `LANTERN` attribute:

```sharp
> &MAP`EFFECT`SEAFOG Isle=if(hasattr(%#,LANTERN),none,json(object,kind,json(string,fog),strength,85))
```

Output: ``Isle/MAP`EFFECT`SEAFOG - Set.``

Weather from an attribute that the rest of the game uses too, `clear` for none:

```sharp
> &WEATHER Isle=storm
> &MAP`EFFECT`WEATHER Isle=if(strmatch(v(WEATHER),clear),none,json(object,kind,json(string,v(WEATHER))))
```

Output:
```
Isle/WEATHER - Set.
Isle/MAP`EFFECT`WEATHER - Set.
```

Open maps ask again every minute.

## Effects from packages

A package can bring kinds of effect of its own, with settings of their own. The Map tab lists them with the others; the packages of [world tile list] bring petals, sunbeams, falling leaves, neon rain, grave mist, smog, dust storms and more. In JSON a kind is the package's name, a slash and the kind's name. When the package is gone the effect is not drawn, and the Map tab says so.

```sharp
> &MAP`EFFECT`SPRING Isle={"kind":"tiles-fantasy/petals","strength":80}
```

Output: ``Isle/MAP`EFFECT`SPRING - Set.``

A package can also put effects on every map by itself, such as one weather for the whole game. The Map tab lists it as From a package. To leave it out on one map, set an effect with the package's name to `none`. An effect of that name takes its place.

```sharp
> &MAP`EFFECT`MAP-WEATHER Isle=none
```

Output: ``Isle/MAP`EFFECT`MAP-WEATHER - Set.``

The package format reference in the SharpMUSH docs says how to write either.

## 3D and 2.5D

The World map's 3D view draws the same tile pictures. High ground is raised, with cliffs at its sides (see [world tile heights]), and trees, houses and mountains stand up on the ground. On a map with several levels, high ground is drawn lower where the level above leaves less room. Palettes and light work there too.

- Tile pictures: turns the pictures on and off.
- 2.5D: looks from the south at a fixed slant, as console role-playing games do. Dragging moves the map, and higher levels are hidden.

In a tile set with solid buildings, turn the 3D map and you see their sides and backs. In the other sets, buildings turn with you, as trees, people and signs always do. Town walls are solid in every set.

There is nothing to set on the map. The buttons are each viewer's own.

## Kinds of tile set

A pixel set has small tiles and few colours, with hard edges. A smooth set has full-colour painted pictures, and its grounds blend into each other. Both draw square and hex maps, and are chosen the same way. A tile is 16 to 128 pixels wide, as the set says; larger ones are for maps seen close up. The portal loads smaller pictures when the map is zoomed out.

A set is a package of `kind: tile_map`: PNG or WebP pictures, and a `package.yaml` that says the scale of the set, which terrain types each one draws, and the category and tags of each. The package format reference in the SharpMUSH docs lists every key.
