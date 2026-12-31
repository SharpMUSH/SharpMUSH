![Alts logo](logo.webp)

# alts

`+alts` lists the characters on your account. The list is private until you make it public, and you can keep
any one character off the public list.

![Your alts and whether each is on your public list, with `+alts`](shots/alts.webp)

*Your alts and whether each is on your public list, with `+alts`.*

## Commands

| Command | What it does |
|---|---|
| `+alts` | Every character on your account: whether each is online, and whether it is on your public list |
| `+alts <name>` | Someone else's alts, when their list is public and that character is on it |
| `+alts/public on` / `off` | Make your list public, or private again. For the whole account, from any of its characters |
| `+alts/hide <name>` / `+alts/unhide <name>` | Keep one of your characters off the public list, or put it back. A group's number does it for everyone in the group |
| `+alts/group <name>=<number>` | Put one of your characters in a numbered group. Everyone starts in group 1 |
| `+alts <number>` | Your characters in that group |

Someone who asks about one of your characters sees only the others in the same group. They are not shown the number,
or told that there are other groups.

Asked about someone whose list is private, a hidden character, or a character on no account, `+alts` gives the
same answer, that their alts are private, so it never says how many alts there are or whether there are any.
Staff with the `players.view` permission see every character on an account, hidden ones marked. A character
shows as online only when the reader could already see it connected in `WHO`.

## Which characters a public list shows

Approved characters and staff, by default. Staff change that with a lock: `+config alts/show-lock`, which the
`alts-config` bridge registers (`role^approved|perm^players.view` by default, `#true` for every character). A
character that fails it is marked `not shown` for its owner and staff, and asking about it gets the same answer as
a private list. It never makes a private list public.

## How it is built

- **Alts** (master room, `WIZARD`) holds the command. It reads `account()` and `accountchars()`, which need
  `players.view` unless the asker is on the same account, so the package itself decides who sees what.
  `+alts` is added with `@command/add` and hooked, so what a player types is evaluated as them, as a built-in command's argument is.
- **Alts Store** (inside Alts, `no_command`) keeps each account's choices by account, never on a character,
  so a choice follows the account: ``ACCOUNT`<key>`PUBLIC``,
  ``ACCOUNT`<key>`HIDDEN`<character>`` and ``ACCOUNT`<key>`GROUP`<character>``.
- ``API`TOGETHER`` on Alts, called with `u()` and a player, gives other packages the characters anyone may know are
  that player's. `watch-alts` and `availability-alts` use it.
- ``PLAYER`UNLINK`ALTS`` on the event handler forgets a character's group and whether it was hidden when it leaves its account.
- **Alts Help** carries the topics. The `alts-help` bridge registers them with `+help` (`+help alts`, `+help alts/staff`).

Requires a configured event handler, and the `account()`/`accountchars()` functions and the
``PLAYER`UNLINK`` event.
