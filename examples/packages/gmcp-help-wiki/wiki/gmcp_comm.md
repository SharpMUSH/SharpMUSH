A MUD client such as **Mudlet** can keep a chat window apart from the game's text. Each channel line and page you see is also sent to your client as GMCP **Comm.Channel.Text**: the channel, who spoke, and the line as your screen shows it. **Comm.Channel.List** tells it the channels you are on and what to type to speak on each, when you connect and whenever you join or leave one.

Pages are filed under a channel called `page`, unless staff chose another name.

A client that lists GMCP modules when it connects is sent these only when it listed `Comm`. Mudlet does not list it by itself: a Mudlet script adds it with
`sendGMCP([[Core.Supports.Add ["Comm.Channel 1"] ]])`.

Staff: `+config gmcp`.

**See also:** [[gmcp room|help:gmcp.gmcp_room]] · [[gmcp char|help:gmcp.gmcp_char]]
