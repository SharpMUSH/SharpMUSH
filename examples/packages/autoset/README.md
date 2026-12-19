![Roles on game events logo](logo.webp)

# Roles on game events

Gives characters roles, and takes roles away, when something happens to them: when they are created,
log in for the first time or every time, are linked to an account, or gain or lose a role such as
`approved`. The game keeps its rules as a table; each rule says when it runs and which roles it gives and
takes, and can name an attribute to `@trigger` after it runs.

## Commands

- `+autoset` lists the rules (`roles.admin` or `config.admin`).
- `+autoset/apply <player>=<rule>` runs one rule on one player now (`game.wizard`).

`+help autoset` covers the events and the limits on which roles a rule may give.

## Add-ons

- `autoset-config`
- `autoset-help`
