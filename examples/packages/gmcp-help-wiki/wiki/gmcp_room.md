A MUD client such as **Mudlet** can draw a map and a list of who is here from the GMCP **Room** package. You do nothing: when you move, connect or someone comes and goes, your client is sent:

- **Room.Info**: the room's number, name, area, environment, coordinates and the exits you can see, each to the number of the room it leads to.
- **Room.Players**: everyone here, you included.
- **Room.AddPlayer** and **Room.RemovePlayer**: someone arrived or left.

A client that lists GMCP modules when it connects is sent these only when it listed `Room`. Mudlet does.

## Building for a mapper

- A room's **area** is its `AREA` attribute, or else the name of its zone.
- Its **environment** is its `ENVIRONMENT` attribute, such as `forest`.
- Its **coordinates** are its ``MAP`COORDS`X``, ``MAP`COORDS`Y`` and ``MAP`COORDS`Z`` attributes, as the World map reads them. A room with none is sent none.
- A player's `FULLNAME` attribute is the name shown in full.

Staff can name other attributes: `+config gmcp`.

**See also:** [[gmcp items|help:gmcp.gmcp_items]] · [[gmcp char|help:gmcp.gmcp_char]] · [[gmcp comm|help:gmcp.gmcp_comm]]
