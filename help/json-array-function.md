<!-- help-article
{
  "corpus": "help",
  "id": "json-array-function",
  "lookup": "json_array()",
  "since": "0.9.0",
  "aliases": [
    "json_array"
  ],
  "sections": [
    {
      "id": "array-construction-examples",
      "heading": "Array construction examples",
      "lookup": "json_array array construction examples"
    }
  ],
  "redirects": {
    "JSON_ARRAY2": "json_array array construction examples"
  }
}
-->
# json_array()

`json_array([<list>[, <delimiter>]])`

Makes a JSON array from a `<list>` of JSON values. `<delimiter>` separates the values in the list and is a space by default. Each value must be valid JSON, such as json() returns, and goes into the array unchanged: json_array() does not add quotes.

An empty item is left out, so an empty `<list>` gives `[]`. The code that makes one item of an iter() can return nothing to leave that item out.

Unlike json(array, ...), which takes each element as a separate argument, json_array() takes a single list, so it works with iter(). When a value contains spaces, separate the list with something else, such as `%r`. If an item is not valid JSON, json_array() returns a #-1 BAD ARGUMENT error.

::: seealso
- [json()]
- [json_fill()]
- [json_merge()]
- [json_map()]
- [OOB()]
- [JSON_GROUP_BY()]
:::

## Array construction examples

```sharp
> think json_array(1 2 3)
[1,2,3]
> think json_array(iter(0 1 2 3, json(number, %i0)))
[0,1,2,3]
> think json(object, who, json_array(iter(a b c, json(string, %i0))))
{"who":["a","b","c"]}
```

One object for each item of a list, filled from a template in an attribute:

```sharp
> &ROW me={"name":"","length":0}
> think json_array(iter(Iron Copper,json_fill(v(ROW),/name,%i0,/length,strlen(%i0)),,%r),%r)
[{"name":"Iron","length":4},{"name":"Copper","length":6}]
> think json_array(iter(,json_fill(v(ROW),/name,%i0,/length,strlen(%i0)),,%r),%r)
[]
```
