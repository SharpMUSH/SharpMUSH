**GMCP** is how a MUD client such as **Mudlet** is told things apart from the game's text, so it can draw a map, gauges, an inventory window or a chat window. Your client asks for it when it connects; you do nothing.

This game sends:

- **Room**: where you are and who is here, for a mapper. [[+help gmcp/room|help:gmcp.gmcp/room]]
- **Comm**: channel lines and pages, for a chat window. [[+help gmcp/comm|help:gmcp.gmcp/comm]]
- **Char.Items**: what you carry and what lies about. [[+help gmcp/items|help:gmcp.gmcp/items]]
- **Char**: your name, gauges and status. [[+help gmcp/char|help:gmcp.gmcp/char]]
- **Char.Commands**: the commands your context offers, and the words your client completes. [[+help gmcp/commands|help:gmcp.gmcp/commands]]

A client that lists the GMCP modules it wants when it connects is sent only those. One that lists none, such as TinTin++ or MUSHclient, is sent everything.

`terminfo(me)` shows `gmcp` when your connection agreed to GMCP, and `gmcpsupports(me)` the modules your client listed.

Staff choose which modules the game sends, and the attributes they read: `+config gmcp`.
