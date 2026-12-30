![Channel and page feed logo](logo.webp)

# comm-feed

The ``CHANNEL`MESSAGE``, ``PAGE`MESSAGE``, ``PLAYER`CHANNELS``,
``PLAYER`FEEDS``, ``CHANNEL`WHO`` and ``MAIL`RECEIVED`` event handlers, delivered as an attach-mode package (decision
20.3). They are what fills the web portal's Play sidebar **Channels** and
**Pages** groups and its channel view and member list, as `room-contents` fills *Here* and *Exits*,
and what tells the portal that new @mail has arrived.

- **`comm.channels`** — `{"v": 2, "viewer": {…}, "channels": [ … ]}`, every
  channel the player may see, each saying whether they are on it, how many
  are, its description and whether they gagged it. It is sent to that player
  on connect, on resume (a reloaded page keeps its session), and whenever
  their list changes (join, leave, their own channel flags, a rename or
  deletion). The Play drawer lists the joined ones and browses the rest.
  With another package in the `sources` slot it also has `"sources"`: that
  package's feeds, listed in a section of their own.
- **`comm.message`** — `{"v": 2, "kind": "channel" | "page", …}`, one channel
  line or page, sent only to the players who received it: the engine names
  them, after every channel lock, gag, mute, `@chatformat`, page lock, HAVEN
  and interaction check has run. The package never widens that list. Each
  line carries `id`: for a channel line, the id the portal's recall endpoint
  returns for it; for a page, the id the page log keeps it under (when the
  game has `page_log` on).
- **`comm.who`** — `{"v": 2, "channel": "…", "member": {"name", "objid"},
  "online": true | false}`, a member coming onto or going off a channel's
  member list (connect, disconnect, join, leave, hiding on the channel), sent
  only to the members whose view of the list changed. The portal reads the
  whole list from `api/comm/channels/{channel}/who` when it opens a channel and
  keeps it current with these.
- **`mail.new`** — `{"v": 2, "number": 3, "from": "…", "fromObjid": "…",
  "subject": "…", "urgent": false}`, one @mail that reached the player's
  inbox, sent to their connections alone (the portal's background one included). The portal updates the
  Mail button's unread count and shows a notice with **Read**.

A connect or disconnect line on a channel (style `presence`) is not sent as a
`comm.message`: the member list shows who is on the channel instead. Players on
a terminal still see those lines as before, on every channel without the
`quiet` privilege.

There are no unread counts in the payloads: the engine does not know what a
player has read. The portal works them out from its own read markers.

It manages only these attributes (and its ``FUN`COMM`*`` helpers) on the
configured `event_handler` object (`{{$event_handler}}`, `#9` by default). It
never creates or destroys the object, and uninstalling leaves the object's
other softcode untouched.

The payload shapes, the event arguments and the tests are in
[`docs/softcode/comm-feed-handler.md`](../../../docs/softcode/comm-feed-handler.md).

## Listing another system's feeds

A package can put the feeds of its system (`help @feed`) in the Play sidebar,
beside the channels, with unread counts, history, a member list and a box to
talk in. `radio-play` does this for `+radio`. Such a package:

1. fills the `comm-feed/sources` slot with an attribute named ``SOURCE`<KIND>``,
   which returns the section for one player as JSON;
2. taps the feed kind, and sends each new line with ``FUN`API`COMM`LINE``;
3. sets ``FEED`<KIND>`MESSAGE`` and ``FEED`<KIND>`WHO`` on the kind's owner, for
   history and the member list (`help @feed play`).

The list is sent again whenever the player joins, leaves, gags or ungags one of
those feeds. For any other change, call ``FUN`API`COMM`REFRESH`` with the objids
of the players whose list changed. The JSON, the arguments and an example are
under *Sources* in the handler document linked above.

## Customising

| Attribute | Decides |
|---|---|
| ``FUN`COMM`VIEWER`` (`%0` objid) | who is pushed to (default: a connected player) |
| ``FUN`COMM`LISTENER`` (`%0` objid) | who a channel list is made for: a viewer with a portal or GMCP connection |
| ``FUN`COMM`RECIPIENTS`` (`%0` objids) | who a `comm.message` or `comm.who` goes to — it can narrow the engine's list, never widen it |
| ``FUN`COMM`TEXT`` (`%0` or `%<style>`, `%1` or `%<name>`, `%2` or `%<message>`) | the `text` of a line |
| ``FUN`COMM`CHANNELROW`` / ``FUN`COMM`CHANNELS`` | the `comm.channels` rows and payload |
| ``FUN`COMM`MESSAGE`` | the `comm.message` payload |
| ``FUN`COMM`WHO`` | the `comm.who` payload |
| ``FUN`COMM`MAIL`` | the `mail.new` payload |

Each handler is the attribute below its event (``PAGE`MESSAGE`COMMFEED``), so
another package can hear the same event with an attribute of its own beside it
(`help event`). To silence one of them, blank it (`&PAGE`MESSAGE`COMMFEED #9=`); to
remove them all, `@package uninstall comm-feed`.
