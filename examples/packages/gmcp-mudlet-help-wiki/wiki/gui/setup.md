An **interface package** is a Mudlet package (a `.mpackage` file: a zip of Lua scripts and their settings) that draws the game's own windows inside Mudlet. Mudlet downloads it from the address the game sends with `Client.GUI`, and installs it.

With nothing set, the game offers the interface SharpMUSH ships, from `<mud_url>/mudlet/sharpmush-ui.mpackage`. It needs `mud_url` (`@config mud_url`) to be the game's web address, which setup fills in.

To offer your own:

1. Download the shipped one from that address, or start from nothing.
2. Change it in Mudlet, export it from Mudlet's Package Exporter under a name of your own, and put the file on a web server.
3. `+config gmcp-mudlet/gui-url=<address>` offers it instead, and `+config gmcp-mudlet/gui-version=<version>`, changed with each new file, makes Mudlet install it again.

`+config gmcp-mudlet/gui=off` offers no interface. `+config gmcp-mudlet` lists every setting, the map and Discord ones too.

The Discord settings work whether or not an interface is offered: Mudlet asks for them when it connects, and does so only while Discord is running on the player's computer.
