Portraits come from each character's **IMAGE** attribute, which the profile gallery sets when they choose a portrait. An image the gallery stores is an address on this game, so `mud_url` (`@config mud_url`) must be the game's web address, which setup fills in. A portrait set by hand must be a web address, and visual (`@set me/IMAGE=visual`).

Portraits start with a player's next connection after `+config gmcp-beip/avatars=on`. They use the connection option `speakergmcp` (`help @sockset connection options`).

The stat pane shows what `+config gmcp/vitals` and `+config gmcp/status` name, as gmcp's Char.Vitals and Char.Status do, and changes when they change. `+config gmcp-beip/pane=<title>` names it.

`+config gmcp-beip/dock-url=/wiki` opens the wiki beside the text when a player connects; `+config gmcp-beip/dock-side=left` moves it. Empty opens nothing.
