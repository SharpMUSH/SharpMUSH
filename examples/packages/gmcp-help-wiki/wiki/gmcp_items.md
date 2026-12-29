A MUD client such as **Mudlet** can show what you carry and what lies in the room in a window of its own, from the GMCP **Char.Items** package:

- When you connect, and when your client asks, it is sent **Char.Items.List**: what you carry, and what lies in your room.
- When you move, it is sent the things in your new room.
- When a thing reaches or leaves your hands or your room, it is sent **Char.Items.Add** or **Char.Items.Remove**.

Players are not items: your client lists them from the Room package. See [[+help gmcp room|help:gmcp.gmcp_room]].

Staff: `+config gmcp`.

**See also:** [[gmcp room|help:gmcp.gmcp_room]] · [[gmcp char|help:gmcp.gmcp_char]]
