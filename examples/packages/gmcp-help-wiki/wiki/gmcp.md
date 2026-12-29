**GMCP** is how a MUD client such as **Mudlet** is told things apart from the game's text, so it can draw a map, gauges, an inventory window or a chat window. Your client asks for it when it connects; you do nothing.

This game sends:

- **Room**: where you are and who is here, for a mapper. [[+help gmcp room|help:gmcp.gmcp_room]]
- **Comm**: channel lines and pages, for a chat window. [[+help gmcp comm|help:gmcp.gmcp_comm]]
- **Char.Items**: what you carry and what lies about. [[+help gmcp items|help:gmcp.gmcp_items]]
- **Char**: your name, gauges and status. [[+help gmcp char|help:gmcp.gmcp_char]]
- **Char.Commands**: the commands your context offers, and the words your client completes. [[+help gmcp commands|help:gmcp.gmcp_commands]]

A client that lists the GMCP modules it wants when it connects is sent only those. One that lists none, such as TinTin++ or MUSHclient, is sent everything.

`terminfo(me)` shows `gmcp` when your connection agreed to GMCP, and `gmcpsupports(me)` the modules your client listed.

Staff choose which modules the game sends, and the attributes they read: `+config gmcp`.

**Subtopics:** [[char|help:gmcp.gmcp_char]] · [[comm|help:gmcp.gmcp_comm]] · [[commands|help:gmcp.gmcp_commands]] · [[items|help:gmcp.gmcp_items]] · [[room|help:gmcp.gmcp_room]]
