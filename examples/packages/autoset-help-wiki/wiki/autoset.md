`+autoset` gives characters roles, and takes roles away, when something happens to them: when they are created, when they log in, when they are approved. Each rule says when it runs and which roles it gives and takes.

- `+autoset` lists the rules.
- `+autoset/apply <player>=<rule>` runs one rule on one player now, whatever its event: for a character approved before the rule existed, say. It needs the `game.wizard` permission.

Reading the rules needs the `roles.admin` or `config.admin` permission.

## When a rule runs

- `create`: a character is created, at the connect screen, in the web portal or with `@pcreate`.
- `connect`: a character logs in, every time.
- `first-connect`: a character logs in for the first time, before it has ever logged out.
- `link`: a character is linked to an account.
- `gain`: a character is given the rule's role. Approving a character gives it the `approved` role, so `gain` with the role `approved` runs whenever a character is approved, through an application or by hand.
- `lose`: the rule's role is taken from a character.

A rule leaves guests alone unless it says otherwise, and never changes #1. A role a rule gives runs the rules for gaining that role, and a role it takes the rules for losing it. When two rules undo each other, a player whose roles change more than 20 times in 10 seconds is left alone, and the wizard log says which rule stopped.

A rule changes only the character's own roles. A role given to a whole account, not to the character, runs no rule, a rule does not give a role the account already holds, and it cannot take one away from the account.

A rule can also name an attribute to `@trigger` each time it runs, after its roles, to do more: send a welcome, move the character, open a job. It runs whether or not any role changed, as the object it is on, with `%<player>` (%0), `%<rule>` (%1), `%<when>` (%2, what ran it, or `apply`), `%<gave>` and `%<took>` (the roles the rule gave and took this time).

Changing the rules needs the `game.wizard` permission, because Autoset gives roles with a wizard's reach. A rule gives and takes only roles ranked below the Autoset object's own (wizard, or immortal under RhostMUSH's levels), and only a wizard or higher can name them, so `game.wizard` held without the wizard role is not enough to set `GIVE` or `TAKE`.

## Example

```
> +autoset/apply Raya=citizen
[AUTOSET] Done: citizen on Raya: gave citizen.
```

Output: one line naming the rule, the player and the roles that changed.
