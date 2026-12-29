<!-- help-article
{
  "corpus": "help",
  "id": "json-get-function",
  "lookup": "json_get()",
  "since": "unreleased",
  "aliases": [
    "json_get"
  ],
  "sections": [
    {
      "id": "examples",
      "heading": "Examples",
      "lookup": "json_get() examples"
    }
  ]
}
-->
# json_get()

`json_get(<json>, <pointer>, <register>[, <pointer>, <register>, ...])`

Reads several values from `<json>` and puts each one in a q-register. json_get() returns nothing itself.

A `<pointer>` is a JSON Pointer, as in [json_fill()]: `/pages/0/title` is the `title` of the first element of `pages`. An empty pointer names all of `<json>`.

The JSON at the pointer decides what the register holds:

string             its text, without quotes or escapes<br>
number             the number<br>
true or false      `true` or `false`<br>
object or array    its JSON<br>
null               nothing<br>
no such place      nothing

The text is not evaluated.

If `<json>` is not valid JSON, or a pointer does not start with `/`, json_get() returns an error starting with #-1 and empties every register it was given.

- [json_get() examples]

::: seealso
- [json_fill()]
- [json_query()]
- [setq()]
:::

## Examples

```sharp
> &ITEM me={"name":"Rusty key","weight":2,"tags":["iron","old"],"owner":null}
> think json_get(v(ITEM),/name,name,/weight,weight,/tags/0,tag)%q<name> weighs %q<weight> and is %q<tag>.
Rusty key weighs 2 and is iron.
> think json_get(v(ITEM),/owner,owner)[if(strlen(%q<owner>),%q<owner>,Nobody)] owns it.
Nobody owns it.
> think json_get(not json,/name,name)
#-1 BAD ARGUMENT FORMAT TO json_get
```
