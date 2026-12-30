The Notifications object in the master room keeps what can notify a player, as `` DATA`KIND`<NAME> `` with its description and `` DATA`KIND`<NAME>`DEFAULT ``, 1 when it is on until a player turns it off. `` DATA`PREVIEW`DEFAULT `` is whether a new player sees message text: 0. Each player's choices are on the player, as `` NOTIFY`<NAME> `` and `` NOTIFY`PREVIEW ``: 1 or 0, unset meaning the default.

## Adding a kind

A package adds a kind by setting those two attributes on the Notifications object, and sends one from an object that controls it, such as the event handler:

`` @trigger/args <notifications object>/API`SEND=to,<player>,kind,<NAME>,title,<title>,text,<text>,path,<portal page>,topic,<topic> ``

It sends nothing when the player turned that kind off, and leaves the text out unless they turned preview on. The kind shows in `+notify` and on the portal page by itself. See `help @push`.
