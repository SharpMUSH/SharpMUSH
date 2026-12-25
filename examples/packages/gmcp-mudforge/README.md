![GMCP for MudForge logo](logo.webp)

# gmcp-mudforge

An add-on to [`gmcp`](../gmcp/) for [MudForge](https://mudforge.org/rpg-mapper.html), whose Graphical RPG mode draws
the game as a tile map. gmcp's `Room.Info` gives it the rooms and moves the player; this package adds what stands and
happens in them:

| Part | Sent | When |
|---|---|---|
| Everything around the player | `MudForge.Map.View {"range":[6,6],"ents":[[77,1001,32,0,"Wren","elf/ranger"]],"doors":[[1001,12]],"kinds":[[1003,"smithy"]]}` | MudForge asks with `MudForge.Map.Range` |
| What changed | `MudForge.Map.Update {"move":[[77,1002,32]]}` | Someone moves, connects, leaves or is renamed; the player moves; once a minute for the rest |
| The hour and weather | `MudForge.Map.Env {"hour":21,"sky":2,"wind":3}` | With a View, and when it changes |
| The ground for words MudForge does not know | `MudForge.Map.Terrains {"grass":"field","canal":"water"}` | With a View |
| The player's own figure | `Char.Base {"name":"Wren","race":"elf","class":"ranger"}` | On connect, and when they are renamed |

- A connection is sent nothing until it asks, and nothing more once it closes the map.
- **Who is shown.** In the player's own room, everyone they can see. In other rooms, those `loc()` finds for them and
  who have not hidden from `WHO`, as on the portal's World map.
- **Rooms** are those the player's exits lead to, up to `range` exits away and 200 in all. In them, at most 150 people and
  creatures, the nearest first, are shown.
- **Doors** are drawn in the room the player is in: an exit whose lock refuses them is locked. When several exits lead
  the same way, the door shown is the one easiest to pass.

## Terrain and landmark

MudForge draws a room from the two attributes that also pick its picture on a World map:

| Attribute | Value |
|---|---|
| `ENVIRONMENT`, or the one `+config gmcp/environment` names | The terrain, such as `forest`, `city` or `snow` |
| ``MAP`LANDMARK`` | What stands there, such as `inn` or `smithy`. Unset for none |

`help world standard types` lists the words. MudForge has no picture for the landmarks `building`, `harbour`, `prison` and
`tower`, and draws only the terrain there.

## Drawing objects

| Attribute | On | Value |
|---|---|---|
| ``MUDFORGE`DRAW`` | a thing | A creature MudForge draws, such as `wolf`, or a kind such as `humanoid`. A thing without it is not on the map |
| | a room | Its kind indoors, such as `smithy` or `inn`, in place of its landmark |
| | an exit | `open`, `closed`, `locked` or `none`, in place of what its lock says |
| | a player | Their figure, `race/class`, in place of the race and class settings |
| ``MUDFORGE`MARKS`` | a thing | `aggressive`, `shop`, `miniboss`, `boss`, `superboss` |

## Settings: `+config gmcp-mudforge`

| Setting | Default | What |
|---|---|---|
| `people` | `near` | Which other players are shown: `near`, `here` (the same room) or `none` |
| `range` | 6 | How many exits away people and creatures are shown, 1 to 12 |
| `doors` | on | Locked exits as doors |
| `race`, `class` | `RACE`, `CLASS` | The attributes a player's figure comes from. Someone else's is used only when the player may read it |
| `weather` | `WEATHER` | The attribute with the weather, on a room or its zone: `rain 3` is rain with wind 3 |
| `terrains` | empty | The game's own environment words, such as `canal=water\|old road=field` |

## Time of day

The hour is `timeofday()` of the player's room: the room's own `ICTIME` if it has one, else the in-character time when the
[`time`](../time/) package is installed, else the real time by the server's clock.

## Objects

- The event handler (`{{$event_handler}}`) carries ``SOCKET`GMCP`GMCPMUDFORGE``, the handlers for moves, connections
  and renames, and the ``FUN`MUDFORGE`*`` functions.
- **MudForge Client** carries the settings, the `+help mudforge` topics, and what each connection was last sent
  (``FEED`<descriptor>``, cleared when the connection closes).
