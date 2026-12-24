<!-- help-article
{
  "corpus": "help",
  "id": "mapinfo-function",
  "lookup": "mapinfo()",
  "since": "unreleased",
  "aliases": [
    "mapinfo"
  ],
  "sections": [
    {
      "id": "json",
      "heading": "As JSON",
      "lookup": "mapinfo() json"
    }
  ]
}
-->
# mapinfo()

`mapinfo([<target>[, <where>[, <width>[, <height>[, <kind>[, <fields>[, <osep>]]]]]]])`

mapinfo() tells what is on the map that [mapdraw()] draws. The first five arguments are the same in both, so a list or a key made with the ones you drew the map with matches it.

`<fields>` is one or more of these words, with spaces between, `map` by default:

- `map`: the map's dbref. `name(mapinfo(%#))` is the name of the map the player is on.
- `kind`: how it is drawn. See [mapdraw() kinds].
- `level`: the level drawn.
- `rooms`: the rooms drawn, or the places as `<map>/<x>,<y>,<z>`. Each may be a `<where>`.
- `hidden`: the rooms left out because another is stored on their cell.
- `exits`: the exits not drawn, each the two rooms it joins, as `#12/#15`. Such an exit leads another way than its name says, or a room stands in its path.
- `types`: the types of room drawn, as the map's legend names them.
- `reality`: the reality the map is drawn in; empty when it has none for the player. See `help world realities`.

`<osep>` goes between fields, `|` by default. For one field that is a list, it goes between the items, a space by default. Errors are those of mapdraw(), and `#-1 BAD FIELD` for a word that is not a field.

```sharp
> think mapinfo(%#,,40,7,,level types)
```

Output:
```
0|home shop street water
```

::: seealso
- [mapdraw()]
- [mapinfo() json]
:::

## As JSON

With the word `json` among the fields, they come as a JSON object; `json` alone gives them all, without `reality` when it is empty.

- Each room has its `id`, `char`, `x` and `y`, its `type` when it has one, and for a place the `room` that stands on it.
- Each exit is a list of two dbrefs.
- Each type has its `type`, `char`, `label`, and `tone` when one is set.

```sharp
> think json_query(mapinfo(%#,,16,3,,json),get,types)
```

Output:
```
[{"type":"shop","char":"$","label":"Shop","tone":"yellow"},{"type":"water","char":"~","label":"Waterside","tone":"blue"}]
```
