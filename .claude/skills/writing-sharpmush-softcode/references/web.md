# Pictures, forms, charts and moments

Pieces the portal draws richly and every other client gets in words or characters. An older game may lack some of them: `help <function>()` on the game says whether it has one.

**Contents:** Moments, tips and copy buttons · Charts and graphs · Named regions · Tables a reader can sort · Pictures and video · Forms · Names for a stylesheet

## Moments, tips and copy buttons

| Want | Use |
|---|---|
| A time each reader sees in their own zone | `when(<time>[, <zone>[, <style>[, <format>[, <ahead>[, <past>]]]]])` |
| An explanation beside a word | `tip(AC 15,Armour Class: 10 + Dex + armour)`; other clients get `AC 15 (Armour Class: …)` |
| Text to copy | `copy(+join 7f3a)`; other clients get the text alone |

- `when()` takes Unix seconds, milliseconds (12 digits or more), or a date such as `2026-12-24 20:00` read in `<zone>`. Styles are `both` (the default), `date`, `time`, `relative` and `countdown`. `<format>` is a `timefmt()` pattern or `iso`, `rfc`, `short`, `long`.
- **Don't convert a time for the reader yourself.** `when(%q<start>)` in a line sent to a room is right for everyone there; `timefmt(…, %#)` is right only for whoever typed the command.
- These mark text, so they go inside a cell, a field or a sentence, and take no `class` or `id`.

## Charts and graphs

- `chart(<kind>, <values>[, <labels>[, <delimiter>[, <options>]]])` with the kind `spark`, `bar` or `line`: `` chart(bar,15|14|13,Str|Dex|Con,|,{{"max":20}}) ``. Values and labels are lists on one delimiter. Give `"max"` when the scale has a natural top, or the largest value fills the row.
- One value against a maximum is a `gauge()`, not a chart.
- `graph(<options>, <graph>)` draws the JSON that `graph_json()` writes, or a Mermaid flowchart with `"syntax":"mermaid"`. Keep Mermaid text in an attribute read with `get()`, or in `lit()`, so its brackets don't run. `mermaid_json()` turns a flowchart into JSON for `json_graph_reach()` and the other graph functions.

## Named regions

`areas(<options>, <template>, <name>, <block>, …)` lays blocks out by a template: `|` splits the rows, spaces split the columns, and a repeated name spans its cells.

```sharp
&FUN`SHEET obj=areas({{"joined":true}},head head|side main,head,name(%0),side,u(me/FUN`ABILITIES,%0),main,u(me/FUN`GEAR,%0))
```

- A telnet client gets rows and columns, or the regions stacked in template order when they don't fit, so put the region to read first at the top left.
- `"joined":true` draws one box with shared edges, each region's title in the line above it.
- Every region must be a rectangle and every row the same length (`#-1 INVALID AREA TEMPLATE`).
- `grid()` with `"template"` does the same for a list.

## Tables a reader can sort

`datatable()` and its `l` form take `"sort"` and `"filter"`, which only the portal offers, and `"sets"`, which sets a narrow table's rows side by side. `flex()` takes `"wrap"`. `help datatable()` has the values.

## Pictures and video

- `image(<url>, <description>[, <w>, <h>, <align>])` (`left`/`right` float the text after it); a set of them with captions is `gallery(<options>, image(…)<caption>, …)`; a picture behind a `card()` or `box()` is the `"picture"` option, which only the portal draws, so never put meaning in it. All need Send_Image (approved players hold it) and an `image_hosts` host.
- `video(<address>[, <options>])` plays only when the reader starts it. Give it a `"caption"`: every other client shows that and the address. It needs what `image()` needs.

## Forms

`form(<options>, <command>, <button>, field(text, Name, {{"required":true}}), …)` runs `<command>` as the player typing it, `%0`-`%9` the answers (keep `%0` as written: the command is not evaluated); a client that draws no forms gets a link to `@fill <id>`, or to your own command with `"fill":"+join/fill"`; `formtrigger(<options>, <obj>/<attr>, …)` runs an attribute as `@trigger` does instead, `%#` the sender. Field kinds `text number choice check long`; a choice's choices go `Crown|Guild|Free` after the label. Field options `hint`, `width`, `"values":"a|b"` (what each choice sends, one per choice), `"check":"obj/attr"` (run as u() with `%0` the answer and `%1` the sender; a non-empty result refuses it); form options `"lock":"<key>"`, `"button":"<tone>"`, `"labels":"beside"`. For an edit form, start a field from the stored text with `json(object,value,json(string,get(me/ATTR)))`. The game re-checks every answer, but still validate in the command or attribute it runs.

A field is only accepted as an argument of the form itself, ten at most, not inside a `card()` or `grid()`.

## Names for a stylesheet

A layout function that draws a block takes `"class":"sheet wide"` and `"id":"abilities"` among its options. The portal puts `ms-c-sheet`, `ms-c-wide` and `ms-id-abilities` on the element, for a package's stylesheet or a Custom theme to find. A region of `areas()` named `side` also has the class `ms-area-side`. They change nothing on their own, and no other client sees them. `help layout names`.
