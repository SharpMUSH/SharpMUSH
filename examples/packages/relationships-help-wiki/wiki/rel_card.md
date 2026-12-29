A card's lines are attributes on the Relationships object, one each, named `` LINE`<order>`<KEY> `` with the label as the value, and worked out by `` SHOW`<KEY> `` with `%<target>` the character and `%<viewer>` the reader. An empty result leaves the line out. `` LINK`<KEY> ``, worked out the same way, makes the line a link in the portal.

The shipped lines are With you (010) and Your note (020). For instance, a line with how long ago the character was last on:

`` &LINE`030`SEEN <Relationships>=Last on ``

`` &SHOW`SEEN <Relationships>=if(hasflag(%<target>,connected),now,get(%<target>/LASTLOGOUT)) ``

A package adds a line by filling the `relationships/lines` slot with its own `` LINE`<order>`<KEY> ``, with `` SHOW `` and `` LINK `` leaves under it; `relationships-scene` adds Last scene together this way.
