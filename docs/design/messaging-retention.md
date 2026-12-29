# Messaging retention, budgets and delivery

How long each kind of message lives on the broker, what bounds the space it takes, and what happens
when a handler fails. Binding for `SharpMUSH.Messaging/NATS` and the ConnectionServer's replay store.
Issues: #1455 (byte budgets), #1456 (transport vs replay retention), #1457 (retry and ACK
semantics), #1461 (bounded replay reads).

## Three stores, three jobs

| Store | Written by | Read by | Job | Retention | Full |
|---|---|---|---|---|---|
| `SHARPMUSH-CS` | ConnectionServer | engine (`Server`) | queue of client input and connection events | interest, `SHARPMUSH_NATS_MAX_AGE` (1h) | discard-new: the next publication is refused |
| `SHARPMUSH-MS` | engine | ConnectionServer | queue of output and session control | interest, `SHARPMUSH_NATS_MAX_AGE` (1h) | discard-new |
| `TERMINAL_REPLAY_V2` | ConnectionServer | ConnectionServer, on reconnect | archive of rendered browser frames | limits, `Replay:RetentionHours` (24h), `Replay:MaxFrames` + 1 per session; purged at session end, except a session whose hold ran out, kept for its tab to recall | discard-old: the oldest frames go |

The bus streams are queues, not archives. Interest retention removes a message once every consumer
that wants it has acknowledged it, so a bus stream's size is the unprocessed backlog: zero while the
consumers keep up. A subject no consumer wants is not retained at all — that is how transient
notifications behave. Browser replay is the only archive, kept by the store built for it; the bus
keeps no second copy of what it carried.

Discard policy follows what the data is. On a bus stream the oldest message is work nobody has done
yet (a command, an output frame), so a full stream refuses the newest publication instead of
silently deleting it; the publisher sees a `NatsJSApiException` and the refusal is counted. On the
replay stream the oldest frames are the least useful, so they go first; a reconnect that needs one is
told its history is incomplete (below).

WorkQueue retention was not used: it cannot be reached by updating an existing stream, and interest
retention gives the same "acknowledged means gone" result for these single-consumer subjects.

## Budgets

| Budget | Setting | Default |
|---|---|---|
| Each bus stream | `SHARPMUSH_NATS_MAX_BYTES` (bytes) | 512 MiB |
| Bus backlog age | `SHARPMUSH_NATS_MAX_AGE` (`30m`, `1h`, seconds) | 1h |
| Replay stream | `Replay:MaxBytes` (`Replay__MaxBytes`) | 2 GiB |
| Replay age | `Replay:RetentionHours` | 24 |
| Frames one reconnect may replay or recall, and one session keeps (one more, the anchor) | `Replay:MaxFrames`, 0 for none | 10 000 |
| JetStream on the server | `jetstream { max_file_store }` in `nats.conf` | 6 GB |

JetStream reserves each stream's `MaxBytes` against `max_file_store` when the stream is created, so
the server budget must exceed the sum of the stream budgets (about 3 GiB by default) or creation
fails with "insufficient storage resources". Left unset, `max_file_store` is 75% of the disk free at
startup; the test and dev containers set it explicitly so a nearly full disk does not break them.

`NatsOptions.Validate` rejects a missing or contradictory budget (no byte budget, a message limit
larger than the stream) at startup, and an unreadable environment value stops startup rather than
falling back to a budget nobody chose.

Only a stream's publisher reconciles its configuration (`NatsStreamPolicy.ApplyAsync`). The
consuming process creates the stream from the same definition when it is missing and otherwise
leaves it alone (`EnsureExistsAsync`), so the two processes cannot undo each other's settings on
restart. Change a budget through the settings above: the owning process re-applies them on its next
start, so an edit made with `nats stream edit` lasts only until then.

## Message families

| Family | Messages | Lifetime need | After a consumer outage |
|---|---|---|---|
| Client input | `TelnetInput`, `WebSocketInput` | until the engine queues it | delivered on restart if still within the backlog age |
| Connection metadata | `NAWSUpdate`, `GMCPSignal`, `MSDPUpdate`, `*Negotiated` | until applied; idempotent | delivered on restart; reapplying is harmless |
| Connection lifecycle | `ConnectionEstablished`, `ConnectionClosed`, `SessionResume*`, `SessionResumed` | until applied | delivered on restart; the engine checks the session incarnation |
| Output | `TelnetOutput`, `*Prompt`, `MarkupOutput`, `WebSocketOutput`, `GMCPOutput`, `Broadcast` | until sent to the socket, or the connection is gone | delivered on restart; output for a connection that no longer exists is dropped by the handler, deliberately |
| Engine control | `DisconnectConnection`, `UpdatePlayerPreferences`, `ClearPlayerOutputPreferences`, `UpdateColorStyle`, `MainProcessReady`, `MainProcessShutdown` | until applied | delivered on restart |
| Browser replay | rendered frames | until the session ends or the retention age | replayed after the client's last sequence |

A consumer identity created for the first time (`DeliverPolicy.New`) starts at the next message: a
new durable name must not run a backlog of commands meant for a consumer that no longer exists. An
existing durable consumer keeps its position, so a restart resumes where it stopped.

## Handler failures

`NatsJetStreamConsumerService.HandleDeliveryAsync` decides each delivery:

| Case | Outcome |
|---|---|
| Handler returns | ACK |
| Payload empty or not the registered type | terminate (`AckTerminate`), never run |
| Handler throws `RetryableMessageException` | retried in place with doubling backoff (`HandlerRetryDelay`, 250 ms) up to `HandlerMaxAttempts` (3) runs, sending in-progress so the broker does not redeliver meanwhile; then terminate |
| Handler throws anything else | terminate after one run |
| A message this process already finished arrives again (same sequence and stored time) | ACK without running the handler |

Retrying is opt-in. Only the handler knows whether it failed before doing anything; a handler that
may have queued a command or sent output must not be run again, so an ordinary exception is
terminal. Retries happen in place rather than through a delayed NAK so later messages on the subject
stay behind the failing one and keep their order, and the attempt cap bounds how long one message
can hold its subject. A terminated message is removed from an interest stream and never redelivered.

## Durability boundaries

- **ACK means handled, not executed.** The input consumers hand a command to the in-memory scheduler
  and return; the ACK follows. If the engine process dies after that, the queued command is lost with
  the scheduler — the bus does not cover it.
- **Process loss before the ACK** leads to redelivery after `AckWait` (30 s), up to `MaxDeliver` (5)
  deliveries in all. The handler runs again, so a message whose handler had finished but whose ACK
  was never sent is handled twice. That window is the time between a handler returning and its ACK
  reaching the broker.
- **A lost ACK on a live process** (broker reconnect) is recognised: the consumer remembers the last
  4 096 messages it finished per durable consumer, by sequence and stored time, and acknowledges a
  redelivery of one without running the handler. The memory is per process, so it does not span a restart.
- **A full bus stream** refuses new work. The publisher sees the failure; nothing already queued is
  lost.

## Power loss

One broker has no replica, so its disk is the only copy. JetStream writes through the operating system's
cache and forces it to the disk every `sync_interval`. A machine that loses power, or a VPS its host stops
without a shutdown, loses what was not synced.

On a bus stream that can be more than the newest messages. The stream is empty while its consumers keep up,
so its last sequence number is held only in small files that are rewritten all the time, and the broker can
come back with the stream numbered from an earlier point, or from 0. The durable consumers' positions are
stored apart and can survive. A consumer waiting for message 500 747 on a stream that restarted at 1
receives nothing, while every publication is accepted: the site answers, sockets open, and no input
reaches the engine.

Three things prevent that:

| Layer | What it does |
|---|---|
| `sync_interval: 1s` in `nats.conf` | bounds the loss to about the last second, the numbering included |
| NATS 2.14 | resets a consumer that is ahead of its stream when the broker starts; 2.10, which SharpMUSH shipped before, only logs it |
| `NatsBrokerMonitor` | finds a consumer ahead of its stream at startup and every `MonitorInterval` (30 s), whatever the broker's version, and moves the stream's numbering past it |

The monitor's repair discards what was published to that stream since the loss. Those are commands and
connection events nobody read; running them minutes late would be worse than dropping them.

After a repair by the broker, sequence numbers are given out a second time. The consumer therefore knows a
finished message by its sequence and the time it was stored, not by the sequence alone.

## Browser replay reads

A reconnect opens the replay (`ITerminalReplayStore.OpenAsync`) before its resume token is consumed,
and gets either the frames or an `IncompleteReplay` with the reason:

- **Expired** — the client's last frame is no longer retained. The read starts at that frame, and a
  session's frames leave the stream oldest first (age, byte budget, purge), so finding it proves every
  later one is still there. A client with no frames yet (`lastSeq` 0) has no anchor to check.
- **OverBudget** — more frames are pending than `Replay:MaxFrames`.

Either way the resume never goes on with a silent gap. A client that reads a recall (`"recall":true` in its
resume frame) keeps its session: the server opens the frames still kept the way a recall does (the newest
`Replay:MaxFrames` after the client's last frame), sends `reattached`, then `{"type":"linesLost"}`, then
those frames. If some of them are gone before they are read, a second `linesLost` follows them. The portal
shows the note where the frame arrives. A client that does not read a recall starts a fresh session.

The frames are read from the broker `PageSize` (64) at a time and each page is sent before the next is
fetched, so a replay holds at most one page of frames in memory however long the history, and
concurrent reconnects each hold their own page. The count is fixed when the replay opens, so a busy
session cannot make it endless. The resume holds the session's `OutputGate` for the whole replay, so
live output waits behind it and cannot overtake. If retained frames vanish while a replay is being
sent, reading throws `ReplayInterruptedException`: the resume fails without issuing a new token and
the socket is closed, so the client's next reconnect learns the history is gone.

## Recall after a hold runs out

A browser session whose socket drops is held for `Session:GraceSeconds` (1800, 30 minutes). When nothing resumes it
in that time the game disconnects it as usual, but its frames are not purged: the ConnectionServer
seals it (`IResumeTokenStore.SealAsync`, the `sealed.<hash>` key in the `terminal_resume` bucket)
with the character it played, and the account when the connection was bound through one (telnet
account mode; the portal's Play signs in with a login token and binds none). Only a play session
logged in as a character is sealed; the portal's background terminal, a logout, `QUIT`, `@boot` and a
ban purge as before.

The tab that held the session still has its resume token and last frame number. Its next resume finds
the session gone and the seal there. The token is spent first: the request that spends it owns the
ended session, and one that loses the race leaves it alone. When the resume frame says
`"recall":true`, the engine is asked (`SessionRecallRequestMessage`) whether the character's account,
when it has one, may still sign in (and is still the account the session was bound through, when
there was one), the character is no guest, it may connect from this address and logins are open to
it; no answer in time counts as no. Then the tab gets `recallStart` (when the session ended, and
whether every missed frame is still kept), the frames after its last one as `seq` envelopes, and
`recallEnd` (whose `complete` is false when frames were evicted while they were being sent), before
its fresh session's `resumeToken`. Whatever the answer, the owner then releases the session's frames,
seal and tokens, so a session is recalled once.

Output written while the hold runs out lands in the kept frames: a write that finds the session
ended purges only when the ending keeps nothing.

`ITerminalReplayStore.OpenRecallAsync` reads like a replay, but never refuses: when the tab's last
frame was evicted it sends what is left and says so, and past `Replay:MaxFrames` it sends the newest.
The stream keeps at most `Replay:MaxFrames` + 1 frames per session (`MaxMsgsPerSubject`), so a sealed
session nobody comes back for holds no more than its share until `Replay:RetentionHours` ends it.
A recall also needs the tab's resume token, which lives one retention period from when it was minted
and is renewed every half period while the tab is connected: a tab can come back for at least half
of `Replay:RetentionHours` after it dropped, and at most all of it.

## Observability

On the `SharpMUSH` meter (Prometheus `/metrics` on both hosts):

| Instrument | What |
|---|---|
| `sharpmush.messaging.publish.rejected` | refused or unconfirmed publications, by `stream` and `reason` (`full`, `timeout`, `error-<code>`) |
| `sharpmush.messaging.handler.retries` | in-place retries, by `consumer` |
| `sharpmush.messaging.handler.terminal_failures` | terminated messages, by `consumer` and `reason` |
| `sharpmush.messaging.handler.duplicates` | redeliveries acknowledged without running again |
| `sharpmush.messaging.subscription.dropped` | core messages the server's portal bridge dropped because a subscription's buffer (16,384) was full, by `subscription` (the subscribed subject) |
| `sharpmush.messaging.stream.rewinds` | streams found numbered behind their own consumers and repaired, by `stream` (see "Power loss") |
| `sharpmush.messaging.stream.bytes` / `.messages` / `.max_bytes` | per stream, every `MonitorInterval` (30 s) |
| `sharpmush.messaging.consumer.pending` / `.ack_pending` / `.redelivered` | per durable consumer |
| `sharpmush.messaging.jetstream.storage.used` / `.available` | the account's file storage against `max_file_store` |

`NatsBrokerMonitor` takes the readings and logs a warning when a stream or the storage budget is
four-fifths full. The host's own disk free space is the operator's to watch; NATS reports its
reserved and used storage at `/jsz` on the monitoring port.
