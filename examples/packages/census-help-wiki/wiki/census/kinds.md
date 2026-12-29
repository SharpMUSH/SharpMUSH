A package adds a kind of dimension by putting an attribute named `` KIND`<NAME> `` on the Census. It
gets a list of characters as `%0`, the dimension's path as `%1` and the reader as `%2`, and
returns each one's value as the reader may see it, one line each, in the same order.

Two more attributes are optional. `` KIND`<NAME>`TEST `` decides a filter itself: it gets the
characters, the path, the comparison, the value and the reader, and returns the characters it keeps.
`` KIND`<NAME>`FIND `` gets the path, the comparison, the value and the reader, and returns the only characters
that can match, such as an index lists them, or `#-1` to look at everyone.
