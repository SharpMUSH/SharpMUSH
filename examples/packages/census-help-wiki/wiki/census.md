`+census` counts the game's characters by what staff choose, such as gender, role or theme. Each of
those is a **dimension**. Guests, God and the package manager are never counted.

- `+census` lists the dimensions and how many characters are counted.
- `+census <dimension>` counts the characters holding each value, such as `+census gender`.
- `+census <dimension>=<value>` lists the characters who match, such as `+census role=approved`.
- Terms join with `/`, and every filter must match: `+census theme=Marvel/gender` counts the Marvel
  characters by gender. See [[census queries|help:census.census_queries]].
- A long answer comes in pages. The page is the last switch: `+census/2 theme=Marvel`.
- Staff may take a value off the list. See [[census listed|help:census.census_listed]].

Example:

`+census gender`

Output: a box titled `Census` with a row per value, such as `Female | 12 | 48%`, most first, then how
many characters were counted.

Staff change the dimensions with `+config census/dimensions`, see `+help census dimensions`, and who is
counted with `+config census/scope`, see `+help census scope`.

**Subtopics:** [[listed|help:census.census_listed]] · [[queries|help:census.census_queries]]
