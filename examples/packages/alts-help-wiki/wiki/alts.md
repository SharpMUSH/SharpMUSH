`+alts` lists the characters on your account, and lets you choose whether anyone else may see them.

- `+alts` lists every character on your account, whether each is online, and whether it is on your public list.
- `+alts <name>` lists someone else's, when they have made their list public.

Your list is private until you make it public. Only you and staff see a private list. Asked about someone whose list is private, `+alts` says only that it is private: it never says how many alts they have, or whether they have any.

For example:

`+alts Wren`

Output: `[ALTS] Wren's alts are private.`

## Making your list public

- `+alts/public on` lets anyone list your alts with `+alts <name>`.
- `+alts/public off` makes it private again.
- `+alts/public` on its own says which it is.

The choice is for your whole account, so you can make it from any of your characters, and a character you add to the account later is listed too.

A public list shows only the characters the game allows on it: approved characters and staff, unless staff chose otherwise. `+alts` marks any other as `not shown`, and someone who asks about it is told its alts are private. It is listed once it is approved.

## Keeping one alt off it

- `+alts/hide <name>` keeps one of your characters off your public list.
- `+alts/unhide <name>` puts it back.
- `+alts/hide <number>` and `+alts/unhide <number>` do the same for everyone in one of your groups.

Anyone asking about a hidden character is told its alts are private, so it is never linked to the others. When a character leaves your account, its place in a group and whether it was hidden are forgotten.

## Groups that are not linked to each other

You can let people know that two of your characters are both yours, without telling them about a third. Every character starts in group 1.

- `+alts/group <name>=<number>` puts one of your characters in another group, from 1 to 999999. `+alts/group <number>` does it for the character you are playing.
- `+alts/group <name>` says which group one is in.
- `+alts <number>` lists your characters in that group.

When someone uses `+alts <name>` on one of your characters, they see only the others in the same group. They are not told the number, or that you have other groups. `+alts` shows you the group of each.

For example, with Ariel and Brand in group 1 and Cass and Dov in group 2, `+alts Ariel` shows Brand, and `+alts Cass` shows Dov.

Online shows only when the reader could already see that character connected in `WHO`.
