`+gui` shows whether the game offers **Mudlet** an interface package: windows, gauges and a map drawn from what the game sends over GMCP. A game that has not made one of its own offers the one SharpMUSH ships.

- `+gui on` offers it to your client each time you connect, and offers it now. This is how it starts.
- `+gui off` stops offering it. An interface Mudlet already installed stays until you remove it in Mudlet's Package Manager.

Mudlet installs the package when the game offers it, and again when its version changes, unless its preference *Allow server to install script packages* is off.

SharpMUSH's own interface puts a panel on the right of the game's text: the room with its exits, who is here and what you carry; a gauge for each value the game sends with a maximum, such as hp; the commands for what you are doing, which you click to send; a chat window for channel lines and pages; and a map drawn as you walk. Tab completes the commands you may run. `interface hide` and `interface show`, typed in Mudlet, take the panel away and bring it back.

The game can also send Mudlet its **map**, and fill in your **Discord** status with the game's name and the character you play: staff choose with `+config gmcp-mudlet`.

**See also:** [[gmcp|help:gmcp.gmcp]] · [[gmcp room|help:gmcp.gmcp_room]] · [[gmcp char|help:gmcp.gmcp_char]] · [[gmcp comm|help:gmcp.gmcp_comm]]
