![GMCP for BeipMU logo](logo.webp)

# gmcp-beip

An add-on to [`gmcp`](../gmcp/) for [BeipMU](https://github.com/BeipDev/BeipMU), which lists `Beip.Id`,
`Beip.Stats` and `WebView` in its GMCP `Core.Supports`. It adds what is BeipMU's own:

| Part | Sent | When |
|---|---|---|
| The speaker's portrait beside a line | `beip.line.id "#12:1761800000"` just before the line, then `beip.ids {"#12:1761800000":{"url":"…","hover-text":"Wren"}}` | Each line someone said, posed or emitted, and each channel line and page; `beip.ids` when the client asks (`beip.id.request`) |
| A stat pane | `Beip.Stats {"Character":{"values":{"00_Hp":{"prefix-length":3,"range":{"value":25,"max":40}}}}}` | Whenever gmcp sends `Char.Vitals` or `Char.Status`: on connect, and when one of their attributes changes |
| A docked page | `WebView.Open {"id":"<game name>","dock":"right","url":"https://example.org/wiki"}` | On connect, when `dock-url` names a page |

- Portraits use the engine's `speakergmcp` connection option (`help @sockset connection options`): the event
  handler sets it to `beip.line.id` on each new connection whose client listed `Beip.Id`, and the engine then
  sends the speaker's objid just before each line they spoke. A portrait is the character's visual `IMAGE`,
  the one the profile gallery sets; an address the gallery stores gets `mud_url` in front of it.
- The stat pane follows gmcp's `vitals` and `status` settings through gmcp's `` HOOK`GMCP`CHAR`<NAME> `` hook,
  so it needs no watches of its own. A vitals attribute with a `MAX<attribute>` beside it is a bar; for a tree
  attribute the maximum is in the same branch (`` STATS`HP `` and `` STATS`MAXHP ``). The rows each connection
  was last sent are kept on the player as `` BEIP`ROWS`<descriptor> `` (wizard-only, cleared when the connection
  closes); when the settings change them, the pane is emptied before the new rows are sent.
- BeipMU asks the player before it opens a docked page, unless they told it to always allow the game.

## Objects

- The event handler (`{{$event_handler}}`) carries `` PLAYER`CONNECT`GMCPBEIP ``, `` PLAYER`DISCONNECT`GMCPBEIP ``, `` SOCKET`GMCP`GMCPBEIP ``,
  `` HOOK`GMCP`CHAR`BEIP `` and the `` FUN`BEIP`* `` functions. It is a wizard, so `@sockset` may set a
  connection that is not its own.
- **BeipMU Client** carries the settings and the `+help beipmu` topics.

## Settings: `+config gmcp-beip`

| Setting | Default | What |
|---|---|---|
| `avatars` | on | Portraits beside lines, from a player's next connection |
| `stats` | on | The stat pane |
| `pane` | `Character` | The stat pane's title |
| `dock-url` | empty | A page to dock on connect: a web address, or a portal path such as `/wiki` |
| `dock-side` | `right` | `left`, `right`, `top` or `bottom` |
