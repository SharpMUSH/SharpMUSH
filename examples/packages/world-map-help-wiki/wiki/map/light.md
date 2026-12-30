A map drawn with a tile set follows the time of day: orange at sunset, dark at night with its windows lit, and bright again after sunrise. The time is the real one in the server's time zone. If the game has the `time` package, it is the IC time that `+time` shows.

The light changes over the hour before and the hour after sunrise and sunset. Levels below 0 always look the same, and so do tile sets without night colours, such as a cavern.

## A time of its own for a room

`` ICTIME `` on a room gives it a time of day of its own, as `HH:MM`. Players in that room see every map in the light of that time. Rooms take it from their parent.

`` &ICTIME here=23:30 ``

Output: `` The Docks/ICTIME - Set. ``

## Settings

Staff change these with `+config world-map`:

- `sunrise`, `sunset`: when the sun rises and sets, such as `07:30`.
- `daylight`: `no` draws every map by day.

`` &MAP`EFFECT`WORLD-MAP <map>=none `` keeps one map in daylight. In the portal, choose Edit map, then the Map tab, then Leave out here beside `world-map`.
