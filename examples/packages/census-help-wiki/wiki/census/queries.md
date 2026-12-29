A query is one or more **terms**, joined with `/`. A term is a dimension, which counts by it, or a
dimension, a comparison and a value, which keeps only the characters who match.

- `=` and `!=`: equal, or not. Case does not matter, and `*` and `?` match anything: `theme=star*`.
  With nothing after it, `=` matches characters with no value and `!=` those with one: `theme!=`.
- `<`, `<=`, `>` and `>=`: for numbers and times only.
- A time is a number and a unit: `s`, `m` (minutes), `h`, `d`, `w` or `y`, such as `30d` or `1y 6w`.
  A number alone is days. `offline>30d` is someone last on more than 30 days ago.
- Filters only: a list of who matches, by name, with a column for each dimension filtered by.
- With a dimension or two: how many characters hold each value (or pair of values) among those
  who match. Times are counted in spans, such as `1 to 4 weeks`.

Example:

```
> +census theme=Marvel/offline>30d
> +census role=approved/gender
> +census theme/gender
```

Output: the first lists the Marvel characters not on for a month. The second counts the approved
characters by gender, and the third counts every pair of theme and gender.
