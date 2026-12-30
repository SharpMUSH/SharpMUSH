MudForge draws a room from two attributes, the ones the World map uses:

- `ENVIRONMENT` is the terrain, such as `forest`, `city` or `snow`. `+config gmcp/environment` can name another attribute.
- ``MAP`LANDMARK`` is what stands there, such as `inn`, `smithy` or `kitchen`. Leave it unset for none.

```sharp
> &ENVIRONMENT here=snow
> &MAP`LANDMARK here=inn
```

Output:
```
Frost Gate/ENVIRONMENT - Set.
Frost Gate/MAP`LANDMARK - Set.
```

Write them in small letters. `help world standard types` lists the words. MudForge has no picture for the landmarks `building`, `harbour`, `prison` and `tower`, and draws only the terrain there. For words of your own, see `+help mudforge/terrains`.

Creatures and doors are drawn from the attribute ``MUDFORGE`DRAW``: [[+help mudforge/draw|help:gmcp-mudforge.mudforge/draw]].

The weather is the attribute `WEATHER` on a room, or on its zone for every room in it: `clear`, `cloudy`, `rain`, `storm`, `hail`, `snow` or `fog`. A number after it is the wind, 0 to 5.

```sharp
> &WEATHER Harbour=rain 3
```

Output: `Harbour/WEATHER - Set.`

The hour is the real time by the server's clock. With the `time` package installed it is the in-character time that `+time` shows. A room whose attribute `ICTIME` holds a time, such as `23:30`, is drawn at that time instead.

When you change a room, a lock or an attribute, open maps show it within a minute.
