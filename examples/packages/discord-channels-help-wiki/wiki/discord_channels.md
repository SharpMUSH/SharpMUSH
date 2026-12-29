A game channel can be joined to a Discord channel. What is said on the game channel is posted
in Discord under the speaker's name, and what Discord members post comes back onto the game
channel, with its usual `<Channel>` prefix.

- `+discord/channels` lists the joined channels, and who sees each Discord channel.
- `+discord/channel <channel>=<Discord channel id>` joins a game channel to a Discord channel.
- `+discord/channel <channel>=new` has the bot create a Discord channel for it.
- `+discord/channel/remove <channel>` parts them again. Both channels stay.
- `+discord/channel/delete <channel>=<Discord channel's name>` parts them and deletes the Discord
  channel, with every message in it. Only for a Discord channel the bot created.

Everyone may use `+discord/channels`. The other commands are for admins, who hold `discord.admin`.
To join a channel they must also own it or hold `chat.admin`. For `new`, staff first choose the
Discord category that new channels go in, with `@discord/category`.

## Who may use these commands

`+config discord-channels/manage-lock` is a lock, and only those who pass it can change Discord
channels, `+group/discordchannel` included. It is `perm^discord.admin` until staff change it:

- `+config discord-channels/manage-lock=perm^discord.admin|role^storyteller` lets the role in too.
  Its members can change only channels they own, unless they also hold `chat.admin`.
- `+config/reset discord-channels/manage-lock` goes back to admins only.

Changing the setting needs `discord.admin`. `@discord` and the portal's Discord page always do.

## Who sees the Discord channel

When everyone may join the game channel, every member with a linked game account can speak in its
Discord channel. When the game channel is for staff only, or has a see or join lock, only players
who may join it see the Discord channel. Changing the lock changes who sees it, within five minutes.
When a channel everyone could join gets a lock, the next line on either side hides its Discord
channel, and a line said in the game then is not posted. `+discord/channel/follow <channel>` hides
it at once.

- `+discord/channel/open <channel>` shows the Discord channel to every linked member, whoever may
  join in the game. They also see what was said there before.
- `+discord/channel/follow <channel>` goes back to only those who may join.
- `+discord/channel/confirm <channel>=<Discord channel id>` joins a channel that is open like that from
  the start.
- `+discord/channel/unrestricted <channel>` lets Discord members without a game account speak.
  `+discord/channel/restrict <channel>` limits it to linked members again.

When the Discord channel gets another lock, with `@discord/restrict` or on the portal, what is said
in the game is not posted there. `+discord/channel/follow <channel>` puts the game channel's lock back.

A player sees it once their Discord account is linked: they type `/link` in the Discord server.
To speak there as a character, they type `/speakas <character>` in that Discord channel.

## Example

```
> +discord/channel Public=1427000000000000001
DISCORD: Public goes to Discord channel 1427000000000000001, and what is posted there comes back.
DISCORD: Linking Discord channel 1427000000000000001 too. +discord/channels shows when it is linked.
```

Output: a line from a linked member shows as their character, `<Public> Ann says, "Hi."`, and one
from a member without a game account as `<Public> [D] Mercutio says, "Hi."`.

Only lines whose speaker passes the Discord feed's send lock reach Discord. Renaming the game
channel parts it from Discord: remove the old name with `+discord/channel/remove`, then join again.
