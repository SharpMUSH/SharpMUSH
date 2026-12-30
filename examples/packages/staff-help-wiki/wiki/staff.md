`+staff` lists the game's staff: whether each one is on duty, their duty, their staff role, and how
long they have been idle. `+stafflist` is the same list.

- Everyone holding a staff role is listed, such as a wizard or royalty. God (#1) is not, unless it holds a duty.
- A duty is what someone looks after, such as Head Director or Builder. Someone with several shows them all.
- Someone holding a duty is listed even without a staff role.
- After the name and alias it says `[On duty]` in green or `[Off duty]` in yellow for someone connected, and
  `[Offline]` in red for someone who is not, or who is hidden from the who list.
- Someone on the list goes on duty with `+staff/on` and off with `+staff/off`.
- The footer counts who is listed and connected, and names the duties nobody holds yet.

Example:

`+staff`

Output: a box titled `Staff` with a row per staff member, such as `John (Jo) [On duty] | Head Director | Wizard | 2m`,
then how many are listed and connected, and the open duties, such as `Open: Storyteller`.

**See also:** [[who|help:who-where.who]]
