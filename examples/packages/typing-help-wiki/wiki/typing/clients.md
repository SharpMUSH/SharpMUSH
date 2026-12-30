A MUD client takes part over GMCP. While its player types, it sends

`Client.Typing {"is":true,"since":1764371000000}`

when typing starts, and again every 10 seconds while it goes on. `since` is when typing started, in milliseconds since 1970 UTC. It sends `Client.Typing {"is":false}` when the line is sent, when the input is cleared, and after about 10 seconds without a keystroke.

It is sent `Client.Typing.Local`, a list with one entry for each connection that started or stopped:

`[{"name":"Wren","id":"#12:1764000000","session":"3f9c0a1e7b2d4c55","is":true,"since":1764371000000,"ttl":30}]`

- `session` stands for one connection. Show a player while any of their sessions is typing.
- `ttl` is how many seconds to keep showing them without hearing again.
- A stopped entry has `is` false, and no `since` or `ttl`.

A client that lists GMCP modules in `Core.Supports` is sent this only when it lists `Client`. A Mudlet script adds it with
`sendGMCP([[Core.Supports.Add ["Client.Typing 1"] ]])`.

**See also:** [[typing|help:typing.typing]] · [[gmcp|help:gmcp.gmcp]]
