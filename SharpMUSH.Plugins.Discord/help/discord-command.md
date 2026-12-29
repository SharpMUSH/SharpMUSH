<!-- help-article
{
  "corpus": "help",
  "id": "discord-command",
  "lookup": "@discord",
  "since": "0.9.0",
  "aliases": ["discord"],
  "listedIn": ["@-general"],
  "sections": [
    {
      "id": "discord-setup",
      "heading": "Setting up the bot",
      "lookup": "@discord setup",
      "aliases": ["@discord/connect"]
    },
    {
      "id": "discord-channels",
      "heading": "Linked channels",
      "lookup": "@discord channels",
      "aliases": ["@discord/link", "@discord/unlink", "@discord/resume"]
    },
    {
      "id": "discord-restrict",
      "heading": "Restricted channels",
      "lookup": "@discord restrict",
      "aliases": ["@discord/gate", "@discord/unrestricted", "@discord/restrict"]
    },
    {
      "id": "discord-locks",
      "heading": "Locks on Discord channels",
      "lookup": "@discord locks",
      "aliases": ["@discord/refresh"]
    },
    {
      "id": "discord-lock-details",
      "heading": "Lock details on Discord channels",
      "lookup": "@discord lock details"
    },
    {
      "id": "discord-create",
      "heading": "Creating and deleting channels",
      "lookup": "@discord create",
      "aliases": ["@discord/category", "@discord/delete"]
    },
    {
      "id": "discord-members",
      "heading": "Linking members",
      "lookup": "@discord members"
    },
    {
      "id": "discord-speak",
      "heading": "Speaking from Discord",
      "lookup": "@discord speak",
      "aliases": ["@discord/speak"]
    },
    {
      "id": "discord-avatars",
      "heading": "Avatars",
      "lookup": "@discord avatars"
    },
    {
      "id": "discord-files",
      "heading": "Files",
      "lookup": "@discord files"
    },
    {
      "id": "discord-roles",
      "heading": "Roles",
      "lookup": "@discord roles",
      "aliases": ["@discord/map", "@discord/unmap", "@discord/drift"]
    },
    {
      "id": "discord-bans",
      "heading": "Game bans",
      "lookup": "@discord bans",
      "aliases": ["@discord/bans"]
    },
    {
      "id": "discord-events",
      "heading": "Scheduled events",
      "lookup": "@discord events",
      "aliases": ["@discord/event"]
    },
    {
      "id": "discord-event-fields",
      "heading": "Event fields",
      "lookup": "@discord event fields"
    }
  ]
}
-->
# @discord

`@discord[/<switch>] [<argument>[=<value>]]`

The Discord plugin links channels on a Discord server to the game, through a bot the game runs itself. Each linked channel is a feed, `discord/<channel id>`: every line sent on that feed is posted in the channel under the speaker's name, and a linked member's message in the channel comes back as a line on the feed, spoken by the character they chose.

`@discord` alone shows the bot's connection and the linked channels. The portal's Discord page, under Build & manage, does the same as these commands. Everything but `@discord/speak` needs the `discord.admin` permission. Nobody holds it until it is given, wizards included: `@role/assign <player>=discord-admin` gives the discord package's Discord Admin role, which allows it.

Discord ids are numbers. With Developer Mode on (User Settings, Advanced), right-click a channel, role or server and choose Copy ID.

- [@discord setup]: the bot's token and connection
- [@discord channels]: linking, unlinking and resuming channels
- [@discord restrict]: who may post in a linked channel
- [@discord locks], [@discord lock details]: who sees a linked channel on Discord
- [@discord create]: letting the bot create and delete Discord channels
- [@discord members]: linking Discord accounts to game accounts
- [@discord speak]: choosing who speaks for you in a channel
- [@discord avatars]: the pictures shown with lines, both ways
- [@discord files]: pictures and other files members attach to a message
- [@discord roles]: Discord roles that follow game roles
- [@discord bans]: banning on Discord when banned in the game
- [@discord events]: the game's events in Discord's Events tab
- [@discord event fields]: what an event's JSON holds

## Setting up the bot

Illustrated setup guide (screens, permissions and channel checks): [https://github.com/SharpMUSH/SharpMUSH/blob/main/docs/guides/discord-setup.md](https://github.com/SharpMUSH/SharpMUSH/blob/main/docs/guides/discord-setup.md).

- `@discord`
- `@discord/connect`

Each game makes its own Discord application in Discord's developer portal. On its Bot page, copy the token, untick Public Bot, and turn on Server Members Intent and Message Content Intent. Then store the token and connect:

```sharp
> @secret discord.token=<the token>
> @discord/connect
```

`@discord` says where the connection stands and what to do next when something is wrong. `@discord/connect` logs the bot in again with the token stored now; run it after changing the token or the intents.

Once Discord accepts the token, `@discord` ends with a line starting `Add the bot to a server:` and a link. Open it, pick the server and keep every permission it asks for.

## Linked channels

- `@discord/link <channel id>[=<lock>]`
- `@discord/unlink <channel id>`
- `@discord/resume <channel id>`

Install the discord package from the portal's Packages page first; it adds the `discord` feed kind. `@discord/link` then makes a webhook in the channel, which the bot posts through, and lets only members holding the Linked role send messages there. With a lock, only members who pass it see the channel on Discord: see [@discord locks]. These commands, and those in [@discord restrict], return the channel id at once and say how it went when Discord answers.

```sharp
> @discord/link 1234567890123456789
```

Output: Linked #ooc in My Game. Lines sent on the feed discord/1234567890123456789 are posted there. Only linked members may post there.

- `/unlink` stops posting, deletes the webhook, and puts back who may see and post in the channel as it was before. The feed and its lines stay in the game. If Discord refuses that permission change, the link stays listed with the error: give the bot the permission it needs and unlink again.
- `/resume` posts again after a link stopped. `@discord` shows why a link stopped in its State column: a webhook deleted twice within ten minutes, a permission the bot lost, or five posts refused within a minute.

Anything that sends a line on the feed posts it in Discord, such as `@feed/send discord/1234567890123456789=Server restart in ten minutes.` A line sent with `@feed/send/to` is not posted, and neither is one still waiting after a minute. See [@feed].

## Restricted channels

- `@discord/gate <channel id>`
- `@discord/restrict <channel id>[=<lock>]`
- `@discord/unrestricted <channel id>`

- `/gate` or `/restrict` makes the channel need a linked game account again. `/gate` also retries a permission change that failed while linking, and keeps the channel's lock. `/restrict` without a lock removes it: see [@discord locks].
- `/unrestricted` lets Discord members without a game account speak too, under their Discord name. Use it for a help channel for newcomers. The portal's Discord page does the same, channel by channel, and shows which channels are unrestricted.

To restrict a channel, the bot notes the channel's Send Messages and Send Messages in Threads settings for `@everyone` and the Linked role, then denies both to `@everyone` and allows both to Linked. Unlinking or unrestricting puts the noted settings back, but only where a setting still holds what the bot wrote: one someone has changed since is left alone, and so is every other permission. A channel linked before the bot noted settings has nothing to put back, so the bot clears its own values and those settings fall back to the category's or the server's.

An unrestricted channel still follows the Discord server's own permissions. In the game, a member without a game account speaks under their Discord name behind `[D]`, such as `[D] Mercutio`, and in Discord their message is replaced by the game's line under that name. `feedmsg(<id>,external_id)` gives their Discord id. A send lock on the feed, or on its kind, refuses those guests, since there is no game object to test it against; clear the lock only where anyone on Discord should be able to speak. A member whose game account is disabled or banned cannot speak there either.

## Locks on Discord channels

- `@discord/link <channel id>=<lock>`
- `@discord/restrict <channel id>=<lock>`
- `@discord/restrict <channel id>`
- `@discord/refresh [<channel id>]`

A lock decides who sees a linked channel on Discord. A member sees the channel, and may post there, while one of the characters on their linked game account passes the lock. Nobody else sees that the channel exists.

```sharp
> @discord/restrict 1234567890123456789=role^group-navy
```

Output: Only members who pass role^group-navy see #navy and post there. Letting them in now.

- `/link` with a lock links a channel and locks it. `/restrict` with a lock locks a linked channel, or replaces its lock.
- `/restrict` without a lock, or `/unrestricted`, removes the lock. Everyone who saw the channel before it was locked sees it again, with the messages posted in the meantime.
- `/refresh` checks who passes now, in one channel or in all of them.

The bot checks a member again when their roles, account or characters change, when they link or unlink their Discord account, and when they join the server. It checks everyone every five minutes, for locks that ask about something else.

Any lock works. See [@discord lock details] for the object a lock is read from, who else can see the channel, and what happens when Discord refuses.

## Lock details on Discord channels

See [@lock] for how to write a lock. The lock is held by the object that ran the command, so a lock on an attribute reads it from that object, with `%0` the Discord channel's id.

To hide the channel, the bot denies View Channel to `@everyone` and allows it to each member who passes, by name. No Discord role shows who is let in. The bot needs Manage Roles (called Manage Permissions in a channel's own settings).

- While Discord refuses to hide the channel, or to take a member out, nothing said in the game is posted there. `@discord` shows why.
- A Discord role with the Administrator permission sees every channel. So does a role that staff allow View Channel on this one. The portal's Discord page lists those roles.
- A member staff allow or deny View Channel by hand keeps that setting.
- A member speaks in the channel as a character of theirs that passes the lock.

## Creating and deleting channels

- `@discord/category`
- `@discord/category <category id>`
- `@discord/category off`
- `@discord/create <name>[=<lock>]`
- `@discord/delete <channel id>=<channel name>`

The bot can create Discord channels in one category you choose. It needs the Manage Channels permission. The link `@discord` shows asks for it once a category is chosen.

```sharp
> @discord/category 1234567890123456780
> @discord/create navy=role^group-navy
```

Output: Created and linked #navy in My Game. Lines sent on the feed discord/1234567890123456789 are posted there. Only members who pass role^group-navy see it and post there.

- `@discord/category` alone lists the categories and their ids. `off` stops new channels.
- `/create` creates a text channel and links it. A category holds 50 channels. A channel created with a lock is hidden from the start: see [@discord locks]. If you later unlink it or remove its lock, it stays hidden until you change who sees it on Discord.
- `/delete` deletes a linked channel the bot created, with every message in it. Discord cannot undo that, so the command needs the channel's name too. After `@discord/unlink`, the bot can no longer delete the channel.

When an object runs `/create`, its ``DISCORD`CREATED`` attribute runs once the channel is linked or could not be created. `%0` is the channel's id, or `#-1` and the reason in capitals, such as `#-1 ROLEPLAY IS FULL`. `%1` is the name asked for.

## Linking members

A member links their Discord account to their game account once. In the game's Discord server they type `/link`, and the bot answers, to them alone, with a link to open while signed in to the game's website. It works once, for ten minutes, and needs `mud_url` to be set. `/unlink` in Discord, or Unlink on the portal's account page, drops the link.

- A game account links to one Discord account, and a Discord account to one game account.
- Only an active account can link.
- A Discord account unlinked from one game account waits a week before it can link a different one.
- While a game account's ban stands, the Discord account that was linked to it cannot link another.

The bot gives every member linked to an active account a role named Linked, and takes it from everyone else. Only that role may post in restricted linked channels. Unrestricted channels do not require that role.

## Speaking from Discord

- `@discord/speak <channel id>`
- `@discord/speak/off <channel id>`
- In Discord: `/speakas <character>` in the channel you want to speak in.

Anyone may run these, as the character they want to speak as. In Discord, `/speakas` names a character you own, and the bot answers you alone. Either way, your Discord account must be linked to the character's game account, which must be active, and the choice is for that channel only. From then on, each message you post in that channel comes into the game as a line on its feed, spoken by that character, which must pass the feed's send lock each time. One character speaks per channel; choosing another replaces it. `/off` stops it.

This is not private: anyone who reads both the game and the channel can tell which Discord member plays the character.

In a restricted channel, a member with no character chosen gets a direct message saying how to choose one, and their messages do not reach the game. In an unrestricted channel, a member without a chosen character speaks under their Discord identity instead; choosing an owned character with `/speakas` or `@discord/speak` uses that character. Nothing that arrives from Discord is ever evaluated.

## Avatars

A line posted in Discord carries its speaker's portrait as its avatar: the character's `IMAGE` (see [IMAGE]), when it has the `visual` flag. Discord fetches it from the game's `mud_url` (see [@config net]).

- A character with no portrait posts with the member's Discord avatar, for a line they posted from Discord, and with the webhook's avatar otherwise.
- An emit, an announcement and a line sent `/as` another name post with the webhook's avatar.
- With no `mud_url`, or a picture on a local or private address, the post has the webhook's avatar, since Discord could not fetch it.

In the portal, a line from Discord shows the character's portrait, or the member's Discord avatar when the character has none or the member has no game account. A telnet client gets the text only.

## Files

A picture or other file attached to a message on Discord reaches the game as a link under its file name. A picture is drawn by clients that draw pictures.

Discord's own links to files stop working after a day, so the line holds an address on the game's website (`mud_url`) instead. Opening it gets a new link from Discord and forwards to it, so the file still opens from recall and from logs later on. The file stays on Discord; the game keeps no copy.

- A file deleted on Discord no longer opens. Neither does one in a channel the bot can no longer read.
- While the bot is not connected, a file may not open until it is again.
- Without `mud_url`, files open only in the portal.
- Anyone who has a file's address can open it, as with Discord's own links.

The addresses are signed with the secret `discord.files`, which the game makes itself. If it is cleared or changed, files in earlier lines no longer open.

## Roles

- `@discord/map`
- `@discord/map[/confirm] <game role>=<Discord role>`
- `@discord/unmap <Discord role>`
- `@discord/map/enforce <Discord role>` and `@discord/map/report <Discord role>`
- `@discord/drift`
- `@discord/drift/apply [<Discord role>]`

`@discord/map builder=@Builders` gives the Discord role Builders to every linked member whose account, or one of its characters, holds the game role `builder`, and takes it from those who don't. A Discord role is named with or without its `@`, or by its id. `@discord/map` alone lists the mappings and whether the bot can manage each one. `@discord/unmap` stops mapping a role; members keep it as it is.

A role you may map is below your own highest role and does not allow `administrator`. `everyone`, `player` and `god` cannot be mapped. `wizard` and `royalty` need `/confirm`, because the Discord role shows everyone who holds them. See [@role].

The bot needs Manage Roles, and its own role must be above each mapped role in the server's role list.

A mapped role given or taken by hand on Discord is listed by `@discord/drift`. `@discord/drift/apply` puts back the game's answer for every role, or for one. `/enforce` makes the bot put such a change back at once, and `/report` goes back to only listing it.

## Game bans

- `@discord/bans`
- `@discord/bans on` and `@discord/bans off`

A game ban always takes the Linked role and every mapped role. With `@discord/bans on`, it also bans the account's Discord member in every server the bot is in, and turning it on bans the members of accounts banned already. When the game ban ends, the bot lifts the Discord bans it made; a Discord ban staff made themselves is left alone. `/bans off` stops new bans. `@discord/bans` says whether bans are mirrored and lists the members the bot banned. The bot needs Ban Members.

## Scheduled events

- `@discord/event`
- `@discord/event <key>=<json>`
- `@discord/event/start <key>`
- `@discord/event/end <key>`

`@discord/event` publishes a game event to the server's Events tab, under a key the game chooses, such as a scene's id. The value is a JSON object; build it with [json()], since typed braces would be taken as grouping. [@discord event fields] lists what it holds.

```sharp
> @discord/event 12=[json(object,name,json(string,Harbour Night),start,add(secs(),86400),location,json(string,https://game.example/scenes/12))]
```

Publishing the same key again updates the event while it is still to come. Once it has started or ended, publishing ends it and makes a new one: a paused scene moved to another day is a new event. `/start` shows the event as happening now. `/end` ends an event that started and cancels one that has not. `@discord/event` alone lists what is published. Each command returns the key at once and says how it went when Discord answers.

## Event fields

The JSON object given to `@discord/event <key>=<json>` holds:

- `name`: up to 100 characters (required)
- `start`: seconds since 1970 UTC, as [secs()] gives it, still to come (required)
- `end`: seconds since 1970 UTC, after the start; three hours after the start if left out
- `location`: up to 100 characters (required)
- `description`: up to 1000 characters
- `server`: the server's id, needed only when the bot is in more than one. A key's event stays in its server: `/end` it there before publishing the key in another

::: seealso
- [@feed]
- [@role]
- [@secret]
:::
