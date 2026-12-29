<!-- help-article
{
  "corpus": "help",
  "id": "discordlink",
  "lookup": "discordlink()",
  "since": "0.9.0",
  "aliases": [],
  "listedIn": ["function list objects"],
  "sections": []
}
-->
# discordlink()

`discordlink(<channel id>[, <fact>])`

One fact about a Discord channel the game has linked. The answer is `#-1 NO SUCH LINK` for a channel the game has not linked, and `#-1 INVALID CHANNEL ID` for an id that is not a number.

The facts are:

- `access` (the default): who may use the channel. `locked` when only members who pass its lock see it, `restricted` when only linked members may post, and `unrestricted` when anyone on the Discord server may
- `name`: the channel's name on Discord
- `server`: the Discord server's name
- `lock`: the channel's lock, or nothing
- `holder`: the objid of the object that set the lock, whose attributes an evaluation lock reads, or nothing
- `members`: how many members the lock lets in, or nothing when there is no lock
- `hidden`: `1` once Discord hides the channel from everyone who does not pass its lock, `0` until then, or nothing when there is no lock
- `created`: `1` when the bot created the channel, otherwise `0`
- `problem`: why the channel is stopped or does not follow its lock, or nothing

Like `@discord`, it needs the `discord.admin` permission; without it the answer is `#-1 PERMISSION DENIED`. A package object that reads it holds the Discord Admin role, as the discord-channels package's Discord Channels object does.

```sharp
> think discordlink(1234567890123456789)
```

Output: unrestricted

See [@discord restrict] and [@discord locks].
