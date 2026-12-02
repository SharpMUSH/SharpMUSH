<!-- help-article
{
  "corpus": "help",
  "id": "help-search",
  "lookup": "help search",
  "aliases": [
    "help/search",
    "helpfile"
  ],
  "sections": [
    {
      "id": "patterns",
      "heading": "Name patterns and text search",
      "lookup": "help search patterns"
    },
    {
      "id": "content-search",
      "heading": "Content search",
      "lookup": "help search content search"
    },
    {
      "id": "query",
      "heading": "Full-text query",
      "lookup": "help query",
      "aliases": [
        "help/query",
        "help/brief"
      ]
    }
  ],
  "redirects": {
    "helpfile2": "help query"
  }
}
-->
# Help Search

`help <textname>`<br>
`help <namepattern>`<br>
`help/search <text>`<br>
`help/query[/brief] <query>`<br>

`help <textname>`, `help <namepattern>` and the /search switch also work with the other help files: news and ahelp. /query and /brief are for help only.

help `<textname>` is how to see a help file.
```sharp
  > help helpfile
  > help @search
```

- [help search patterns]: finding entries by a name pattern, or by text they contain

help/search lists the entries whose text contains a string, see [help search content search] for more.

help/query is a more advanced way to search the help text, by words and phrases, see [help query] for more.


::: seealso
- [TEXTFILE()]: `textfile()` reads an entry, `textentries()` lists matching topic names, and `textsearch()` searches entry content.
:::

## Name patterns and text search

help `<namepattern>` is a good way to read long helpfilenames or find a pattern you're looking for. If `<namepattern>` matches multiple entries, it will show you their names.
```sharp
  > help @tri*2
  > help sort*()
```

If you want to find helpfiles that _contain_ a pattern, use "help/search". For example:
```sharp
  > help/search @trigger
  > help/search @switch
```

## Content search

Lists the names of help entries whose text contains `<text>`, as `Matches: <names>`, or `No matches.` when none does. The match is a plain substring match that ignores case: wildcards, quote marks and words like AND or OR are matched as literal text.

Examples:
```sharp
  > help/search cosine
  > help/search treated as
```

## Full-text query

`help/query <query>` lists each entry whose text matches `<query>` on a line of its own: the entry's name, then about ten words around the matches, with the matches underlined. `help/query/brief <query>` lists only the names, as `Matches: <names>`. Both say `No matches.` when nothing matches, or when the query cannot be read.

A query is one or more phrases. A phrase is a word, or several words in quote marks that must appear in that order. A word is a run of letters and digits, matched without regard to case or accents, so `@trigger` is the word trigger. A `*` after a phrase matches its last word as a prefix.

Phrases side by side must all match, and are grouped before any operator: `a NOT b c` is `a NOT (b AND c)`. `NOT`, `AND` and `OR` combine phrases, binding in that order, and parentheses group them. `NEAR(<phrase> <phrase>...[, <n>])` matches when the phrases are at most `<n>` words apart (10 when left out). The operators are written in upper case.

Examples:
```sharp
> help/query/brief "hyperbolic cosine"
Matches: cosh(), help query
> help/query/brief cosine NOT (tangent OR arc)
Matches: cos(), help search content search
> help/query "arc-sine" NOT query
asin(): ...with the given <sine> (arc-sine), with the angle expressed...
```
