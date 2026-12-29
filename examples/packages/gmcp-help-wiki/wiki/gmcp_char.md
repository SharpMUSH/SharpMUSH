A MUD client such as **Mudlet** can draw gauges for your health and other stats from the GMCP **Char** package. When you connect, your client is sent:

- **Char.Name**: your name, and your name in full.
- **Char.Vitals**: your health and the like, such as `hp` and `maxhp`, which Mudlet draws as gauges.
- **Char.Status**: your name and the game's other stats about you, such as your level.

Each is sent again the moment one of its stats changes, and Char.Name when you are renamed.

Which attributes are vitals and which are status is the game's choice: `+config gmcp`. A `FULLNAME` attribute on you is your name in full.

## For staff

The package hears about a change through `@attribute/watch`: each vitals and status attribute is watched (added to the attribute table first when it is not there), and ``WATCH`<attribute>`GMCP`` on the event handler sends the update. An attribute already watched with another pattern is left alone and not sent; the GMCP object's ``DATA`FOREIGN`` lists them. See `help @attribute watch`.

**See also:** [[gmcp room|help:gmcp.gmcp_room]] · [[gmcp items|help:gmcp.gmcp_items]] · [[gmcp comm|help:gmcp.gmcp_comm]] · [[gmcp commands|help:gmcp.gmcp_commands]]
